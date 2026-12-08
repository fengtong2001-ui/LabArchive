import Foundation
import Glibc
func auditProducedResults(_ root:URL) throws {
    let s=try FolderArchive.index(root)
    let target = ["WFS1/WB/实验 甲":["12","12","24"],"GCNT3/qPCR/实验 乙":["95"]]
    for (expected,values) in target.sorted(by:{$0.key < $1.key}) {
        let folder=FolderArchive.canonical(root.appendingPathComponent(expected,isDirectory:true))
        let rows=try (s.sections[folder] ?? []).filter{$0.title.contains("-ROI-")}.map { entry in
            guard entry.kind=="数据表",
                  let row=parseDelimited(try String(contentsOf:entry.url,encoding:.utf8),separator:",").last,
                  row.count==11 else {throw ReadIssue("结果 CSV 不能由实验档案读取。")}
            return row[7]
        }
        guard rows.sorted()==values else{throw ReadIssue("目录或测量不符：\(expected) \(rows)")}
        print("PASS archive reindexed actual ImageJ CSV: \(expected) => \(rows.sorted())")
    }
}
do {
    if CommandLine.arguments.count==3 && CommandLine.arguments[1]=="--verify-copy-preview" {
        let dir=URL(fileURLWithPath:CommandLine.arguments[2],isDirectory:true)
        try verifyOfficePreviewCopyFixture(dir)
        exit(0)
    }
    if CommandLine.arguments.count == 3 && CommandLine.arguments[1] == "--verify-demo-archive" {
        let input=URL(fileURLWithPath:CommandLine.arguments[2],isDirectory:true)
        let snap=try FolderArchive.index(input)
        let populated=snap.sections.filter{!$0.value.isEmpty}
        try requireDelimited(populated.count==2 && snap.blocked==0 && !snap.capped,"Expected two complete independent experiment groups")
        let expected=["项目甲":12,"项目乙":95]
        for (folder,files) in populated {
            let project=folder.deletingLastPathComponent().deletingLastPathComponent().lastPathComponent
            guard let mean=expected[project], files.count==5,
                  let table=files.first(where:{$0.title=="结果草表.csv"}),
                  let bitmap=files.first(where:{$0.title=="同名.png"}) else{throw ReadIssue("Invalid synthetic experiment folder")}
            let loaded=try ArchiveDelimited.load(table.url)
            let png=try Data(contentsOf:bitmap.url)
            try requireDelimited(loaded.cells["A2"]=="0007" && loaded.cells["B2"]==String(mean) &&
                                 bitmap.kind=="图片" && png.prefix(8)==Data([137,80,78,71,13,10,26,10]),
                                 "Demo expectation disagrees with the actual image or table")
            print("PASS actual archive index reads \(project) separately: 5 files, text ID 0007, expected ImageJ mean \(mean)")
        }
        exit(0)
    }
    if CommandLine.arguments.count == 4 && ["--edit-fixture-xlsx","--style-fixture-xlsx","--numeric-fixture-xlsx"].contains(CommandLine.arguments[1]) {
        let input=URL(fileURLWithPath:CommandLine.arguments[2])
        let output=URL(fileURLWithPath:CommandLine.arguments[3])
        let book=try WorkbookEditBook.load(input)
        guard let sheet=book.sheets.first(where:{$0.name=="数据" && !$0.readOnly}) else{
            throw ReadIssue("Fixture sheet is not editable")
        }
        if CommandLine.arguments[1]=="--style-fixture-xlsx" {
            try book.saveCopy(to:output,changes:[:],formats:[sheet.id:["A1":.init(bold:true)]])
        }else if CommandLine.arguments[1]=="--numeric-fixture-xlsx" {
            try book.saveCopy(to:output,changes:[sheet.id:[
                "A2":"0007","A3":"1234567890123456","A4":"1e-999",
                "B2":"0.123456789012345","B3":"1.23456789012345e5",
                "B4":"=COUNT(B2:B3)","B5":"=SUM(B2:B3)"]])
        }else {
            try book.saveCopy(to:output,changes:[sheet.id:["B2":"18","A3":"0008","B4":"=SUM(B2:B3)","C2":"记录：原件保持不变"]])
        }
        print("PASS fixture saved using actual archive workbook editor")
        exit(0)
    }
    try runArchiveTests()
    try testXLSXEscapedTextRoundTrip()
    try testSparseXLSXPreviewRows()
    try testFormulaLiteralCompatibility()
    try testFormulaCachePreviewLabels()
    try testDelimitedDialect()
    try testDelimitedPreviewAgreement()
    try testLimitedTextPreview()
    try testDelimitedRawPreservation()
    try testTextEncodingBoundaries()
    try testDelimitedEmptyRecord()
    try testFolderBrowseScope()
    try testCooperativeArchiveRescan()
    try testFolderAncestors()
    try testVisibleFileSelection()
    try testOriginalSavePrivateStaging()
    try testDiscoverOriginalBackups()
    try testPublishEditedCopy()
    try testNativeRejectsInvalidMainPart()
    try testBoundedArchiveBytes()
    try testNight97()
    try testNight96()
    try testNight95()
    try testNight94()
    try testNight93()
    try testNight92()
    try testNight91()
    try testNight90()
    try testNight89()
    try testNight88()
    try testNight87()
    try testNight86()
    try testNight85()
    try testNight83()
    try testNight82()
    try testNight81()
    try testNight80()
    try testNight79()
    try testNight77()
    try testNight76()
    try testNight75()
    try testNight74()
    try testNight63()
    try testNight62()
    try testNight61()
    try testNight60()
    try testNight59()
    try testNativeExportTarget()
    try testFolderWriteTarget()
    try testConcurrentFolderWrites()
    try testImageJReceipt()
    try testImageJSpool()
    try testConcurrentSpoolDrain()
    try testBatchedSpoolDrain()
    try testSpoolCleanupWithoutDeletingData()
    try testImageJRecoveryInventory()
    try testReplacedSpool()
    try testImageJSchema()
    try testImageJNaming()
    try testImageJLauncherChoice()
    try testOriginalImageJLinked()
    print("PASS: cloud Swift regression with Linux test adapters")
    if CommandLine.arguments.count == 2 {
        try auditProducedResults(URL(fileURLWithPath:CommandLine.arguments[1],isDirectory:true))
    }
} catch { fputs("FAIL: \(error.localizedDescription)\n",stderr); exit(2) }
