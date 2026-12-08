import Foundation

struct WorkbookEditSheet {
    let id: String
    let name: String
    let cells: [String:String]
    let styleIndices: [String:Int]
    let readOnly: Bool
    let warnings: [String]
}

private struct WorkbookIssue: LocalizedError {
    let text: String
    init(_ text: String) { self.text = text }
    var errorDescription: String? { text }
}

struct WorkbookEditBook {
    let sheets: [WorkbookEditSheet]
    let warnings: [String]
    let looks: [SheetLook]
    var hasStyleEditing:Bool { !looks.isEmpty }
    func look(_ id:String,_ address:String) -> SheetLook {
        let i=sheets.first{$0.id==id}?.styleIndices[address] ?? 0
        return looks.indices.contains(i) ? looks[i]:SheetLook()
    }
    private let archive: Data
    private let parts: [String:Data]
    private static let maxPart = 10 * 1024 * 1024
    private static let spreadsheetNS:Set<String>=[
        "http://schemas.openxmlformats.org/spreadsheetml/2006/main",
        "http://purl.oclc.org/ooxml/spreadsheetml/main"
    ]
    private static let packageRelationshipNS:Set<String>=[
        "http://schemas.openxmlformats.org/package/2006/relationships",
        "http://purl.oclc.org/ooxml/package/relationships"
    ]
    private static func rootMatches(_ root:XMLElement,_ name:String,_ namespaces:Set<String>)->Bool {
        root.localName==name && namespaces.contains(root.uri ?? "")
    }

