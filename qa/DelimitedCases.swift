import Foundation

func requireDelimited(_ condition:Bool,_ message:String)throws {
    guard condition else{throw ReadIssue(message)}
}

func testDelimitedDialect()throws {
    let dir=FileManager.default.temporaryDirectory.appendingPathComponent(UUID().uuidString,isDirectory:true)
    try FileManager.default.createDirectory(at:dir,withIntermediateDirectories:true)
    defer{try? FileManager.default.removeItem(at:dir)}
    for (name,text,separator) in [
        ("semicolon.csv","\"样本,编号\";结果\r\nS01;10,5\r\n",";"),
        ("multiline.csv","\"样本\r\n,编号\";结果\r\nS01;10,5\r\n",";"),
        ("comma.csv","\"样本;编号\",结果\r\nS01,\"10,5\"\r\n",","),
        ("forced.tsv","样本,编号\t结果\r\nS01\t10,5\r\n","\t")
    ] {
        let file=dir.appendingPathComponent(name)
        try Data(text.utf8).write(to:file)
        let opened=try ArchiveDelimited.load(file)
        try requireDelimited(String(opened.separator)==separator && opened.cells["B2"]=="10,5","Unexpected table dialect: "+name)
        try opened.encoded(changes:["B2":"11,5"]).write(to:file)
        let reopened=try ArchiveDelimited.load(file)
        try requireDelimited(reopened.cells["B2"]=="11,5","Edited value did not survive reload: "+name)
    }
    print("PASS CSV first logical record ignores quoted separators and TSV honors declared tab")
}

func testDelimitedRawPreservation()throws {
    let raw = "\"样本\";说明\r\nS01;\"一行\n第二行\"\nS02;保留 "
    let source = ArchiveTextFile(value:raw,encoding:.utf16BigEndian,bom:Data([254,255]))
    let model=try ArchiveDelimited(source:source,separator:";")
    let untouched=try model.encoded(changes:[:])
    let original=try source.encoded(raw)
    try requireDelimited(untouched==original,"Unchanged CSV did not preserve exact original encoding and record separators")
    let updated=try model.encoded(changes:["A2":"S-02"])
    let expected=try source.encoded("\"样本\";说明\r\nS-02;\"一行\n第二行\"\nS02;保留 ")
    try requireDelimited(updated==expected,"Editing one cell should preserve other lexical fields and mixed record endings")
    let appended=try model.encoded(changes:["A4":"S03"])
    let expectedAppended=try source.encoded(raw+"\r\nS03")
    try requireDelimited(appended==expectedAppended,"Appending a row should reuse the first record ending and not add a trailing newline")
    print("PASS CSV exact untouched bytes, mixed record terminators, quoted line breaks and UTF-16BE BOM")
}

func testTextEncodingBoundaries()throws {
    let dir=FileManager.default.temporaryDirectory.appendingPathComponent(UUID().uuidString,isDirectory:true)
    try FileManager.default.createDirectory(at:dir,withIntermediateDirectories:true)
    defer{try? FileManager.default.removeItem(at:dir)}
    let input=dir.appendingPathComponent("file.txt")
    for bytes:[UInt8] in [[239,187,191,65,0,66], [255,254,65,0,0,0], [254,255,0,65,0], [239,187,191,0xC0,0]] {
        try Data(bytes).write(to:input)
        try requireDelimited((try? ArchiveTextFile.load(input))==nil,"Malformed or binary data passed BOM validation: \(bytes)")
    }
    for (encoding,bom):(String.Encoding,[UInt8]) in [(.utf8,[239,187,191]),(.utf16LittleEndian,[255,254]),(.utf16BigEndian,[254,255])] {
        let sample="UTF: 文本 𝄞\r\n"
        let doc=ArchiveTextFile(value:sample,encoding:encoding,bom:Data(bom))
        let bytes=try doc.encoded(sample)
        try bytes.write(to:input)
        let loaded=try ArchiveTextFile.load(input)
        try requireDelimited(loaded.encoding==encoding && loaded.bom==doc.bom && loaded.value==sample,"BOM encoding lost on valid file")
    }
    let utf8=ArchiveTextFile(value:"",encoding:.utf8,bom:Data([239,187,191]))
    try requireDelimited((try? utf8.encoded("A\0B"))==nil,"Encoder must not create a document that its own loader would reject")
    let limit=try utf8.encoded(String(repeating:"x",count:1_999_997))
    try requireDelimited(limit.count==2_000_000 && (try? utf8.encoded(String(repeating:"x",count:1_999_998)))==nil,"BOM must count against the exact byte limit")
    print("PASS plain text validates recognized BOMs, rejects NUL and malformed bytes, and includes BOM in output size")
}

