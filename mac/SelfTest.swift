import Foundation

func runArchiveTests() throws {
    let f=FileManager.default
    let base=f.temporaryDirectory.appendingPathComponent("FolderArchiveTest-"+UUID().uuidString,isDirectory:true)
    defer{try? f.removeItem(at:base)}
    let rawRoot=base.appendingPathComponent("档案",isDirectory:true)
    let two=rawRoot.appendingPathComponent("GCNT3/qPCR/2026-12-07",isDirectory:true)
    let one=rawRoot.appendingPathComponent("WFS1/WB/第一批",isDirectory:true)
    let external=base.appendingPathComponent("外部",isDirectory:true)
    for d in [one,two,external]{try f.createDirectory(at:d,withIntermediateDirectories:true)}
    let root=FolderArchive.canonical(rawRoot)
    let a=FolderArchive.canonical(one),b=FolderArchive.canonical(two),outside=FolderArchive.canonical(external)
    let original=a.appendingPathComponent("结果.csv"), source=outside.appendingPathComponent("结果.csv")
    try Data("A,B\n1,2\n".utf8).write(to:original)
    try Data("A,B\n3,4\n".utf8).write(to:source)
    try Data("说明".utf8).write(to:b.appendingPathComponent("notes.md"))
    let symlink=root.appendingPathComponent("外部链接",isDirectory:true)
    try f.createSymbolicLink(at:symlink,withDestinationURL:outside)
    func must(_ condition:Bool,_ detail:String) throws {
        guard condition else{throw ReadIssue(detail)}
    }
    let initial=try FolderArchive.index(root)
    try must(initial.tree.children?.count==2,"根级应只有两个真实项目")
    try must(initial.sections[a]?.first?.kind=="数据表"&&initial.sections[b]?.first?.title=="notes.md","按真实目录分组并识别类型")
    let allFiles = initial.matchingSections(in: root, descendants: true, query: "", kind: nil)
    try must(allFiles.map { $0.0 } == [b, a], "只列出有文件的分组，并按路径自然排序")
    let query = "  第一批  CSV  结果 "
    let filtered = initial.matchingSections(in: root, descendants: true, query: query, kind: "数据表")
    try must(filtered.map { $0.0 } == [a] && filtered.first?.1.map { $0.url } == [original],
             "路径和文件名可分别满足不同关键词，并保留类型筛选")
    try must(initial.visibleEntry(original, in: root, descendants: true, query: query, kind: "数据表")?.url == original &&
             initial.visibleEntry(original, in: root, descendants: false, query: query, kind: "数据表") == nil,
             "预览和当前列表使用同一筛选范围")
    let directGroups = initial.matchingSections(in: a, descendants: false, query: "", kind: nil)
    try must(directGroups.count == 1 && directGroups[0].1.map { $0.url } == [original] &&
             initial.matchingSections(in: root, descendants: false, query: "", kind: nil).isEmpty,
             "只看当前层时不包含子目录文件")
    print("PASS: archive group order, multiword path and name search, type filters and current-folder selection")
    let copied=FolderArchive.copy([source],to:a,root:root)
    try must(copied.files.count==1&&copied.files.first?.lastPathComponent=="结果 (2).csv","同名自动加编号")
    let old=try Data(contentsOf:original),new=try Data(contentsOf:copied.files[0]),src=try Data(contentsOf:source)
    try must(new==src&&old != new,"外部原件和已有文件均不改动")
    let same=FolderArchive.copy([original],to:a,root:root)
    try must(same.skipped==1&&same.files.isEmpty,"同文件夹原件不重复复制")
    try must(FolderArchive.copy([source],to:symlink,root:root).failed.count==1,"不通过链接写到根目录以外")
    try must(FolderArchive.copy([source],to:outside,root:root).failed.count==1,"拒绝根目录之外的目标")
    let child=try FolderArchive.addFolder(to:b,root:root,name:"复测")
    let second=FolderArchive.copy([source],to:child,root:root)
    let after=try FolderArchive.index(root)
    try must(second.files.count==1&&after.sections[child]?.first?.title=="结果.csv","文件落在当前所选子文件夹，刷新自动重分组")
    try must(after.sections[a]?.count==2&&after.sections[b]?.count==1,"其他分组保持不变")
    let v=parseDelimited("a,b\r\n\"c,d\",\"e\"\"f\"\r\n",separator:",")
    try must(v==[["a","b"],["c,d","e\"f"]],"既有 CSV 解析保留")
    let madeFolder=try FolderArchive.create(.folder,name:"数据汇总",at:child,root:root)
    let targets:[(ArchiveNewType,String,String)]=[(.excel,"统计2026.v1","统计2026.v1.xlsx"),(.word,"报告.docx","报告.docx"),(.powerPoint,"汇报","汇报.pptx"),(.text,"记事","记事.txt"),(.csv,"记录","记录.csv"),(.markdown,"说明","说明.md")]
    for (kind,requested,expected) in targets {
        let file=try FolderArchive.create(kind,name:requested,at:madeFolder,root:root)
        let bytes=try Data(contentsOf:file)
        let template=try kind.contents(resources:Bundle.main.resourceURL)
        try must(file.lastPathComponent==expected&&file.deletingLastPathComponent().path==madeFolder.path&&bytes==template,"新建的类型、路径、后缀和内容均精确")
        var rejected=false
        do {_ = try FolderArchive.create(kind,name:requested,at:madeFolder,root:root)} catch { rejected=true }
        let afterDuplicate=try Data(contentsOf:file)
        try must(rejected&&afterDuplicate==bytes,"重复文件名不会覆盖")
    }
    let book=madeFolder.appendingPathComponent("统计2026.v1.xlsx")
    let sheets=sheetList(book)
    try must(sheets.count==1 && xlsxRows(book,sheets[0])?.isEmpty==true,"Excel 空白工作簿可由应用预览读取")
    for bad in ["../坏路径","..",".隐藏"," ","冲突.docx"] {
        var rejected=false
        do {_ = try FolderArchive.create(.excel,name:bad,at:madeFolder,root:root)} catch {rejected=true}
        try must(rejected,"拒绝非法名称和错误后缀")
    }
    let updated=try FolderArchive.index(root)
    try must(updated.sections[madeFolder]?.count==6,"实际目录自动收录六个新文件")
    let bookBefore=try Data(contentsOf:book)
    let edit=try WorkbookEditBook.load(book)
    let worksheet=edit.sheets[0].id
    let values=["A1":"2","A2":"4","B1":"备注","B2":"=AVERAGE(A1:A2)"]
    try must(ArchiveFormula.preview("B2",cells:values)=="3","公式预览 AVERAGE")
    try must(ArchiveFormula.preview("B2",cells:["B2":"=B2+1"]).contains("CYCLE"),"循环引用不执行")
    let workbookCopy=madeFolder.appendingPathComponent("新版统计.xlsx")
    try edit.saveCopy(to:workbookCopy,changes:[worksheet:values])
    let openedCopy=try WorkbookEditBook.load(workbookCopy)
    let originalAfter=try Data(contentsOf:book)
    try must(openedCopy.sheets[0].cells["B2"]=="=AVERAGE(A1:A2)"&&openedCopy.sheets[0].cells["B1"]=="备注"&&originalAfter==bookBefore,"公式和文字回写副本，原件逐字节不变")
    let styled=madeFolder.appendingPathComponent("格式验证.xlsx")
    let styles=[worksheet:["B2":SheetStyleChange(bold:true,number:.percent,fill:"FFFFF2CC"),"D9":SheetStyleChange(bold:true)]]
    try openedCopy.saveCopy(to:styled,changes:[:],formats:styles)
    let reopened=try WorkbookEditBook.load(styled)
    try must(reopened.look(worksheet,"B2").bold && reopened.look(worksheet,"B2").number == .percent && reopened.look(worksheet,"B2").background=="FFFFF2CC","xlsx 加粗填充和百分比确实写入副本")
    try must(reopened.look(worksheet,"D9").bold && reopened.sheets[0].cells["B2"]=="=AVERAGE(A1:A2)","空白格可有格式，格式操作不移除已有公式")
    try must(SheetFill.translated("=SUM(A1:B2)+$C1+D$1+$E$1",rows:1,columns:2)=="=SUM(C2:D3)+$C2+F$1+$E$1","范围、绝对和混合引用相对填充")
    try must(SheetFill.translated("=IF(A1=1,\"A1\",LOG10(A1))",rows:1,columns:0)=="=IF(A2=1,\"A1\",LOG10(A2))","填充不改动字符串或函数名称")
    try must(SheetFill.translated("=Sample!A1",rows:1,columns:0)==nil,"不静默平移跨表公式")
    let checks=["COUNTIF(A1:A3,\">2\")":"2","SUMIF(B1:B3,\"a*\",A1:A3)":"6","AVERAGEIFS(A1:A3,A1:A3,\">2\",B1:B3,\"a*\")":"4",
                "COUNTIFS(B1:B3,\"a*\",A1:A3,\">2\")":"1","IFERROR(3/0,5)":"5","ROUNDUP(-1.234,2)":"-1.24","ROUNDDOWN(-1.239,2)":"-1.23",
                "XLOOKUP(\"apple\",B1:B3,A1:A3)":"2","VLOOKUP(4,A1:B3,2,FALSE)":"apricot","INDEX(A1:B3,MATCH(6,A1:A3,0),2)":"pear",
                "AND(TRUE,NOT(FALSE))":"TRUE","CONCAT(B1,\" / \",B2)":"apple / apricot","COUNTA(B1:B4)":"3"]
    for (f,expected) in checks {
        let computed=ArchiveFormula.preview("C1",cells:["A1":"2","A2":"4","A3":"6","B1":"apple","B2":"apricot","B3":"pear","C1":"="+f])
        try must(computed==expected,"公式 "+f+" 实际 "+computed+"，预期 "+expected)
    }
    try must(ArchiveFormula.preview("A1",cells:["A1":"=SUM('原始 数值'!A1:A2)+MAIN!A2","A2":"1"],sheet:"Main",tables:["原始 数值":["A1":"3","A2":"4"]])=="8","跨表中文名称和范围")
    try must(ArchiveFormula.preview("A1",cells:["A1":"=Other!A1"],sheet:"Main",tables:["OTHER":["A1":"=Main!A1"]])=="#CYCLE!","跨工作表循环引用")
    let q = "=IF(A1=\"不可选,格\", "
    try must(FormulaPointing.expectsReference(q,q.utf16.count),"公式参数位置自动选引用")
    let payload = "=IF(A1=\"不可选,"
    try must(!FormulaPointing.expectsReference(payload,payload.utf16.count),"引号内方向键仍编辑文字")
    try must(!FormulaPointing.expectsReference("=SUM(A1",7),"输入单元格后方向键可编辑文本")
    try must(FormulaPointing.reference(.init(r:3,c:1),.init(r:1,c:0),1)=="$A$2:$B$4","引用范围排序和绝对锁定")
    try must(FormulaPointing.reference(.init(r:7,c:2),.init(r:7,c:2),2)=="C$8","单格行锁定")
    print("PASS: keyboard formula reference context, reversed ranges, and reference locks")
    print("PASS: XLSX styles with blank cells, formula preservation, relative fills and 13 added formula cases")
    let csvText=ArchiveTextFile(value:"样本,说明\r\nA,\"换\r\n行\"\r\n",encoding:.utf8,bom:Data([239,187,191]))
    let csvEditable=try ArchiveDelimited(source:csvText,separator:",")
    let csvUpdated=try csvEditable.encoded(changes:["B2":"另一,例","A3":"样本 B"])
    let csvOutput=madeFolder.appendingPathComponent("验证副本.csv")
    try csvUpdated.write(to:csvOutput)
    let csvReload=try ArchiveDelimited.load(csvOutput)
    try must(csvReload.cells["B2"]=="另一,例" && csvReload.cells["A3"]=="样本 B" && csvReload.source.bom==csvText.bom,"CSV 引号、值、追加和 UTF-8 BOM")
    let saveDir=try FolderArchive.addFolder(to:b,root:root,name:"原件保存验证")
    let sourceCSV=saveDir.appendingPathComponent("待保存.csv")
    let data1=Data("A,B\n1,2\n".utf8),data2=Data("A,B\n3,4\n".utf8),data3=Data("A,B\n5,6\n".utf8)
    try data1.write(to:sourceCSV)
    try f.setAttributes([.posixPermissions:0o640],ofItemAtPath:sourceCSV.path)
    let initialStamp=try EditAuxSourceStamp(sourceCSV)
    let direct=try ArchiveOriginalSave.run(source:sourceCSV,root:root,expected:initialStamp){try data2.write(to:$0,options:.withoutOverwriting)}
    let newCSV=try Data(contentsOf:sourceCSV),oldCSV=try Data(contentsOf:direct.backup)
    try must(newCSV==data2 && oldCSV==data1 && ((direct.stamp?.permissions ?? 0) & 0o777) == 0o640,"写回 CSV、备份逐字节一致、保留 POSIX 权限")
    let secondDirect=try ArchiveOriginalSave.run(source:sourceCSV,root:root,expected:direct.stamp!){try data3.write(to:$0,options:.withoutOverwriting)}
    let backup2=try Data(contentsOf:secondDirect.backup)
    try must(backup2==data2 && secondDirect.backup != direct.backup,"重复原件保存生成独立备份")
    var conflict=false
    do {_ = try ArchiveOriginalSave.run(source:sourceCSV,root:root,expected:initialStamp){try data1.write(to:$0)}}catch{conflict=true}
    let afterConflict=try Data(contentsOf:sourceCSV)
    try must(conflict && afterConflict==data3,"过时的文件版本拒绝覆盖")
    let raceStamp=try EditAuxSourceStamp(sourceCSV)
    var duringStage=false
    do {_ = try ArchiveOriginalSave.run(source:sourceCSV,root:root,expected:raceStamp){
          try data2.write(to:$0); try data1.write(to:sourceCSV)
    }}catch{duringStage=true}
    let duringBytes=try Data(contentsOf:sourceCSV)
    try must(duringStage && duringBytes==data1,"暂存期间的外部写入不会被覆盖")
    let directBook=saveDir.appendingPathComponent("直存工作簿.xlsx")
    try f.copyItem(at:book,to:directBook)
    let bookSnapshot=try ArchiveOriginalSave.openSnapshot(directBook)
    let replacement=try ArchiveOriginalSave.run(source:directBook,root:root,expected:bookSnapshot.0){
        try bookSnapshot.1.writeEdited(to:$0,edits:[worksheet:values],formats:styles,text:"")
    }
    let origBookBackup=try Data(contentsOf:replacement.backup)
    let actual=try WorkbookEditBook.load(directBook)
    try must(actual.sheets[0].cells["B2"]=="=AVERAGE(A1:A2)" && actual.look(worksheet,"B2").bold && origBookBackup==bookBefore,"XLSX 写回保留公式、格式和原始二进制备份")
    let blockDir=try FolderArchive.addFolder(to:b,root:root,name:"无备份不保存")
    let badBackup=blockDir.appendingPathComponent(ArchiveOriginalSave.backupFolder)
    try f.createSymbolicLink(at:badBackup,withDestinationURL:outside)
    let notOverwritten=blockDir.appendingPathComponent("原表.csv")
    try data1.write(to:notOverwritten)
    let originalStamp=try EditAuxSourceStamp(notOverwritten)
    var symlinkRejected=false
    do {_ = try ArchiveOriginalSave.run(source:notOverwritten,root:root,expected:originalStamp){try data2.write(to:$0)}}catch{symlinkRejected=true}
    let origBytes=try Data(contentsOf:notOverwritten)
    try must(symlinkRejected && origBytes==data1,"不能备份或备份目录是链接时不覆盖")
    print("PASS: original save, undo backup bytes, repeat saves, permission retention, stale snapshot/writer conflict, XLSX integrity and backup symlink refusal")
    let pzfx=saveDir.appendingPathComponent("分组.pzfx")
    let output=saveDir.appendingPathComponent("分组副本.pzfx")
    let prismXML = """
    <?xml version="1.0" encoding="UTF-8"?>
    <GraphPadPrismFile PrismXMLVersion="5.00">
      <TableSequence><Ref ID="Table0" /></TableSequence>
      <Table ID="Table0" TableType="OneWay" YFormat="replicates" Replicates="1">
        <Title>原始实验</Title><YColumn><Title>对照</Title><Subcolumn><d>4</d><d>8</d><d Excluded="1">13</d></Subcolumn></YColumn>
        <YColumn><Title>处理</Title><Subcolumn><d>5</d><d>9</d></Subcolumn></YColumn>
      </Table><Template>opaqueDontRewrite</Template>
    </GraphPadPrismFile>
    """
    try Data(prismXML.utf8).write(to:pzfx)
    let prism=try PrismBook.load(pzfx)
    try must(prism.sheets.first?.editRanges.count==4 && prism.sheets.first?.cells["B2"]=="5","读取 Prism 表和实测数值坐标")
    try prism.write(to:output,changes:["Table0":["A2":"44","B3":"9"]])
    let outputData=try Data(contentsOf:output)
    try must(outputData==Data(prismXML.replacingOccurrences(of:"<d>4</d>",with:"<d>44</d>").utf8),"PZFX 只改指定数值，图形和分析原始文本字节不变")
    var blockExcluded=false
    do{try prism.validate(sheet:"Table0",edits:["A4":"100"])}catch{blockExcluded=true}
    try must(blockExcluded,"不能改被排除的 Prism 数据格")
    let fcs=saveDir.appendingPathComponent("测试.fcs")
    let textData=Data("|$TOT|2|$PAR|2|$P1N|FSC-A|$P2N|FL1-A|$P2S|FITC|$P1R|1024|".utf8)
    func field(_ x:Int)->String{String(format:"%8d",x)}
    let h="FCS3.1    "+field(58)+field(57+textData.count)+String(repeating:" ",count:32)
    try (Data(h.utf8)+textData).write(to:fcs)
    let meta=try AssaySummary.fcs(fcs)
    try must(meta.rows.count==2 && meta.rows[1]==["2","FL1-A","FITC",""],"FCS 获取通道和标记，不读取数据段")
    let wsp=saveDir.appendingPathComponent("样本.wsp")
    try Data("<Workspace><SampleList><Sample><DataSet uri=\"测试.fcs\"/></Sample><Sample><DataSet uri=\"../缺失.fcs\"/></Sample><Sample><DataSet uri=\"https://example.com/remote.fcs\"/></Sample></SampleList></Workspace>".utf8).write(to:wsp)
    let summary=try AssaySummary.workspace(wsp,root:root)
    try must(summary.rows.count==3 && summary.rows[0][2]=="档案内可找到" && summary.rows[1][2]=="未确认在档案内" && summary.rows[2][2]=="未确认在档案内","FlowJo 本地 FCS 依赖检查及外部路径隔离")
    let table=["A1":"1","A2":"4","A3":"16","D1":"=GEOMEAN(A1:A3)","D2":"=VAR.S(A1:A2)","D3":"=MEDIAN(A1:A3)","D4":"=LOG10(100)","D5":"=SUM(A1:B1)","B1":"'0007"]
    try must(ArchiveFormula.preview("D1",cells:table)=="4" && ArchiveFormula.preview("D2",cells:table)=="4.5"
        && ArchiveFormula.preview("D3",cells:table)=="4" && ArchiveFormula.preview("D4",cells:table)=="2"
        && ArchiveFormula.preview("D5",cells:table)=="1","新增表内实验计算，排除文本编号")
    try must(XLSXFormulaStorage.format("IFNA(XLOOKUP(1,A1:A2,B1:B2),\"VAR.S(\" )",forStorage:true) == "_xlfn.IFNA(_xlfn.XLOOKUP(1,A1:A2,B1:B2),\"VAR.S(\" )","新版函数序列化，同时保留引号中的字面量")
    let compat=saveDir.appendingPathComponent("函数兼容.xlsx")
    try edit.saveCopy(to:compat,changes:[worksheet:table])
    let reloadedCompat=try WorkbookEditBook.load(compat)
    try must(reloadedCompat.sheets[0].cells["B1"]=="'0007"&&reloadedCompat.sheets[0].cells["D2"]=="=VAR.S(A1:A2)","样本编号和新版 Excel 函数往返读写")
    print("PASS: Prism surgical edits, protected cells, FCS and FlowJo reference checks, 5 formula/typing cases, Excel OOXML roundtrip")
    let tied=try ExperimentDestination(file:original,root:root)
    let drift=try ExperimentDestination(file:b.appendingPathComponent("notes.md"),root:root)
    let result=outside.appendingPathComponent("measure.csv")
    try Data("Area,Mean\n4,12\n".utf8).write(to:result)
    let first=tied.put([result]), secondResult=tied.put([result])
    try must(tied.url==a && drift.url==b && first.files.first?.deletingLastPathComponent()==a && secondResult.files.first?.lastPathComponent=="measure (2).csv","结果固定进打开原件的目录，重名不能覆盖")
    try must(!FolderArchive.exists(b.appendingPathComponent("measure.csv")),"切换浏览后也不串到其他实验")
    let separate=try FolderArchive.addFolder(to:root,root:root,name:"替换测试")
    let anchor=separate.appendingPathComponent("原图.png")
    try Data([4]).write(to:anchor)
    let anchored=try ExperimentDestination(file:anchor,root:root)
    try f.moveItem(at:separate,to:root.appendingPathComponent("原目录已移走"))
    try f.createDirectory(at:separate,withIntermediateDirectories:false)
    try Data([5]).write(to:anchor)
    let refused=anchored.put([result])
    try must(refused.files.isEmpty && !refused.failed.isEmpty && !FolderArchive.exists(separate.appendingPathComponent("measure.csv")),"旧会话拒绝同路径替换的目录")
    try runNativeRoundTripTests(base:base,root:root,folder:madeFolder)
    print("PASS: folder grouping, original bytes, collision, same folder skip, symlink and out-of-root guards, new nested folder + six file types, exact Office template bytes, filename validation, duplicates, Excel and CSV preview")
}

