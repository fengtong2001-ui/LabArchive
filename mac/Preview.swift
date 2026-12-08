import AppKit
import SwiftUI
import Quartz
import PDFKit
import Foundation
import UniformTypeIdentifiers
import ImageIO
let isUISmoke = CommandLine.arguments.contains("--ui-smoke")

@propertyWrapper struct LabState<Value>: DynamicProperty {
    private var inner: SwiftUI.State<Value>
    init(wrappedValue:Value){inner=SwiftUI.State(initialValue:wrappedValue)}
    var wrappedValue:Value {get{inner.wrappedValue} nonmutating set{inner.wrappedValue=newValue}}
    var projectedValue:Binding<Value>{inner.projectedValue}
}
let imageFormats: Set<String> = ["png","jpg","jpeg","tif","tiff","gif","heic","bmp","webp"]
let textFormats: Set<String> = ["txt","md","log","json","xml","yaml","yml","rtf"]
let sheetFormats: Set<String> = ["csv","tsv","xlsx"]
let instrumentFormats: Set<String> = ["czi","nd2","lif","lsm","oib","oif"]
let scanLimit = 3000
let rowLimit = 300
let colLimit = 30

// One accent for the whole app: browsing and editing share the same teal, so the
// window never changes hue when the inline editor opens. Every token adapts to
// light and dark appearance instead of being a fixed sRGB triple.
enum LabPalette {
    private static func adaptive(_ light:(CGFloat,CGFloat,CGFloat),_ dark:(CGFloat,CGFloat,CGFloat),_ alpha:CGFloat=1)->NSColor {
        NSColor(name:nil){ appearance in
            let c = appearance.bestMatch(from:[.darkAqua,.aqua]) == .darkAqua ? dark : light
            return NSColor(srgbRed:c.0,green:c.1,blue:c.2,alpha:alpha)
        }
    }
    /// 主强调色，取自应用图标的青绿玻璃。
    static let accentNS = adaptive((0.04,0.47,0.45),(0.24,0.72,0.67))
    /// 自绘网格里用的半透明档；动态色不能在自绘里再 withAlphaComponent，所以单独建。
    static let accentFillNS = adaptive((0.04,0.47,0.45),(0.24,0.72,0.67),0.14)
    static let accentHeaderNS = adaptive((0.04,0.47,0.45),(0.24,0.72,0.67),0.18)
    /// 公式引用框：必须和选区区分开，所以单独用紫。
    static let referenceNS = adaptive((0.42,0.30,0.82),(0.66,0.56,1.00))
    static let referenceFillNS = adaptive((0.42,0.30,0.82),(0.66,0.56,1.00),0.12)
    static var accent:Color { Color(nsColor:accentNS) }
    static var reference:Color { Color(nsColor:referenceNS) }
    /// 选区底色与描边：同一色相，底色压淡。
    static var selectionFill:Color { accent.opacity(0.16) }
    /// 表头、标签这类"抬起"的条带。
    static var chrome:Color { Color(nsColor:.windowBackgroundColor) }
    static var hairline:Color { Color.primary.opacity(0.10) }
    static var zebra:Color { Color.primary.opacity(0.045) }
}

struct Folder: Identifiable, Hashable {
    let url: URL
    var name: String { url.lastPathComponent }
    var id: URL { url }
    var children: [Folder]?
}

struct Entry: Identifiable, Hashable {
    let url: URL
    let detail: String
    let size: Int
    let date: Date?
    var id: URL { url }
    var ext: String { url.pathExtension.lowercased() }
    var title: String { url.lastPathComponent }
    var icon: String {
        if let specialized=SpecialistApp.forExtension(ext) {
            switch specialized{
            case .prism:return "chart.xyaxis.line"
            case .illustrator:return "beziercurve"
            case .flow:return "circle.grid.3x3.fill"
            }
        }
        if imageFormats.contains(ext) { return "photo.on.rectangle.angled" }
        if sheetFormats.contains(ext) { return "tablecells" }
        if ext == "pdf" || ext == "docx" { return "doc.richtext" }
        if ext == "pptx" { return "rectangle.on.rectangle.angled" }
        if instrumentFormats.contains(ext) { return "viewfinder" }
        return "doc.text"
    }
    var kind: String {
        if let specialized=SpecialistApp.forExtension(ext) {
            switch specialized{
            case .prism:return "Prism"
            case .illustrator:return "矢量设计"
            case .flow:return "流式数据"
            }
        }
        if imageFormats.contains(ext) { return "图片" }
        if sheetFormats.contains(ext) || ["xls","et","numbers"].contains(ext) { return "数据表" }
        if instrumentFormats.contains(ext) { return "仪器原件" }
        if ext == "pdf" || ["docx","pptx","doc","wps","ppt","dps"].contains(ext) || textFormats.contains(ext) { return "文档" }
        return "其他"
    }
}