func testDelimitedEmptyRecord()throws {
    func model(_ value:String)throws->ArchiveDelimited {
        try .init(source:ArchiveTextFile(value:value,encoding:.utf8,bom:Data()),separator:",")
    }
    let inputs=[("标识\nS01",["A2":""],"标识\n\"\""),
                ("S01",["A1":""],"\"\""),
                ("A\r\nB\r\n",["A2":""],"A\r\n\r\n"),
                ("",[:],""),
                ("A\nB,C",["A2":"","B2":""],"A\n,"),
                ("A",["A3":""],"A\n\n\"\"")]
    for (original,changes,expected) in inputs {
        let bytes=try model(original).encoded(changes:changes)
        let roundtrip=try model(String(decoding:bytes,as:UTF8.self))
        let target=try model(expected)
        try requireDelimited(bytes==Data(expected.utf8) && roundtrip.rows==target.rows,"Empty cells did not preserve records: "+original)
    }
    print("PASS clearing the final single-cell CSV record preserves its position; empty original remains empty")
}

func testDelimitedPreviewAgreement()throws {
    let cases=[
        ("CSV","\"样本,号\";测量\r\nS01;12,5\r\n"),
        ("csv","\"样本\n,号\";测量\nS01;12,5"),
        ("tsv","标识,替代\t测量\r\nS01\t12,5"),
        ("csv","样本\n\"\""),
        ("csv","\"\"")
    ]
    for (ext,text) in cases {
        let separator=ArchiveDelimited.separator(for:ext,in:text)
        let editor=try ArchiveDelimited(source:.init(value:text,encoding:.utf8,bom:Data()),separator:separator)
        try requireDelimited(parseDelimited(text,separator:separator)==editor.rows,"Reader and editor disagree around delimiter or empty terminal record")
    }
    print("PASS CSV/TSV preview and editor share delimiter rules and agree on terminal blank records")
}

func testLimitedTextPreview()throws {
    let fm=FileManager.default
    let temp=fm.temporaryDirectory.appendingPathComponent(UUID().uuidString)
    defer{try? fm.removeItem(at:temp)}
    let prefix="编号,说明\r\nS01,完成\r\nS02,\"第一行\n"
    let value=prefix+"玻璃仪器\"\r\n"
    try Data(value.utf8).write(to:temp)
    let utf8=ArchiveTextPreview.read(temp,limit:Data(prefix.utf8).count+1)
    try requireDelimited(utf8?.text==prefix && utf8?.truncated==true,"Do not decode the first byte of a cut UTF-8 scalar as another encoding")
    let list=parseDelimited(utf8?.text ?? "",separator:",",truncated:utf8?.truncated ?? false)
    try requireDelimited(list==[["编号","说明"],["S01","完成"]],"Half a quoted CSV record cannot be displayed as a complete row")
    let wide="编号\r\n𝄞音乐\n"
    let complete=Data([255,254])+(wide.data(using:.utf16LittleEndian)!)
    try complete.write(to:temp)
    let utf16=ArchiveTextPreview.read(temp,limit:2+"编号\r\n".utf16.count*2+3)
    try requireDelimited(utf16?.text=="编号\r\n" && utf16?.truncated==true,"Partial UTF-16 surrogate cannot corrupt the complete prefix")
    try Data("A,B\n1,2".utf8).write(to:temp)
    let full=ArchiveTextPreview.read(temp,limit:20)
    try requireDelimited(full?.truncated==false && parseDelimited(full?.text ?? "",separator:",").count==2,"An intact last row without newline must still be shown")
    print("PASS byte-limited UTF-8/UTF-16 preview hides a truncated logical row and retains intact rows")
}

func testXLSXEscapedTextRoundTrip()throws {
    let f=FileManager.default
    let folder=f.temporaryDirectory.appendingPathComponent(UUID().uuidString,isDirectory:true)
    try f.createDirectory(at:folder,withIntermediateDirectories:false)
    defer{try? f.removeItem(at:folder)}
    let source=try FolderArchive.create(.excel,name:"原始数据",at:folder,root:folder)
    let edited=folder.appendingPathComponent("编码验证.xlsx")
    let book=try WorkbookEditBook.load(source)
    guard let sheet=book.sheets.first else{throw ReadIssue("Missing test sheet")}
    let cell="样本_x0041_x0042_\r换行\n\t𝄞"
    try book.saveCopy(to:edited,changes:[sheet.id:["B2":cell]])
    let rebuilt=try WorkbookEditBook.load(edited)
    let preview=sheetList(edited).first.flatMap{xlsxRows(edited,$0)}
    let xml=zipPart(edited,sheet.id).map{String(decoding:$0,as:UTF8.self)} ?? ""
    try requireDelimited(rebuilt.sheets.first?.cells["B2"]==cell && preview?.dropFirst().first?.last==cell,
                         "XLSX escaped literals and carriage must match in editor and preview")
    try requireDelimited(xml.contains("样本_x005F_x0041_x005F_x0042__x000D_"),
                         "XML does not escape the original leading underscores and carriage correctly")
    try requireDelimited(XLSXFormulaStorage.decodeCellText("_xD834__xDD1E_")=="𝄞" &&
        XLSXFormulaStorage.decodeCellText("_x005F_x0041_")=="_x0041_","Escaped UTF-16 units and literal disambiguation")
    print("PASS XLSX actual cell export and reload preserve adjacent escape-like identifiers, carriage returns and supplementary Unicode")
}