    static func load(_ url: URL) throws -> Self {
        let limit = 24 * 1024 * 1024
        guard url.pathExtension.lowercased()=="xlsx" else {throw WorkbookIssue("仅支持不超过 24 MB 的 .xlsx 工作簿。")}
        let archive=try boundedBytes(url,max:limit)
        let entries = try members(archive)
        guard entries["[Content_Types].xml"] != nil,
              !entries.keys.contains(where: {
            let name = $0.lowercased()
            return name.contains("vbaproject") || name.contains("macrosheet") || name.hasPrefix("_xmlsignatures/") ||
                name.hasPrefix("xl/externallinks/") || name.hasPrefix("xl/querytables/") || name.hasPrefix("xl/activex/") ||
                name == "xl/connections.xml"
        }) else { throw WorkbookIssue("工作簿不完整，或含宏、签名、外部数据，暂不支持内置编辑。") }
        return try temporary { dir in
            let file = dir.appendingPathComponent("source.xlsx")
            try archive.write(to: file)
            var parts: [String:Data] = [:]
            func read(_ path: String, retain: Bool = false) throws -> XMLDocument {
                guard let size = entries[path], size <= maxPart else { throw WorkbookIssue("缺少工作簿部件，或单个部件超过 10 MB。") }
                // Info-ZIP treats square brackets as patterns even without an invoking shell.
                let query=path=="[Content_Types].xml" ? #"\[Content_Types\].xml"# : path
                let bytes = try run("/usr/bin/unzip", ["-p", file.path, query], cap: size)
                guard bytes.count == size else { throw WorkbookIssue("工作簿部件长度异常。") }
                if retain { parts[path] = bytes }
                return try xml(bytes)
            }
            let rel = try read("xl/_rels/workbook.xml.rels",retain:true)
            if entries["xl/calcChain.xml"] != nil {_ = try read("[Content_Types].xml",retain:true)}
            let wb = try read("xl/workbook.xml", retain: true)
            guard let relRoot = rel.rootElement(), rootMatches(relRoot,"Relationships",packageRelationshipNS),
                  let root = wb.rootElement(), rootMatches(root,"workbook",spreadsheetNS),
                  let list = children(root, "sheets").first,
                  children(root, "workbookProtection").allSatisfy({ ($0.attributes ?? []).isEmpty && ($0.children ?? []).isEmpty }) else { throw WorkbookIssue("无法读取工作表清单，或工作簿已受保护。") }
            var targets: [String:String] = [:]
            for entry in children(relRoot, "Relationship") {
                let type = attr(entry, "Type") ?? ""
                if attr(entry, "TargetMode")?.lowercased() == "external" || type.lowercased().contains("externallink") {
                    throw WorkbookIssue("含外部工作簿链接，暂不支持编辑。")
                }
                if type.hasSuffix("/worksheet") {
                    guard let id = attr(entry, "Id"), let target = attr(entry,"Target"), targets[id] == nil else {
                        throw WorkbookIssue("工作表关系无效。")
                    }
                    let member = target.hasPrefix("/") ? String(target.dropFirst()) : "xl/" + target
                    guard member.range(of: #"^xl/worksheets/[A-Za-z0-9_-][A-Za-z0-9_.-]*\.xml$"#, options: .regularExpression) != nil else {
                        throw WorkbookIssue("工作表路径无效。")
                    }
                    targets[id] = member
                }
            }
            var strings: [String] = []
            if entries["xl/sharedStrings.xml"] != nil {
                let doc = try read("xl/sharedStrings.xml")
                guard let shared = doc.rootElement(),rootMatches(shared,"sst",spreadsheetNS) else { throw WorkbookIssue("共享文本表无效。") }
                strings = children(shared, "si").map(richText)
            }
            var looks:[SheetLook]=[]
            if entries["xl/styles.xml"] != nil {
                let st=try read("xl/styles.xml",retain:true)
                if let style=st.rootElement(),rootMatches(style,"styleSheet",spreadsheetNS),
                   let fontList=children(style,"fonts").first,let fillList=children(style,"fills").first,
                   let formatList=children(style,"cellXfs").first {
                    let fonts=children(fontList,"font"),fills=children(fillList,"fill")
                    looks=children(formatList,"xf").map{ xf in
                        let fi=Int(attr(xf,"fontId") ?? "0") ?? 0, pi=Int(attr(xf,"fillId") ?? "0") ?? 0
                        let font=fonts.indices.contains(fi) ? fonts[fi]:nil
                        let bg=fills.indices.contains(pi) ? children(fills[pi],"patternFill").first:nil
                        let bold=font.flatMap{children($0,"b").first}
                        let rgb=font.flatMap{children($0,"color").first}.flatMap{attr($0,"rgb")}
                        return SheetLook(bold:bold.map{ !["0","false"].contains(attr($0,"val") ?? "") } ?? false,
                                         number:SheetNumber(rawValue:Int(attr(xf,"numFmtId") ?? "0") ?? 0),
                                         foreground:rgb,background:bg.flatMap{attr($0,"patternType")=="solid" ? children($0,"fgColor").first.flatMap{attr($0,"rgb")}:nil})
                    }
                }
            }
            var sheets: [WorkbookEditSheet] = [], warnings: [String] = []
            var seen = Set<String>(), sheetNames=Set<String>()
            let declared = children(list, "sheet")
            guard (1...100).contains(declared.count) else { throw WorkbookIssue("工作表数量无效或超过 100 个。") }
            for entry in declared {
                guard let name=attr(entry,"name"),!name.trimmingCharacters(in:.whitespacesAndNewlines).isEmpty,
                      sheetNames.insert(name.folding(options:[.caseInsensitive],locale:Locale(identifier:"en_US_POSIX"))).inserted
                else{throw WorkbookIssue("工作表缺少名称或名称重复，已停止内置编辑。")}
                if ["hidden","veryHidden"].contains(attr(entry,"state") ?? "") { continue }
                let rid = entry.attributes?.first { $0.localName == "id" }?.stringValue
                guard let rid, let path = targets[rid] else { warnings.append("已跳过非普通工作表：\(name)"); continue }
                guard seen.insert(path).inserted else { throw WorkbookIssue("工作表重复引用。") }
                let doc = try read(path, retain: true)
                guard let root = doc.rootElement(), rootMatches(root,"worksheet",spreadsheetNS),
                      let table = children(root, "sheetData").first else { throw WorkbookIssue("工作表内容无效。") }
                var issues: [String] = []
                if !children(root,"sheetProtection").isEmpty { issues.append("受保护的工作表仅可查看。") }
                if !children(root,"mergeCells").isEmpty { issues.append("包含合并单元格的工作表仅可查看。") }
                var cells: [String:String] = [:], styleIndices:[String:Int]=[:]
                var addresses = Set<String>(), rows = Set<Int>()
                var special = false
                for row in children(table,"row") {
                    guard let raw = attr(row,"r"), let rowNumber = Int(raw), (1...1048576).contains(rowNumber),
                          rows.insert(rowNumber).inserted else { throw WorkbookIssue("单元格行号无效。") }
                    for cell in children(row,"c") {
                        guard let id = attr(cell,"r"), let (_, r) = coordinate(id), r == rowNumber,
                              addresses.insert(id).inserted, addresses.count <= 100000 else { throw WorkbookIssue("无效、重复或过多的单元格。") }
                        if let idx=Int(attr(cell,"s") ?? ""),idx>=0 { styleIndices[id]=idx }
                        if attr(cell,"cm") != nil || attr(cell,"vm") != nil { special = true }
                        let v = children(cell,"v").first?.stringValue ?? ""
                        if let f = children(cell,"f").first {
                            if let type = attr(f,"t"), type != "normal" { special = true }
                            let expression = f.stringValue ?? ""
                            if !expression.isEmpty { cells[id] = "=" + XLSXFormulaStorage.format(expression,forStorage:false) }
                            else if !v.isEmpty { cells[id] = v }
                            continue
                        }
                        switch attr(cell,"t") {
                        case "s":
                            guard let i = Int(v), strings.indices.contains(i) else { throw WorkbookIssue("共享文本引用无效。") }
                            cells[id] = XLSXFormulaStorage.inputText(strings[i])
                        case "inlineStr":
                            if let inline = children(cell,"is").first { cells[id] = XLSXFormulaStorage.inputText(richText(inline)) }
                        case "b": cells[id] = v == "1" ? "TRUE" : "FALSE"
                        case "str": cells[id] = XLSXFormulaStorage.inputText(XLSXFormulaStorage.decodeCellText(v))
                        default: if !v.isEmpty { cells[id] = v }
                        }
                    }
                }
                if special { issues.append("包含共享、数组或特殊公式的工作表仅可查看。") }
                sheets.append(.init(id:path, name:name, cells:cells, styleIndices:styleIndices, readOnly:!issues.isEmpty, warnings:issues))
            }
            guard !sheets.isEmpty else { throw WorkbookIssue("没有可查看的普通工作表。") }
            return Self(sheets:sheets, warnings:warnings, looks:looks, archive:archive, parts:parts)
        }
    }