func folderTree(_ url: URL, depth: Int = 0, budget: inout Int) -> Folder {
    guard budget > 0 else { return Folder(url: url) }
    budget -= 1
    guard depth < 12 else { return Folder(url: url) }
    let contents = (try? FileManager.default.contentsOfDirectory(at: url, includingPropertiesForKeys: [.isDirectoryKey,.isPackageKey,.isSymbolicLinkKey],options:[.skipsHiddenFiles])) ?? []
    var items: [Folder] = []
    for f in contents.sorted(by: { $0.lastPathComponent.localizedStandardCompare($1.lastPathComponent) == .orderedAscending }) {
        if budget <= 0 { break }
        guard let v = try? f.resourceValues(forKeys:[.isDirectoryKey,.isPackageKey,.isSymbolicLinkKey]), v.isDirectory == true, v.isPackage != true, v.isSymbolicLink != true else { continue }
        items.append(folderTree(f, depth: depth+1, budget: &budget))
    }
    return Folder(url:url, children:items.isEmpty ? nil : items)
}
func scan(_ root: URL) -> ([Entry], Bool) {
    let keys: Set<URLResourceKey> = [.isRegularFileKey,.isSymbolicLinkKey,.fileSizeKey,.contentModificationDateKey]
    guard let e = FileManager.default.enumerator(at:root, includingPropertiesForKeys:Array(keys),options:[.skipsHiddenFiles,.skipsPackageDescendants]) else { return ([], false) }
    var output:[Entry] = []
    for case let f as URL in e {
        guard let v = try? f.resourceValues(forKeys:keys), v.isSymbolicLink != true, v.isRegularFile == true else { continue }
        if output.count == scanLimit { return (ordered(output), true) }
        let parent = f.deletingLastPathComponent().path
        let p = root.path.hasSuffix("/") ? root.path : root.path+"/"
        let rel = parent.hasPrefix(p) ? String(parent.dropFirst(p.count)) : ""
        output.append(Entry(url:f,detail:rel,size:v.fileSize ?? 0,date:v.contentModificationDate))
    }
    return (ordered(output), false)
}
func ordered(_ input:[Entry]) -> [Entry] {
    input.sorted { ($0.detail+"/"+$0.title).localizedStandardCompare($1.detail+"/"+$1.title) == .orderedAscending }
}

func decode(_ data: Data) -> String? {
    if let s = String(data:data, encoding:.utf8) { return s.replacingOccurrences(of:"\u{feff}",with:"",options:.anchored) }
    let first = Array(data.prefix(2))
    if first == [0xFF,0xFE] || first == [0xFE,0xFF], let s = String(data:data,encoding:.utf16) { return s }
    let gb = CFStringConvertEncodingToNSStringEncoding(CFStringEncoding(CFStringEncodings.GB_18030_2000.rawValue))
    return String(data:data,encoding:String.Encoding(rawValue:gb))
}
struct ArchiveTextPreview {
    let text:String
    let truncated:Bool
    static func read(_ file:URL,limit:Int=1_000_000)->Self? {
        guard limit>0,let h=try? FileHandle(forReadingFrom:file) else{return nil}
        defer{try? h.close()}
        let data:Data
        do{data=try h.read(upToCount:limit+1) ?? Data()}catch{return nil}
        if data.count<=limit {return decode(data).map{Self(text:$0,truncated:false)}}
        let prefix=Data(data.prefix(limit))
        let bom=Array(prefix.prefix(2))
        let utf16=bom==[0xff,0xfe] || bom==[0xfe,0xff]
        for drop in 0...min(3,prefix.count) {
            let part=Data(prefix.dropLast(drop))
            if utf16 && part.count<2{break}
            let encoding:String.Encoding=utf16 ? .utf16 : .utf8
            if let decoded=String(data:part,encoding:encoding) {
                let text=decoded.replacingOccurrences(of:"\u{feff}",with:"",options:.anchored)
                return .init(text:text,truncated:true)
            }
        }
        return decode(prefix).map{Self(text:$0,truncated:true)}
    }
}
func parseDelimited(_ input: String, separator: Character, truncated:Bool=false) -> [[String]] {
    var rows:[[String]]=[], row:[String]=[], field="", quote=false, fieldStarted=false
    let s=input.replacingOccurrences(of:"\r\n",with:"\n").replacingOccurrences(of:"\r",with:"\n")
    var i=s.startIndex
    func fieldEnd(){ if row.count <= colLimit { row.append(field) }; field="";fieldStarted=false }
    func rowEnd(){ fieldEnd(); rows.append(row); row=[] }
    while i < s.endIndex && rows.count <= rowLimit {
        let c=s[i], next=s.index(after:i)
        if c == "\"" {
            if quote && next < s.endIndex && s[next] == "\"" { field.append("\""); i=s.index(after:next); continue }
            if quote || !fieldStarted { quote.toggle();fieldStarted=true } else { field.append(c) }
        } else if c == separator && !quote { fieldEnd() }
        else if c == "\n" && !quote { rowEnd() }
        else { field.append(c);fieldStarted=true }
        i=next
    }
    if !truncated && (fieldStarted || !field.isEmpty || !row.isEmpty) && rows.count <= rowLimit { rowEnd() }
    return rows
}