func testSparseXLSXPreviewRows()throws {
    let f=FileManager.default
    let folder=f.temporaryDirectory.appendingPathComponent(UUID().uuidString,isDirectory:true)
    try f.createDirectory(at:folder,withIntermediateDirectories:false)
    defer{try? f.removeItem(at:folder)}
    let source=try FolderArchive.create(.excel,name:"空表",at:folder,root:folder)
    let edited=folder.appendingPathComponent("稀疏.xlsx")
    let far=folder.appendingPathComponent("后面的数据.xlsx")
    let book=try WorkbookEditBook.load(source)
    guard let id=book.sheets.first?.id else{throw ReadIssue("Missing fixture worksheet")}
    try book.saveCopy(to:edited,changes:[id:["C3":"2026","A5":"有记录"]])
    try book.saveCopy(to:far,changes:[id:["A1048576":"在最后"]])
    let nearRows=sheetList(edited).first.flatMap{xlsxRows(edited,$0)}
    let farRows=sheetList(far).first.flatMap{xlsxRows(far,$0)}
    try requireDelimited(nearRows==[[],[],["","","2026"],[],["有记录"]],
        "XLSX preview must keep original sparse row addresses")
    try requireDelimited(farRows?.count==rowLimit+1 && farRows?.allSatisfy{$0.isEmpty}==true,
        "A late XLSX row cannot be relabeled as row 1 or allocate rows beyond preview budget")
    print("PASS sparse XLSX previews keep original row/column addresses without allocating a million empty rows")
}

func testFormulaLiteralCompatibility()throws {
    let f=FileManager.default
    let folder=f.temporaryDirectory.appendingPathComponent(UUID().uuidString,isDirectory:true)
    try f.createDirectory(at:folder,withIntermediateDirectories:false)
    defer{try? f.removeItem(at:folder)}
    let source=try FolderArchive.create(.excel,name:"公式验证",at:folder,root:folder)
    let exported=folder.appendingPathComponent("公式可保存.xlsx")
    let book=try WorkbookEditBook.load(source)
    guard let id=book.sheets.first?.id else{throw ReadIssue("Missing fixture worksheet")}
    let assay = #"=IF(A1="[待复核]|样本""甲""","HYPERLINK() 字样","完成")"#
    let comparisons=[assay,#"=IF(A1="","",CONCAT("[",B1,"]"))"#]
    try book.saveCopy(to:exported,changes:[id:["B2":comparisons[0],"B3":comparisons[1]]])
    let readable=try WorkbookEditBook.load(exported)
    try requireDelimited(readable.sheets.first?.cells["B2"]==comparisons[0] &&
                         readable.sheets.first?.cells["B3"]==comparisons[1],
                         "Quoted sample markers should survive complete XLSX save/reload")
    for (n,formula) in [##"=HYPERLINK("#B2","位置")"##,
                        #"=INDIRECT("[旧表.xlsx]记录!A1")"#,
                        #"='[旧表.xlsx]记录'!A1"#,
                        #"=IF(A1="未结束)"#].enumerated() {
        let rejected=folder.appendingPathComponent("未发布-\(n).xlsx")
        let attempt:Void?=try? book.saveCopy(to:rejected,changes:[id:["B2":formula]])
        try requireDelimited(attempt==nil && !f.fileExists(atPath:rejected.path),
                             "Active links, dynamic indirection and unclosed quotes must remain blocked")
    }
    print("PASS literal brackets, pipe, quotes and function-like text can be saved; active references still fail closed")
}

func testFormulaCachePreviewLabels()throws {
    let document="""
    <worksheet><sheetData><row r="1">
    <c r="A1"><v>42</v></c><c r="B1"><f>SUM(A1:A1)</f><v>999</v></c>
    <c r="C1"><f>SUM(A1:A1)</f><v/></c><c r="D1" t="b"><f>1=1</f><v>1</v></c>
    <c r="E1"><f t="shared" si="1"/><v>5</v></c><c r="F1"><f t="shared" si="1"/></c>
    <c r="G1" t="inlineStr"><is><t>普通记录</t></is></c>
    </row></sheetData></worksheet>
    """
    let parser=SheetXML("rows")
    try requireDelimited(parser.read(Data(document.utf8)) &&
        parser.rows==[["42","缓存：999","=SUM(A1:A1)","缓存：TRUE","缓存：5","公式（无缓存）","普通记录"]],
        "Read-only XLSX preview must distinguish persisted formula caches from numbers and text")
    print("PASS XLSX preview differentiates cached formula values, formulas without caches, shared cells and literals")
}