    func saveCopy(to url: URL, changes: [String:[String:String]], formats: [String:[String:SheetStyleChange]] = [:]) throws {
        guard url.isFileURL, url.pathExtension.lowercased() == "xlsx", !FileManager.default.fileExists(atPath:url.path) else {
            throw WorkbookIssue("请另存为尚不存在的 .xlsx 文件；不会覆盖原文件。")
        }
        try Self.temporary { dir in
            let zip = dir.appendingPathComponent("edited.xlsx")
            try archive.write(to: zip)
            var modified: [String] = []
            var anyValuesChanged=false
            let allIDs=Set(changes.keys).union(formats.keys)
            let sty:XMLDocument? = try parts["xl/styles.xml"].map{try Self.xml($0)}
            let styleRoot=sty?.rootElement()
            var formatCache:[Int:[SheetStyleChange:Int]]=[:]
            func appending(_ node:XMLElement,_ parent:XMLElement,_ tag:String)->Int {
                let n=Self.children(parent,tag).count
                Self.insert(node,into:parent,before:Self.children(parent,"extLst").first)
                Self.set(parent,"count",String(n+1))
                return n
            }
            func styleIndex(_ idx:Int,_ edit:SheetStyleChange)throws->Int {
                if let cached=formatCache[idx]?[edit]{return cached}
                guard let root=styleRoot,let xf=Self.children(root,"cellXfs").first,
                      let fonts=Self.children(root,"fonts").first,let fills=Self.children(root,"fills").first
                else{throw WorkbookIssue("此工作簿不支持修改单元格格式。")}
                let list=Self.children(xf,"xf")
                guard list.count<65000,list.indices.contains(idx),let clone=list[idx].copy() as? XMLElement else{throw WorkbookIssue("单元格样式无效或超过上限。")}
                if let number=edit.number {
                    Self.set(clone,"numFmtId",String(number.rawValue));Self.set(clone,"applyNumberFormat","1")
                }
                if let bold=edit.bold {
                    let f=Self.children(fonts,"font"),i=Int(Self.attr(clone,"fontId") ?? "0") ?? 0
                    guard f.indices.contains(i),let font=f[i].copy() as? XMLElement else{throw WorkbookIssue("字体样式无效。")}
                    Self.children(font,"b").forEach{$0.detach()}
                    if bold{font.insertChild(Self.element("b",like:font),at:0)}
                    Self.set(clone,"fontId",String(appending(font,fonts,"font")));Self.set(clone,"applyFont","1")
                }
                if let rgb=edit.fill {
                    guard rgb.count==8,Int(rgb,radix:16) != nil else{throw WorkbookIssue("填充颜色无效。")}
                    let fill=Self.element("fill",like:fills),p=Self.element("patternFill",like:fill),fg=Self.element("fgColor",like:p),bg=Self.element("bgColor",like:p)
                    Self.set(p,"patternType","solid");Self.set(fg,"rgb",rgb);Self.set(bg,"indexed","64")
                    p.addChild(fg);p.addChild(bg);fill.addChild(p)
                    Self.set(clone,"fillId",String(appending(fill,fills,"fill")));Self.set(clone,"applyFill","1")
                }
                let result=appending(clone,xf,"xf");formatCache[idx,default:[:]][edit]=result;return result
            }
            for id in allIDs.sorted() {
                let edits=changes[id] ?? [:],styles=formats[id] ?? [:]
                guard !edits.isEmpty || !styles.isEmpty else{continue}

                guard let sheet = sheets.first(where: {$0.id == id}), !sheet.readOnly, let bytes = parts[id] else {
                    throw WorkbookIssue("该工作表不可编辑。")
                }
                let doc = try Self.xml(bytes)
                guard let root = doc.rootElement(), let table = Self.children(root,"sheetData").first else { throw WorkbookIssue("工作表内容无效。") }
                var rows: [Int:XMLElement] = [:]
                var cells: [String:XMLElement] = [:]
                for row in Self.children(table,"row") {
                    if let r = Int(Self.attr(row,"r") ?? "") { rows[r] = row }
                    for cell in Self.children(row,"c") { if let address = Self.attr(cell,"r") { cells[address] = cell } }
                }
                var changed = false
                for address in Set(edits.keys).union(styles.keys).sorted() {
                    let value = edits[address] ?? (sheet.cells[address] ?? "")
                    let style = styles[address]
                    let valueChanged = edits[address] != nil && (sheet.cells[address] ?? "") != value
                    if !valueChanged && style==nil{continue}
                    guard let (column, r) = Self.coordinate(address), value.utf16.count <= 32767,
                          value.unicodeScalars.allSatisfy({ s in
                              [9,10,13].contains(s.value) || (32...0xD7FF).contains(s.value) ||
                              (0xE000...0xFFFD).contains(s.value) || s.value >= 0x10000
                          }) else { throw WorkbookIssue("单元格地址、长度或字符无效。") }
                    let row: XMLElement
                    if let existing = rows[r] { row = existing }
                    else {
                        if value.isEmpty && style==nil { continue }
                        row = Self.element("row", like:table)
                        Self.set(row,"r",String(r))
                        let next = Self.children(table,"row").first { (Int(Self.attr($0,"r") ?? "") ?? 0) > r }
                        Self.insert(row, into:table, before:next)
                        rows[r] = row
                    }
                    let cell: XMLElement
                    if let existing = cells[address] {
                        cell = existing
                        if valueChanged {
                            for tag in ["f","v","is"] { Self.children(cell,tag).forEach { $0.detach() } }
                            cell.removeAttribute(forName:"t")
                        }
                    } else {
                        if value.isEmpty && style==nil { continue }
                        cell = Self.element("c", like:row)
                        Self.set(cell,"r",address)
                        let next = Self.children(row,"c").first {
                            (Self.coordinate(Self.attr($0,"r") ?? "")?.0 ?? 0) > column
                        } ?? Self.children(row,"extLst").first
                        Self.insert(cell, into:row, before:next)
                        cells[address]=cell
                    }
                    changed = true
                    anyValuesChanged = anyValuesChanged || valueChanged
                    if let style {Self.set(cell,"s",String(try styleIndex(sheet.styleIndices[address] ?? 0,style)))}
                    if !valueChanged || value.isEmpty { continue }
                    func add(_ name:String, _ text:String? = nil) -> XMLElement {
                        let node = Self.element(name, like:cell)
                        if let text { node.stringValue = text }
                        Self.insert(node, into:cell, before:Self.children(cell,"extLst").first)
                        return node
                    }
                    if value.hasPrefix("="), value.count > 1 {
                        let formula = String(value.dropFirst())
                        guard XLSXFormulaStorage.safeFormulaForStorage(formula) else {
                            throw WorkbookIssue("不支持超长公式或可能调用外部资源的公式：\(address)。")
                        }
                        _ = add("f",XLSXFormulaStorage.format(formula,forStorage:true))
                    } else if Self.canStoreAsNumber(value) {
                        _ = add("v",value)
                    } else if value == "TRUE" || value == "FALSE" {
                        Self.set(cell,"t","b")
                        _ = add("v",value == "TRUE" ? "1" : "0")
                    } else {
                        Self.set(cell,"t","inlineStr")
                        let inline = add("is")
                        let node = Self.element("t",like:inline)
                        Self.set(node,"xml:space","preserve")
                        node.stringValue = XLSXFormulaStorage.encodeCellText(XLSXFormulaStorage.savedText(value))
                        inline.addChild(node)
                    }
                }
                if changed {
                    Self.updateDimension(root,addresses:cells.keys)
                    try Self.write(doc,id,dir)
                    modified.append(id)
                }
            }
            if !formatCache.isEmpty, let sty {
                guard sty.xmlData.count <= Self.maxPart else{throw WorkbookIssue("样式表超过大小上限。")}
                try Self.write(sty,"xl/styles.xml",dir);modified.append("xl/styles.xml")
            }
            if anyValuesChanged, let bytes = parts["xl/workbook.xml"] {
                let doc = try Self.xml(bytes)
                if let root = doc.rootElement() {
                    let calc: XMLElement
                    if let existing = Self.children(root,"calcPr").first { calc = existing }
                    else {
                        calc = Self.element("calcPr", like:root)
                        Self.set(calc,"calcId","0")
                        let following = Set(["oleSize","customWorkbookViews","pivotCaches","smartTagPr","smartTagTypes","webPublishing","fileRecoveryPr","webPublishObjects","extLst"])
                        let next = root.children?.compactMap { $0 as? XMLElement }.first { following.contains($0.localName ?? "") }
                        Self.insert(calc, into:root, before:next)
                    }
                    Self.set(calc,"fullCalcOnLoad","1"); Self.set(calc,"forceFullCalc","1")
                }
                // Excel may keep a derived calculation chain. Discard it with its package
                // metadata on save, so the original application rebuilds dependencies.
                if let types=parts["[Content_Types].xml"],let relationships=parts["xl/_rels/workbook.xml.rels"]{
                    let ctDoc=try Self.xml(types), relDoc=try Self.xml(relationships)
                    guard let ct=ctDoc.rootElement(),let rel=relDoc.rootElement() else{throw WorkbookIssue("计算链元数据无效。")}
                    let chain = Self.children(rel,"Relationship").filter{(Self.attr($0,"Type") ?? "").hasSuffix("/calcChain")}
                    guard chain.allSatisfy({["calcChain.xml","/xl/calcChain.xml"].contains(Self.attr($0,"Target") ?? "")}) else{
                        throw WorkbookIssue("工作簿采用非标准计算链位置，不能安全导出。")
                    }
                    chain.forEach{$0.detach()}
                    Self.children(ct,"Override").filter{Self.attr($0,"PartName")=="/xl/calcChain.xml"}.forEach{$0.detach()}
                    try Self.write(relDoc,"xl/_rels/workbook.xml.rels",dir)
                    try Self.write(ctDoc,"[Content_Types].xml",dir)
                    modified += ["xl/_rels/workbook.xml.rels","[Content_Types].xml"]
                    _=try Self.run("/usr/bin/zip",["-q","-d",zip.path,"xl/calcChain.xml"],cwd:dir,cap:4096)
                }
                try Self.write(doc,"xl/workbook.xml",dir)
                modified.append("xl/workbook.xml")
            }
            if !modified.isEmpty {
                _ = try Self.run("/usr/bin/zip",["-q","-X",zip.path] + modified, cwd:dir, cap:4096)
                _ = try Self.members(Data(contentsOf:zip))
            }
            try FileManager.default.copyItem(at:zip,to:url)
        }
    }