func zipPart(_ file:URL,_ path:String, max:Int=8_000_000) -> Data? {
    zipPreviewOutput(["-p",file.path,path],max:max)
}
func zipPreviewOutput(_ arguments:[String],max:Int)->Data?{
    let p=Process(), pipe=Pipe()
    p.executableURL=URL(fileURLWithPath:"/usr/bin/unzip")
    p.arguments=arguments
    p.standardOutput=pipe; p.standardError=FileHandle.nullDevice
    do { try p.run() } catch { return nil }
    var data=Data()
    while let more=try? pipe.fileHandleForReading.read(upToCount:32768), !more.isEmpty {
        data.append(more)
        if data.count > max { if p.isRunning { p.terminate() }; try? pipe.fileHandleForReading.close(); p.waitUntilExit(); return nil }
    }
    p.waitUntilExit()
    return p.terminationStatus == 0 ? data : nil
}
final class SheetXML:NSObject,XMLParserDelegate {
    let mode:String
    var sheets:[(String,String)]=[], relations:[String:String]=[:], strings:[String]=[], rows:[[String]]=[]
    var openTags:[String]=[], row:[String]=[], text="", inline="", v="", formula="", format="", col=0, nextCol=0, rowPosition=0
    var isEnd = false
    var valueRows:[[String]]=[],valueRow:[String]=[]
    private var hasFormula=false
    init(_ m:String){mode=m}
    func read(_ d:Data) -> Bool {
        let p=XMLParser(data:d);p.shouldResolveExternalEntities=false;p.delegate=self
        return p.parse() || isEnd
    }
    func parser(_ p:XMLParser,didStartElement el:String,namespaceURI:String?,qualifiedName:String?,attributes a:[String:String]){
        openTags.append(el)
        if mode == "wb", el == "sheet", let id=a["r:id"], let n=a["name"] { sheets.append((n,id)) }
        if mode == "rels", el == "Relationship", let id=a["Id"], let dst=a["Target"], a["TargetMode"] != "External" { relations[id]=dst }
        if mode == "strings", el == "si" { inline="" }
        if mode == "rows", el == "row" {
            row=[];valueRow=[];nextCol=0
            rowPosition=a["r"].flatMap{Int($0)} ?? rows.count+1
            // Sparse sheets omit physical rows that have no cells. Pad only the
            // visible preview so line numbers still refer to the original workbook.
            if rowPosition>rows.count+1 {
                let to=min(rowLimit+1,rowPosition-1)
                if to>rows.count {
                    let padding=Array(repeating:[String](),count:to-rows.count)
                    rows.append(contentsOf:padding);valueRows.append(contentsOf:padding)
                }
            }
        }
        if mode == "rows", el == "c" {
            format=a["t"] ?? "";col=nextCol
            if let ref=a["r"] {
                let letters=ref.utf8.prefix(while:{65...90 ~= $0})
                if !letters.isEmpty { col=letters.prefix(4).reduce(0){$0*26+Int($1)-64}-1 }
            }
            nextCol=col+1;v="";inline="";formula="";hasFormula=false
        }
        if el == "v" || el == "t" || el == "f" {text=""}
    }
    func parser(_ p:XMLParser, foundCharacters s:String) { if ["t","v","f"].contains(openTags.last ?? ""){text+=s} }
    func parser(_ p:XMLParser,didEndElement el:String,namespaceURI:String?,qualifiedName:String?){
        if el == "t" && !openTags.contains("rPh") {inline+=XLSXFormulaStorage.decodeCellText(text)}
        if el == "v" {v=text}
        if el == "f" {formula=text;hasFormula=true}
        if mode == "strings" && el == "si" {strings.append(inline)}
        if mode == "rows" && el == "c" && 0...colLimit ~= col {
            while row.count <= col {row.append("");valueRow.append("")}
            let value:String
            if format == "s", let i=Int(v), strings.indices.contains(i) {value=strings[i]}
            else if format == "inlineStr" {value=inline}
            else if format == "b" {value=(v=="1" ? "TRUE" : v=="0" ? "FALSE" : "")}
            else if format == "str" {value=XLSXFormulaStorage.decodeCellText(v)}
            else {value=v}
            valueRow[col]=value
            if hasFormula {
                if !value.isEmpty{row[col]="缓存："+value}
                else if !formula.isEmpty{row[col]="="+XLSXFormulaStorage.format(formula,forStorage:false)}
                else{row[col]="公式（无缓存）"}
            }else{row[col]=value}
        }
        if mode == "rows" && el == "row" {
            if rowPosition==rows.count+1 && rowPosition<=rowLimit+1{rows.append(row);valueRows.append(valueRow)}
            if rows.count > rowLimit {isEnd=true;p.abortParsing()}
        }
        if !openTags.isEmpty {openTags.removeLast()}
    }
}
struct XSheet:Identifiable,Hashable {let name:String;let path:String;var id:String{path}}
func sheetList(_ file:URL)->[XSheet]{
    guard let w=zipPart(file,"xl/workbook.xml",max:1_000_000), let r=zipPart(file,"xl/_rels/workbook.xml.rels",max:1_000_000) else {return []}
    let wb=SheetXML("wb"),rels=SheetXML("rels")
    guard wb.read(w),rels.read(r) else {return []}
    return wb.sheets.compactMap { name,id in
        guard let raw=rels.relations[id] else{return nil}
        let p=raw.hasPrefix("/") ? String(raw.dropFirst()) : "xl/"+raw
        guard p.hasPrefix("xl/worksheets/"),p.hasSuffix(".xml"), !p.contains(".."),!p.contains("*"),!p.contains("?"),!p.contains("["),!p.contains("]") else{return nil}
        return XSheet(name:name,path:p)
    }
}
func xlsxRows(_ file:URL,_ s:XSheet)->[[String]]?{xlsxPreview(file,s)?.display}
func xlsxPreview(_ file:URL,_ s:XSheet)->(display:[[String]],copy:[[String]])?{
    guard let d=zipPart(file,s.path) else{return nil}
    let p=SheetXML("rows")
    if let d=zipPart(file,"xl/sharedStrings.xml") {
        let q=SheetXML("strings");guard q.read(d) else{return nil};p.strings=q.strings
    }
    return p.read(d) ? (p.rows,p.valueRows) : nil
}