func runNativeRoundTripTests(base:URL,root:URL,folder:URL)throws{
    func check(_ b:Bool,_ m:String)throws{guard b else{throw ReadIssue(m)}}
    let drafts=base.appendingPathComponent("native-drafts",isDirectory:true)
    for (ext,kind) in [("docx",ArchiveNewType.word),("xlsx",.excel),("pptx",.powerPoint)]{
        let orig=try FolderArchive.create(kind,name:"原版测试-"+ext,at:folder,root:root)
        let data=try Data(contentsOf:orig)
        let noChange=try NativeRoundTrip.begin(orig,root:root,in:drafts)
        var refused=false
        do {_=try noChange.saveOriginal()}catch{refused=true}
        try check(refused,"没有编辑不能回写")
        var modified=data
        guard modified.suffix(2)==Data([0,0]) else{throw ReadIssue("测试模板不是预期 ZIP")}
        modified.replaceSubrange((modified.count-2)..<modified.count,with:[1,0])
        modified.append(65)
        try modified.write(to:noChange.draft,options:.atomic)
        let export=folder.appendingPathComponent("原版副本."+ext)
        try noChange.export(export)
        let exported=try Data(contentsOf:export)
        let originalBefore=try Data(contentsOf:orig)
        try check(exported==modified && data==originalBefore,"另存必须保留原件且逐字节复制原软件结果")
        let backup=try noChange.saveOriginal()
        let origAfter=try Data(contentsOf:orig), old=try Data(contentsOf:backup)
        try check(origAfter==modified && old==data,"回写及备份逐字节无损")
        refused=false
        do {_=try noChange.saveOriginal()}catch{refused=true}
        try check(refused,"老会话不能覆盖已经更新过的原文件")
        let corrupt=try NativeRoundTrip.begin(orig,root:root,in:drafts)
        try Data("not a document".utf8).write(to:corrupt.draft,options:.atomic)
        refused=false
        do {_=try corrupt.saveOriginal()}catch{refused=true}
        try check(refused,"损坏工作副本不能回写")
    }
    try check(ArchiveNativeEditor.supported("pzfx")==nil && SpecialistApp.forExtension("pzfx") == .prism,"PZFX 应直接交给 Prism，而非走工作副本流程")
    print("PASS: WPS guarded round trips; Prism routed directly to native app")
}