    private static func updateDimension(_ sheet:XMLElement,addresses:Dictionary<String,XMLElement>.Keys) {
        var minCol=16385,minRow=1048577,maxCol=0,maxRow=0
        for address in addresses {
            guard let (col,row)=coordinate(address) else{continue}
            minCol=min(minCol,col);minRow=min(minRow,row)
            maxCol=max(maxCol,col);maxRow=max(maxRow,row)
        }
        let start=maxCol>0 ? ArchiveGridAddress.column(minCol-1)+String(minRow) : "A1"
        let end=maxCol>0 ? ArchiveGridAddress.column(maxCol-1)+String(maxRow) : "A1"
        let dimension: XMLElement
        if let node=children(sheet,"dimension").first{dimension=node}
        else {
            dimension=element("dimension",like:sheet)
            let next=sheet.children?.compactMap{$0 as? XMLElement}.first{$0.localName != "sheetPr"}
            insert(dimension,into:sheet,before:next)
        }
        set(dimension,"ref",start==end ? start : start+":"+end)
    }
    private static func children(_ node: XMLNode, _ name: String) -> [XMLElement] {
        (node.children ?? []).compactMap { ($0.localName == name) ? ($0 as? XMLElement) : nil }
    }
    private static func attr(_ node: XMLElement, _ name: String) -> String? { node.attribute(forName:name)?.stringValue }
    private static func set(_ node:XMLElement,_ name:String,_ value:String) {
        node.removeAttribute(forName:name)
        node.addAttribute(XMLNode.attribute(withName:name,stringValue:value) as! XMLNode)
    }
    private static func element(_ name:String, like node:XMLElement) -> XMLElement {
        XMLElement(name: (node.prefix.flatMap {$0.isEmpty ? nil : $0 + ":"} ?? "") + name)
    }
    private static func insert(_ node:XMLElement, into parent:XMLElement, before target:XMLElement?) {
        if let target { parent.insertChild(node,at:target.index) } else { parent.addChild(node) }
    }
    private static func richText(_ node:XMLElement) -> String {
        children(node,"t").compactMap(\.stringValue).map(XLSXFormulaStorage.decodeCellText).joined() +
        children(node,"r").flatMap { children($0,"t").compactMap(\.stringValue) }.map(XLSXFormulaStorage.decodeCellText).joined()
    }
    private static func canStoreAsNumber(_ value:String)->Bool {
        guard value.range(of:#"^-?(?:0|[1-9][0-9]{0,14})(?:\.[0-9]+)?(?:[eE][+-]?[0-9]+)?$"#,options:.regularExpression) != nil,
              let number=Double(value),number.isFinite else {return false}
        let mantissa=value.prefix{ $0 != "e" && $0 != "E" }
        let digits=mantissa.filter{ $0.isNumber }.drop(while:{$0=="0"})
        return digits.count<=15 && (number != 0 || digits.isEmpty)
    }
    private static func coordinate(_ id:String) -> (Int,Int)? {
        guard id.utf8.count <= 10 else { return nil }
        var col = 0, row = 0
        var digits = false
        for c in id.utf8 {
            if (65...90).contains(c), !digits {
                col = col * 26 + Int(c - 64)
                if col > 16384 { return nil }
            } else if (48...57).contains(c) {
                if !digits && c == 48 { return nil }
                digits = true
                row = row * 10 + Int(c - 48)
                if row > 1048576 { return nil }
            } else { return nil }
        }
        return col > 0 && row > 0 ? (col,row) : nil
    }
    private static func xml(_ data:Data) throws -> XMLDocument {
        guard let text = String(data:data,encoding:.utf8), !text.contains("<!DOCTYPE"), !text.contains("<!ENTITY"), !text.contains("\u{0}") else {
            throw WorkbookIssue("仅支持不含 DTD 或实体声明的 UTF-8 工作簿。")
        }
        return try XMLDocument(data:data,options:[.nodeLoadExternalEntitiesNever,.nodePreserveAll])
    }
    private static func temporary<T>(_ block:(URL)throws->T) throws -> T {
        let dir = FileManager.default.temporaryDirectory.appendingPathComponent("labarchive-wb-" + UUID().uuidString)
        try FileManager.default.createDirectory(at:dir,withIntermediateDirectories:false,attributes:[.posixPermissions:0o700])
        defer { try? FileManager.default.removeItem(at:dir) }
        return try block(dir)
    }
    private static func write(_ doc:XMLDocument,_ name:String,_ dir:URL) throws {
        let file = dir.appendingPathComponent(name)
        try FileManager.default.createDirectory(at:file.deletingLastPathComponent(),withIntermediateDirectories:true)
        try doc.xmlData(options:[.nodePreserveAll]).write(to:file)
    }
    private static func run(_ executable:String,_ args:[String],cwd:URL?=nil,cap:Int) throws -> Data {
        let process = Process()
        process.executableURL = URL(fileURLWithPath:executable)
        process.arguments = args
        process.currentDirectoryURL = cwd
        process.environment = ["PATH":"/usr/bin:/bin","LC_ALL":"C"]
        let pipe = Pipe()
        process.standardOutput = pipe
        process.standardError = FileHandle.nullDevice
        try process.run()
        var data = Data()
        do {
            while let chunk = try pipe.fileHandleForReading.read(upToCount:65536), !chunk.isEmpty {
                data.append(chunk)
                if data.count > cap { throw WorkbookIssue("工作簿部件超出安全大小限制。") }
            }
        } catch {
            if process.isRunning { process.terminate() }
            try? pipe.fileHandleForReading.close()
            process.waitUntilExit()
            throw error
        }
        process.waitUntilExit()
        guard process.terminationStatus == 0 else { throw WorkbookIssue("无法读取或保存工作簿压缩包。") }
        return data
    }
    static func members(_ archive:Data) throws -> [String:Int] {
        let invalid = WorkbookIssue("工作簿压缩包损坏或使用了不支持的 ZIP 结构。")
        let a = [UInt8](archive)
        guard a.count >= 22 else { throw invalid }
        func u16(_ i:Int)->Int { Int(a[i]) | (Int(a[i+1]) << 8) }
        func u32(_ i:Int)->Int { u16(i) | (u16(i+2) << 16) }
        var eocd:Int?
        for i in stride(from:a.count-22,through:max(0,a.count-65557),by:-1) {
            if u32(i) == 0x06054b50 && i+22+u16(i+20) == a.count { eocd = i; break }
        }
        guard let end = eocd, u16(end+4)==0, u16(end+6)==0, u16(end+8)==u16(end+10), (1...2000).contains(u16(end+10)) else { throw invalid }
        let start = u32(end+16)
        var p = start
        guard p + u32(end+12) == end else { throw invalid }
        var result:[String:Int] = [:], aliases = Set<String>(), total = 0
        for _ in 0..<u16(end+10) {
            guard p+46 <= end, u32(p)==0x02014b50, u16(p+8)&1==0, [0,8].contains(u16(p+10)),u16(p+34)==0 else { throw invalid }
            let len = u16(p+28), next = p+46+len+u16(p+30)+u16(p+32)
            guard next <= end, let name = String(bytes:a[(p+46)..<(p+46+len)],encoding:.utf8),
                  name.range(of:#"^(?:\[Content_Types\]\.xml|[A-Za-z0-9_.-]+(?:/[A-Za-z0-9_.-]+)*/?)$"#,options:.regularExpression) != nil,
                  !name.split(separator:"/").contains(where:{$0=="." || $0==".."}),aliases.insert(name.lowercased()).inserted else { throw invalid }
            let local = u32(p+42), size = u32(p+24)
            guard size <= 96*1024*1024, local+30 <= start, u32(local)==0x04034b50, u16(local+6)==u16(p+8),
                  u16(local+8)==u16(p+10),u16(local+26)==len,local+30+len+u16(local+28)+u32(p+20) <= start,
                  a[(local+30)..<(local+30+len)].elementsEqual(name.utf8) else { throw invalid }
            total += size
            guard total <= 160*1024*1024 else { throw invalid }
            result[name] = size
            p = next
        }
        guard p == end else { throw invalid }
        return result
    }
}