struct QuickPane:NSViewRepresentable {
    let url:URL
    func makeNSView(context:Context)->QLPreviewView{
        let view=QLPreviewView(frame:.zero,style:.normal)!
        view.autostarts=true
        return view
    }
    func updateNSView(_ v:QLPreviewView,context:Context){v.previewItem=url as NSURL}
}
struct PDFPane:NSViewRepresentable {
    let url:URL
    func makeNSView(context:Context)->PDFView {
        let v=PDFView();v.autoScales=true;v.displayMode = .singlePageContinuous;return v
    }
    func updateNSView(_ v:PDFView,context:Context){if v.document?.documentURL != url {v.document=PDFDocument(url:url);v.autoScales=true}}
}

struct TablePane:View {
    let rows:[[String]]
    let firstHeader:Bool
    let copyRows:[[String]]
    let file:URL?
    let pictures:[OfficeSheetPicture]
    init(rows:[[String]],firstHeader:Bool,copyRows:[[String]]?=nil,file:URL?=nil,pictures:[OfficeSheetPicture]=[]){
        self.rows=rows;self.firstHeader=firstHeader;self.copyRows=copyRows ?? rows
        self.file=file;self.pictures=pictures
    }
    // 与 line() 的版式一致：行号列 53pt；数据列 154pt（内容 153pt + 分隔线 1pt）；行高 29pt。
    private static let labelWidth:CGFloat=53,columnWidth:CGFloat=154,rowHeight:CGFloat=29
    private enum Hit{case cell(Int,Int),column(Int),row(Int)}
    private enum Mode{case cells,columns,rows}
    @LabState private var start:GridPoint?=nil
    @LabState private var end:GridPoint?=nil
    @LabState private var mode:Mode = .cells
    @LabState private var copyMessage=""
    @LabState private var keys=PreviewCopyFocus()
    @LabState private var selectedPicture:Int?=nil
    @LabState private var imageRequest:OfficeCopyImage?=nil
    private var range:PreviewCopyRange? {
        guard let a=start,let b=end else{return nil}
        return .init(a.r,a.c,b.r,b.c)
    }
    var count:Int { min(colLimit,max(rows.map{$0.count}.max() ?? 0,Int(ceil(pictures.map{$0.box.maxX}.max() ?? 0)))) }
    var visibleRows:Int { min(rowLimit,max(rows.count,Int(ceil(pictures.map{$0.box.maxY}.max() ?? 0)))) }
    private var status:String {
        if !copyMessage.isEmpty {return copyMessage}
        if selectedPicture != nil {return "已选中图片 · ⌘C 复制"}
        if let range {
            if range.rows.count==1 && range.columns.count==1 {return "已选中 1 格 · ⌘C 复制"}
            return "已选中 \(range.rows.count) 行 × \(range.columns.count) 列 · ⌘C 复制"
        }
        return "拖动选中 · 点列字母或行号选整列整行 · ⌘C 复制"
    }
    var body:some View {
        if visibleRows == 0 || count == 0 {
            EmptyPanel(icon:"tablecells",title:rows.count>rowLimit ? "前 300 行没有可预览的数据" : "没有可预览的数据",
                       detail:"可用原应用打开文件确认。")
        } else {
            VStack(alignment:.leading,spacing:0){
                HStack(spacing:8){
                    Image(systemName:"tablecells").font(.caption).foregroundStyle(LabPalette.accent)
                    Text(status)
                        .accessibilityIdentifier("preview-copy-table-status")
                        .font(.caption).foregroundStyle(.secondary).lineLimit(2).layoutPriority(1)
                    Spacer(minLength:10)
                    Text("预览 \(min(rows.count,rowLimit)) 行 · \(count) 列").font(.caption.monospacedDigit()).foregroundStyle(.secondary)
                    if rows.count>rowLimit || rows.contains(where:{$0.count>colLimit}) {Text("仅显示前 300 行、30 列").font(.caption).foregroundStyle(.tertiary)}
                }.padding(.horizontal,12).padding(.vertical,7).background(LabPalette.chrome)
                Divider()
                ScrollView([.vertical,.horizontal]){
                    LazyVStack(alignment:.leading,spacing:0){
                        if !firstHeader { line(-1,(0..<count).map{columnName($0)}) }
                        ForEach(0..<visibleRows,id:\.self){i in line(i,rows.indices.contains(i) ? rows[i]:[])}
                    }
                    .overlay(alignment:.topLeading){selectionFrame}
                    .overlay(alignment:.topLeading){
                        if let file{
                            ForEach(pictures){p in
                                ClickCopyBitmap(url:file,item:p.file,selected:selectedPicture==p.id,onSelect:{},onCopy:{})
                                    .overlay{PreviewSelectionOutline(selected:selectedPicture==p.id)}
                                    .frame(width:max(1,p.box.width*TablePane.columnWidth),height:max(1,p.box.height*TablePane.rowHeight))
                                    .offset(x:TablePane.labelWidth+p.box.minX*TablePane.columnWidth,y:dataTop+p.box.minY*TablePane.rowHeight)
                                    .allowsHitTesting(false)
                            }
                        }
                    }
                    .overlay(alignment:.topLeading){
                        GridSurface(onDown:{point,extends in pointerDown(point,extends:extends)},
                                    onDrag:{point in pointerDrag(point)},
                                    onSecondary:{point in secondaryDown(point)},
                                    canCopy:{range != nil || selectedPicture != nil},
                                    onCopy:{copySelected()})
                    }
                }
            }
            .overlay(alignment:.topLeading){
                PreviewKeyTarget(focus:keys,onCopy:range != nil || selectedPicture != nil ? copySelected:nil,onClear:clearSelection)
                    .frame(width:1,height:1).allowsHitTesting(false).accessibilityHidden(true)
            }
            .task(id:imageRequest){
                guard let file,let imageRequest else{return}
                let bytes=await Task.detached{zipPart(file,imageRequest.path,max:OfficePreviewCopy.imageCap)}.value
                guard !Task.isCancelled else{return}
                if let bytes,OfficeImageClipboard.write(bytes,to:PreviewClipboard.board){copyMessage="已复制图片"}
                else{copyMessage="无法复制这张图片。"}
                self.imageRequest=nil
            }
        }
    }
    func columnName(_ i:Int)->String { i<26 ? String(UnicodeScalar(65+i)!) : "A"+String(UnicodeScalar(65+i-26)!) }
    func line(_ i:Int,_ row:[String])->some View {
        let header=i == -1 || (i==0 && firstHeader)
        return HStack(spacing:0){
            Text(i<0 ? "#" : String(i+1)).font(.caption.monospacedDigit()).frame(width:45,alignment:.trailing).padding(.trailing,8)
                .foregroundStyle(header ? LabPalette.accent:.secondary)
            ForEach(0..<count,id:\.self){j in
                cell(row.indices.contains(j) ? row[j] : "",header:header)
                Divider()
            }
        }.frame(height:TablePane.rowHeight)
            .background(header ? LabPalette.accent.opacity(0.10) : (i.isMultiple(of:2) ? LabPalette.zebra : Color.clear))
            .overlay(alignment:.bottom){Rectangle().fill(LabPalette.hairline).frame(height:1)}
    }
    private func cell(_ text:String,header:Bool)->some View {
        Text(text).font(header ? .callout.weight(.semibold):.callout)
            .lineLimit(1).truncationMode(.tail).frame(width:145,height:TablePane.rowHeight,alignment:.leading).padding(.leading,8)
            .foregroundStyle(header ? LabPalette.accent:.primary)
    }
    // 选区只画一层覆盖，不逐格重绘，拖动时不会卡。
    @ViewBuilder private var selectionFrame:some View {
        if let range {
            Rectangle().fill(LabPalette.selectionFill)
                .overlay(Rectangle().strokeBorder(LabPalette.accent,lineWidth:2))
                .frame(width:CGFloat(range.columns.count)*TablePane.columnWidth-1,
                       height:CGFloat(range.rows.count)*TablePane.rowHeight)
                .offset(x:TablePane.labelWidth+CGFloat(range.columns.lowerBound)*TablePane.columnWidth,
                        y:(firstHeader ? 0 : TablePane.rowHeight)+CGFloat(range.rows.lowerBound)*TablePane.rowHeight)
                .allowsHitTesting(false).accessibilityHidden(true)
        }
    }
    private var dataTop:CGFloat { firstHeader ? 0 : TablePane.rowHeight }
    private func pointerDown(_ point:CGPoint,extends:Bool){
        if let id=pictureAt(point){selectPicture(id);return}
        guard let hit=hit(point) else{return}
        begin(hit,extends:extends)
    }
    private func pointerDrag(_ point:CGPoint){
        guard selectedPicture == nil,let hit=hit(point) else{return}
        extend(hit)
    }
    private func secondaryDown(_ point:CGPoint){
        if let id=pictureAt(point){selectPicture(id);return}
        guard let hit=hit(point) else{return}
        if case .cell(let r,let c)=hit,range?.contains(r,c)==true{return}
        begin(hit,extends:false)
    }
    private func pictureAt(_ point:CGPoint)->Int?{
        guard file != nil else{return nil}
        return pictures.last(where:{p in
            CGRect(x:TablePane.labelWidth+p.box.minX*TablePane.columnWidth,y:dataTop+p.box.minY*TablePane.rowHeight,
                   width:p.box.width*TablePane.columnWidth,height:p.box.height*TablePane.rowHeight).contains(point)
        })?.id
    }
    private func hit(_ point:CGPoint)->Hit? {
        guard count>0,visibleRows>0 else{return nil}
        let x=max(0,point.x),y=max(0,point.y)
        let band=Int(y/TablePane.rowHeight)
        let column=min(count-1,Int(max(0,x-TablePane.labelWidth)/TablePane.columnWidth))
        let labels=x<TablePane.labelWidth
        if !firstHeader && band==0 {return labels ? nil : .column(column)}
        let row=min(visibleRows-1,max(0,firstHeader ? band : band-1))
        return labels ? .row(row) : .cell(row,column)
    }
    private func begin(_ hit:Hit,extends:Bool){
        selectedPicture=nil;imageRequest=nil;copyMessage="";keys.focus()
        let extending=extends && start != nil
        switch hit {
        case .cell(let r,let c):
            mode = .cells
            if !extending {start=GridPoint(r:r,c:c)}
            setEnd(GridPoint(r:r,c:c))
        case .column(let c):
            mode = .columns
            if !extending {start=GridPoint(r:0,c:c)}
            setEnd(GridPoint(r:visibleRows-1,c:c))
        case .row(let r):
            mode = .rows
            if !extending {start=GridPoint(r:r,c:0)}
            setEnd(GridPoint(r:r,c:count-1))
        }
    }
    // 拖动期间保持开始时的模式：单元格模式只跟随单元格，列模式只跟随列，行模式只跟随行。
    private func extend(_ hit:Hit){
        switch (mode,hit) {
        case (.cells,.cell(let r,let c)): setEnd(GridPoint(r:r,c:c))
        case (.columns,.cell(_,let c)),(.columns,.column(let c)): setEnd(GridPoint(r:visibleRows-1,c:c))
        case (.rows,.cell(let r,_)),(.rows,.row(let r)): setEnd(GridPoint(r:r,c:count-1))
        default: break
        }
    }
    private func setEnd(_ point:GridPoint){
        if end != point {end=point}
        copyMessage=""
    }
    private func selectPicture(_ id:Int){
        if id != selectedPicture{imageRequest=nil}
        start=nil;end=nil;selectedPicture=id;copyMessage="";keys.focus()
    }
    private func clearSelection(){start=nil;end=nil;selectedPicture=nil;imageRequest=nil;copyMessage=""}
    private func copySelected(){
        if let id=selectedPicture,let pic=pictures.first(where:{$0.id==id}) {imageRequest=pic.file;return}
        if let range{copy(range)}
    }
    private func copy(_ ordered: PreviewCopyRange) {
        let values=copyRows + Array(repeating:[String](),count:max(0,visibleRows-copyRows.count))
        let text:String
        if ordered.columns.count==1 && ordered.rows.count==1 {
            let r=ordered.rows.lowerBound,c=ordered.columns.lowerBound
            guard values.indices.contains(r),values[r].indices.contains(c),!values[r][c].isEmpty else{
                copyMessage="此格没有可复制的值。";return
            }
            text=values[r][c]
        }else{text=ordered.text(values)}
        if PreviewClipboard.text(text) {
            copyMessage="已复制 \(ordered.rows.count) 行 · \(ordered.columns.count) 列"
        }else{copyMessage="复制失败，请重试。"}
    }
}

struct EmptyPanel:View {
    let icon:String;let title:String;let detail:String
    var body:some View{
        VStack(spacing:14){
            Image(systemName:icon).font(.system(size:28,weight:.light)).foregroundStyle(LabPalette.accent)
                .frame(width:60,height:60)
                .background(LabPalette.accent.opacity(0.10),in:Circle())
            Text(title).font(.headline)
            Text(detail).font(.callout).foregroundStyle(.secondary).multilineTextAlignment(.center)
                .frame(maxWidth:340)
        }.padding(28).frame(maxWidth:.infinity,maxHeight:.infinity)
    }
}

enum LoadStyle: Equatable { case table, text, image, pdf, quick, assay, unknown, loading, fallback }
struct PreviewPane:View {
    let file:Entry
    let onEdit:(()->Void)?
    let archiveRoot:URL?
    let makeArchiveTarget:(() throws -> FolderWriteTarget)?
    let onNative:(()->Void)?
    let onResults:()->Void
    let onMeasured:([URL],[String],URL)->Void
    @LabState var mode:LoadStyle = .loading
    @LabState var rows:[[String]]=[]
    @LabState var copyRows:[[String]]=[]
    @LabState var sheetImages:[OfficeSheetPicture]=[]
    @LabState var contents=""
    @LabState var dimensions=""
    @LabState var img:NSImage?=nil
    @LabState var zoom:Double=1
    @LabState var sheets:[XSheet]=[]
    @LabState var sheet:XSheet? = nil
    @LabState var error=""
    @LabState var assay:AssaySummary?=nil
    @LabState var specialistURL:URL?=nil
    @LabState var nativeIssue=""
    @LabState var previewPrefix=false
    @LabState var sheetRequest=UUID()
    var body:some View{
        VStack(alignment:.leading,spacing:0){
            VStack(alignment:.leading,spacing:11){
                HStack(alignment:.top,spacing:11){
                    Image(systemName:file.icon).font(.system(size:17,weight:.medium)).foregroundStyle(LabPalette.accent)
                        .frame(width:34,height:34)
                        .background(LabPalette.accent.opacity(0.10),in:RoundedRectangle(cornerRadius:8))
                    VStack(alignment:.leading,spacing:4){
                        Text(file.title).font(.headline).textSelection(.enabled).lineLimit(2)
                        Text(meta).font(.caption.monospacedDigit()).foregroundStyle(.secondary).lineLimit(2)
                    }
                    Spacer(minLength:4)
                    if let onEdit { Button("在此编辑",action:onEdit).buttonStyle(.borderedProminent).tint(LabPalette.accent) }
                    Button(action:openOriginal){Label("打开原件",systemImage:"arrow.up.right.square")}
                        .keyboardShortcut(.downArrow,modifiers:.command)
                        .help("直接打开磁盘上的原件（⌘↓）")
                    Menu {
                        Button("在访达中显示"){NSWorkspace.shared.activateFileViewerSelecting([file.url])}
                        Button("复制实验文件夹路径"){
                            NSPasteboard.general.clearContents()
                            NSPasteboard.general.setString(file.url.deletingLastPathComponent().path,forType:.string)
                        }
                        if let onNative { Button("用 WPS 编辑安全副本…",action:onNative) }
                        if let macro=ImageJHandoff.macro,canMeasure {
                            Button("显示 ImageJ 测量宏"){NSWorkspace.shared.activateFileViewerSelecting([macro])}
                        }
                    }label:{Image(systemName:"ellipsis.circle")}.menuStyle(.borderlessButton).fixedSize()
                        .accessibilityLabel("更多文件操作")
                }
                HStack(spacing:8){
                    Label(outputLocation,systemImage:"folder").font(.caption).foregroundStyle(.secondary)
                        .lineLimit(1).truncationMode(.middle).help(file.url.deletingLastPathComponent().path)
                    Spacer(minLength:2)
                    if canMeasure {Button("ImageJ 测量",action:openImageJ).help("从原图开始。支持的本机 ImageJ 会加载 F8 测量和安全归档快捷键。")}
                    Button("归档结果…",action:onResults).keyboardShortcut("i",modifiers:[.command,.shift])
                        .help("目标是这份原件所在文件夹（⇧⌘I）")
                }.buttonStyle(.bordered).controlSize(.small)
            }.padding(.horizontal,14).padding(.vertical,12).background(LabPalette.chrome)
            Divider()
            switch mode {
            case .loading: ProgressView("正在读取预览…").frame(maxWidth:.infinity,maxHeight:.infinity)
            case .pdf: PDFPane(url:file.url)
            case .table:
                if !sheets.isEmpty {
                    HStack(spacing:10){
                        Picker("工作表",selection:$sheet){ForEach(sheets){s in Text(s.name).tag(Optional(s))}}.frame(maxWidth:275)
                        Text("复制公式格时使用上次保存的值；没有缓存的公式格复制为空。")
                            .font(.caption).foregroundStyle(.secondary).lineLimit(2)
                        Spacer(minLength:0)
                    }.padding(.horizontal,12).padding(.vertical,8).background(LabPalette.chrome)
                    Divider()
                }
                if previewPrefix{Text("预览只显示开头约 1 MB 内的完整记录。").font(.caption).foregroundStyle(.secondary).padding(.horizontal,12).padding(.vertical,7)}
                if error.isEmpty {TablePane(rows:rows,firstHeader:file.ext != "xlsx",copyRows:copyRows,file:file.url,pictures:sheetImages).id(sheet)}
                else{EmptyPanel(icon:"exclamationmark.triangle",title:"无法预览这张表",detail:error)}
            case .text:
                ScrollView{Text(contents).font(.system(.body,design:.monospaced)).textSelection(.enabled).frame(maxWidth:.infinity,alignment:.leading).padding(18)}
                    .background(Color(nsColor:.textBackgroundColor))
            case .image:
                if let img {
                    HStack(spacing:9){
                        Image(systemName:"magnifyingglass").font(.caption).foregroundStyle(.secondary)
                        Text("缩放").font(.caption)
                        Slider(value:$zoom,in:0.5...4).frame(maxWidth:170).controlSize(.small)
                        Text("\(Int(zoom*100))%").monospacedDigit().font(.caption).frame(width:44,alignment:.trailing)
                        Button("适应窗口"){zoom=1}.buttonStyle(.bordered).controlSize(.small)
                        Spacer()
                    }.padding(.horizontal,12).padding(.vertical,7).background(LabPalette.chrome)
                    Divider()
                    GeometryReader {geo in
                        let ratio=min((geo.size.width-28)/max(img.size.width,1),(geo.size.height-28)/max(img.size.height,1))
                        let vw=max(1,img.size.width*ratio*zoom), vh=max(1,img.size.height*ratio*zoom)
                        ScrollView([.horizontal,.vertical]){
                            Image(nsImage:img).resizable().frame(width:vw,height:vh).padding(14)
                                .frame(minWidth:geo.size.width,minHeight:geo.size.height)
                        }.background(Color.primary.opacity(0.04))
                    }
                }
                else {QuickPane(url:file.url)}
            case .quick:
                if file.ext=="pptx" {SlideClickPreview(file:file.url)}
                else {QuickPane(url:file.url)}
            case .assay: if let assay{AssayPane(details:assay)}
            case .unknown: EmptyPanel(icon:"viewfinder",title:"用专用软件查看仪器原件",detail:"此格式保留原样。请点「打开原件」，或在 Fiji / Bio-Formats 等支持该格式的软件中打开。")
            case .fallback: EmptyPanel(icon:"exclamationmark.triangle",title:"无法在此预览",detail:error+" 可用相应原应用打开。")
            }
        }
        .task(id:file.url){await prepare()}
        .alert("无法打开原应用",isPresented:Binding(get:{!nativeIssue.isEmpty},set:{if !$0{nativeIssue=""}})){
            Button("好",role:.cancel){nativeIssue=""}
        } message:{Text(nativeIssue)}
        .onChange(of:sheet){_ in loadSheet()}
        .onChange(of:mode){m in
            if isUISmoke {print("UI_PREVIEW \(file.ext) \(m)")}
        }
    }
    var canMeasure:Bool{imageFormats.contains(file.ext) || instrumentFormats.contains(file.ext)}
    var outputLocation:String {
        let dir=file.url.deletingLastPathComponent()
        let path=archiveRoot.map{FolderArchive.relative(dir,$0)} ?? ""
        return "保存到："+(path.isEmpty ? dir.lastPathComponent:path)
    }
    func openOriginal(){
        if let specialist=SpecialistApp.forExtension(file.ext) {
            guard let app=specialistURL ?? specialist.url else{nativeIssue="这台 Mac 没找到 "+specialist.rawValue;return}
            open(with:app)
        }else if let app=ArchiveNativeEditor.supported(file.ext)?.url {
            open(with:app)
        }else if !NSWorkspace.shared.open(file.url){nativeIssue="没有找到能打开这类文件的应用。"}
    }
    @MainActor func openImageJ(){
        guard let app=ImageJHandoff.app else{nativeIssue="未找到 Fiji 或 ImageJ；请先安装。";return}
        guard let makeArchiveTarget else{nativeIssue="请先打开档案根目录。";return}
        do {
            let target=try makeArchiveTarget()
            if try ImageJHandoff.launchBundledLegacy(app:app,file:file.url,target:target,onEvent:onMeasured){return}
        }
        catch{nativeIssue=error.localizedDescription;return}
        open(with:app)
        nativeIssue="这个 ImageJ/Fiji 不支持自动归档。可用原软件导出，再用「归档结果」。"
    }
    func open(with app:URL){
        NSWorkspace.shared.open([file.url],withApplicationAt:app,configuration:.init()){_,err in
            if let err {DispatchQueue.main.async{nativeIssue=err.localizedDescription}}
        }
    }
    var meta:String {
        var m=[file.ext.uppercased(),ByteCountFormatter.string(fromByteCount:Int64(file.size),countStyle:.file)]
        if !dimensions.isEmpty {m.append(dimensions)}
        if let d=file.date {m.append(d.formatted(date:.abbreviated,time:.shortened))}
        return m.filter{!$0.isEmpty}.joined(separator:"  ·  ")
    }
    @MainActor func prepare() async {
        let u=file.url,e=file.ext
        error="";mode = .loading;specialistURL=SpecialistApp.forExtension(e)?.url
        if e=="pzfx" || e=="wsp" || e=="wspt" || e=="fcs" {
            let contextualRoot=archiveRoot
            let result=await Task.detached(priority:.userInitiated){Result{
                if e=="fcs"{return try AssaySummary.fcs(u)}
                if e=="wsp" || e=="wspt"{return try AssaySummary.workspace(u,root:contextualRoot)}
                let p=try PrismBook.load(u)
                let data=p.sheets.prefix(100).map{[$0.name,String($0.editRanges.count),$0.readOnly ? "只读":"可编辑原有数值"]}
                return AssaySummary(heading:"Prism · "+String(p.sheets.count)+" 张数据表",note:"PZFX 的图和分析设置保留不改；点「在此编辑」可打开数据网格。",columns:["数据表","可编辑格","状态"],rows:data)
            }}.value
            guard !Task.isCancelled else{return}
            switch result{case .success(let v):assay=v;mode = .assay
            case .failure(let err):error=err.localizedDescription;mode = .fallback}
        }
        else if e=="ai" || e=="ait" {
            if let h=try? FileHandle(forReadingFrom:u){
                defer{try? h.close()}
                let pdf=Data("%PDF-".utf8)
                if (try? h.read(upToCount:5))==pdf {dimensions="PDF 兼容预览";mode = .pdf}
                else{error="此 Illustrator 文件未包含可用的 PDF 兼容内容。";mode = .fallback}
            }else{error="无法读取 Illustrator 文件。";mode = .fallback}
        }
        else if ["prism","pzf","jo","acs","lmd"].contains(e) {
            error="保留专用格式原件；此版本不解释它的内部编辑数据。"
            mode = .fallback
        }
        else if e == "pdf" {mode = .pdf}
        else if instrumentFormats.contains(e){mode = .unknown}
        else if e == "xlsx" {
            let available=await Task.detached(priority:.userInitiated){sheetList(u)}.value
            guard !Task.isCancelled else{return}
            if let first=available.first {sheets=available;sheet=first;mode = .table}
            else {mode = .quick}
        }
        else if ["csv","tsv"].contains(e) || (textFormats.contains(e) && e != "rtf") {
            let preview=await Task.detached(priority:.userInitiated){ArchiveTextPreview.read(u)}.value
            guard !Task.isCancelled else{return}
            if let preview {
                if ["csv","tsv"].contains(e){
                    let separator=ArchiveDelimited.separator(for:e,in:preview.text)
                    rows=parseDelimited(preview.text,separator:separator,truncated:preview.truncated)
                    copyRows=rows;previewPrefix=preview.truncated;mode = .table
                } else{
                    contents=preview.text+(preview.truncated ? "\n\n［仅预览文件开头约 1 MB］":"");mode = .text
                }
            } else {error="无法识别文本编码。";mode = .fallback}
        }
        else if imageFormats.contains(e) {
            if let src=CGImageSourceCreateWithURL(u as CFURL,nil),let props=CGImageSourceCopyPropertiesAtIndex(src,0,nil) as? [CFString:Any] {
                if let w=props[kCGImagePropertyPixelWidth] as? Int,let h=props[kCGImagePropertyPixelHeight] as? Int {dimensions="\(w) × \(h) 像素"}
                let options=[kCGImageSourceCreateThumbnailFromImageAlways:true,kCGImageSourceThumbnailMaxPixelSize:4000,kCGImageSourceCreateThumbnailWithTransform:true] as CFDictionary
                if let c=CGImageSourceCreateThumbnailAtIndex(src,0,options){img=NSImage(cgImage:c,size:NSSize(width:c.width,height:c.height))}
            }
            mode = .image
        }
        else{mode = .quick}
    }
    func loadSheet(){
        guard let sheet else{return}
        let u=file.url
        rows=[];copyRows=[];sheetImages=[];error=""
        let nonce=UUID();sheetRequest=nonce
        Task {
            let output=await Task.detached(priority:.userInitiated){
                (xlsxPreview(u,sheet),OfficePreviewCopy.sheetPictures(u,sheet:sheet))
            }.value
            guard sheetRequest==nonce && self.sheet == sheet else{return}
            rows=output.0?.display ?? [];copyRows=output.0?.copy ?? [];sheetImages=output.1
            error=output.0 == nil ? "表格太大、已加密，或采用了暂不支持的格式。":""
        }
    }
}

