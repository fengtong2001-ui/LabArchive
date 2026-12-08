import Foundation
import Glibc

func testFolderWriteTarget() throws {
    let fm = FileManager.default
    let root = FolderArchive.canonical(fm.temporaryDirectory).appendingPathComponent(UUID().uuidString, isDirectory: true)
    let dir = root.appendingPathComponent("原有实验", isDirectory: true)
    let parked = root.appendingPathComponent("移动后", isDirectory: true)
    try fm.createDirectory(at:dir, withIntermediateDirectories:true)
    defer { try? fm.removeItem(at:root) }
    let target = try FolderWriteTarget(dir, root:root)
    try target.check()
    let dialog = try ArchiveCreation(target:dir,root:root,type:.excel)
    try fm.moveItem(at:dir, to:parked)
    try fm.createDirectory(at:dir, withIntermediateDirectories:false)
    do { try target.check(); throw ReadIssue("没有识别原目录被替换") }
    catch let error as ReadIssue where error.localizedDescription.contains("被替换") {}
    var opened = stat(), moved = stat()
    guard fstat(target.fd, &opened) == 0, lstat(parked.path, &moved) == 0,
          opened.st_ino == moved.st_ino, opened.st_dev == moved.st_dev
    else { throw ReadIssue("目录描述符未绑定原目录") }
    let source = root.appendingPathComponent("外部测量.csv")
    try Data("预期保留".utf8).write(to:source)
    let publish = target.put([source], copyAttributes:true)
    let missedReplacement = try fm.contentsOfDirectory(atPath:dir.path)
    let missedOriginal = try fm.contentsOfDirectory(atPath:parked.path)
    guard publish.files.isEmpty, publish.failed.count == 1, missedReplacement.isEmpty, missedOriginal.isEmpty,
          try String(contentsOf:source,encoding:.utf8) == "预期保留"
    else { throw ReadIssue("延迟的导入在已失效目标产生副作用") }
    print("PASS: deferred import refuses replacement without altering either directory or source")
    do { _ = try target.addFolder(name:"不应创建"); throw ReadIssue("新建文件夹未拒绝失效目录") }
    catch let error as ReadIssue where error.localizedDescription.contains("被替换") {}
    do { _ = try dialog.create(.word,name:"停留在对话框后"); throw ReadIssue("已打开的新建对话框跟随同路径替身") }
    catch let error as ReadIssue where error.localizedDescription.contains("被替换") {}
    guard !fm.fileExists(atPath:dir.appendingPathComponent("停留在对话框后.docx").path)
    else { throw ReadIssue("失效对话框创建了文件") }
    print("PASS: creation request survives a type change but refuses a replaced directory")
    let current = try FolderWriteTarget(dir,root:root)
    let existing = dir.appendingPathComponent("链接",isDirectory:false)
    try fm.createSymbolicLink(at:existing,withDestinationURL:parked)
    do { _ = try current.addFolder(name:"链接"); throw ReadIssue("新建文件夹覆盖了链接") }
    catch let error as ReadIssue where error.localizedDescription.contains("同名") {}
    let child = try current.addFolder(name:"有效分类")
    guard child.path == dir.appendingPathComponent("有效分类").path,
          try fm.destinationOfSymbolicLink(atPath:existing.path) == parked.path,
          try fm.contentsOfDirectory(atPath:parked.path).isEmpty
    else { throw ReadIssue("新建文件夹未安全写入预期位置") }
    print("PASS: descriptor-relative mkdir preserves existing links and rejects stale destinations")
    do { _ = try target.create(.excel,name:"不应创建"); throw ReadIssue("新 Excel 未拒绝失效目录") }
    catch let error as ReadIssue where error.localizedDescription.contains("被替换") {}
    let original = dir.appendingPathComponent("已有.txt")
    try Data("不改".utf8).write(to:original)
    do { _ = try current.create(.text,name:"已有"); throw ReadIssue("新文件覆盖原文件") }
    catch let error as ReadIssue where error.localizedDescription.contains("未被覆盖") {}
    let children = try fm.contentsOfDirectory(atPath:dir.path)
    guard try String(contentsOf:original,encoding:.utf8) == "不改",
          !children.contains(where:{$0.hasPrefix(".labarchive-")}),
          try fm.contentsOfDirectory(atPath:parked.path).isEmpty
    else { throw ReadIssue("新建失败有遗留暂存或改写原件") }
    print("PASS: new files refuse an existing leaf and clean stages without changing original bytes")
    print("PASS: held directory descriptor remains original; same-path replacement detected")
}

func testConcurrentFolderWrites() throws {
    let fm=FileManager.default
    let root=FolderArchive.canonical(fm.temporaryDirectory).appendingPathComponent(UUID().uuidString,isDirectory:true)
    let inbox=root.appendingPathComponent("实验",isDirectory:true)
    try fm.createDirectory(at:inbox,withIntermediateDirectories:true)
    defer {try? fm.removeItem(at:root)}
    let target=try FolderWriteTarget(inbox,root:root)
    let sources=try (0..<8).map { n -> URL in
        let parent=root.appendingPathComponent("来源-\(n)",isDirectory:true)
        try fm.createDirectory(at:parent,withIntermediateDirectories:false)
        let file=parent.appendingPathComponent("数据.csv")
        try Data("data-\(n)\n".utf8).write(to:file)
        return file
    }
    final class Outcomes: @unchecked Sendable {
        let lock=NSLock()
        var errors=0, creates=0, duplicates=0
        func store(_ failures:Int, created:Bool, duplicate:Bool) {
            lock.lock();defer{lock.unlock()}
            errors+=failures
            if created {creates+=1}
            if duplicate {duplicates+=1}
        }
    }
    let outcomes=Outcomes()
    DispatchQueue.concurrentPerform(iterations:sources.count){ i in
        var created=false, duplicate=false
        do { _=try target.publishNewFile(Data("writer-\(i)".utf8),name:"单个新文件.txt"); created=true }
        catch {duplicate=error.localizedDescription.contains("未被覆盖")}
        let result=target.put([sources[i]])
        outcomes.store(result.failed.count,created:created,duplicate:duplicate)
    }
    let listed=try fm.contentsOfDirectory(at:inbox,includingPropertiesForKeys:[])
    let payloads=try listed.filter{$0.pathExtension=="csv"}.map{try String(contentsOf:$0,encoding:.utf8)}
    let output=try String(contentsOf:inbox.appendingPathComponent("单个新文件.txt"),encoding:.utf8)
    guard outcomes.errors==0, outcomes.creates==1, outcomes.duplicates==7, listed.count==9,
          Set(payloads)==Set((0..<8).map{"data-\($0)\n"}),
          (0..<8).contains(where:{output=="writer-\($0)"})
    else {throw ReadIssue("并行导入丢失数据、改写原件或遗留暂存文件")}
    print("PASS: eight racing imports keep every unique payload; one exclusive create wins without temp files")
}

func testFolderBrowseScope()throws {
    let fm=FileManager.default
    let root=fm.temporaryDirectory.appendingPathComponent(UUID().uuidString,isDirectory:true)
    defer{try? fm.removeItem(at:root)}
    let project=root.appendingPathComponent("WB",isDirectory:true)
    let child=project.appendingPathComponent("重复实验",isDirectory:true)
    let sibling=root.appendingPathComponent("WB-other",isDirectory:true)
    for folder in [project,child,sibling] {
        try fm.createDirectory(at:folder,withIntermediateDirectories:true)
        try Data("样本,值".utf8).write(to:folder.appendingPathComponent("同名.csv"))
    }
    try Data("说明".utf8).write(to:child.appendingPathComponent("说明.txt"))
    let snap=try FolderArchive.index(root)
    let current=FolderArchive.canonical(project)
    let nested=FolderArchive.canonical(child)
    let direct=snap.matchingSections(in:current,descendants:false,query:"",kind:nil)
    try requireDelimited(direct.map{$0.0}==[current] && direct[0].1.count==1,"Only current folder should be shown")
    let tree=snap.matchingSections(in:current,descendants:true,query:" 同名 ",kind:"数据表")
    try requireDelimited(tree.map{$0.0}==[current,nested] && tree.allSatisfy{$0.1.count==1},"Path-prefix sibling or wrong kind leaked into scoped results")
    var searched=snap.matchingSections(in:current,descendants:true,query:"重复实验",kind:nil)
    try requireDelimited(searched.map{$0.0}==[nested] && searched[0].1.count==2,"Folder path should remain searchable within the chosen scope")
    searched=snap.matchingSections(in:current,descendants:false,query:"重复实验",kind:nil)
    try requireDelimited(searched.isEmpty,"Searching should not override current-folder-only mode")
    print("PASS scoped browsing separates same-name files in the current experiment from descendants and sibling prefixes")
}

func testFolderAncestors()throws {
    let fm=FileManager.default
    let temp=fm.temporaryDirectory.appendingPathComponent(UUID().uuidString,isDirectory:true)
    defer{try? fm.removeItem(at:temp)}
    let root=temp.appendingPathComponent("档案",isDirectory:true)
    let parent=root.appendingPathComponent("WFS1",isDirectory:true)
    let child=parent.appendingPathComponent("实验 甲",isDirectory:true)
    let adjacent=temp.appendingPathComponent("档案-其它/实验 甲",isDirectory:true)
    try fm.createDirectory(at:child,withIntermediateDirectories:true)
    try fm.createDirectory(at:adjacent,withIntermediateDirectories:true)
    let snapshot=try FolderArchive.index(root)
    let project=FolderArchive.canonical(parent)
    let experiment=FolderArchive.canonical(child)
    try requireDelimited(snapshot.ancestors(of:experiment)==[project,snapshot.tree.url],"Ancestor jump should list nearest parent then root")
    try requireDelimited(snapshot.ancestors(of:snapshot.tree.url).isEmpty,"Do not offer navigation above the archive root")
    try requireDelimited(snapshot.ancestors(of:adjacent).isEmpty &&
                         snapshot.ancestors(of:experiment.appendingPathComponent("不存在",isDirectory:true)).isEmpty,
                         "Do not offer ancestors for an adjacent or unindexed route")
    print("PASS parent navigation includes indexed current path only and never escapes the archive root")
}

func testVisibleFileSelection()throws {
    let fm=FileManager.default
    let root=fm.temporaryDirectory.appendingPathComponent(UUID().uuidString,isDirectory:true)
    let child=root.appendingPathComponent("实验甲",isDirectory:true)
    defer{try? fm.removeItem(at:root)}
    try fm.createDirectory(at:child,withIntermediateDirectories:true)
    let document=child.appendingPathComponent("结果.csv")
    try Data("样本,值".utf8).write(to:document)
    let snap=try FolderArchive.index(root)
    let selected=FolderArchive.canonical(document)
    let current=snap.tree.url
    func visible(_ scope:Bool, _ query:String, _ kind:String?) -> Entry? {
        snap.visibleEntry(selected,in:current,descendants:scope,query:query,kind:kind)
    }
    try requireDelimited(visible(true,"结果","数据表")?.url==selected,"Visible result should keep selection and original folder")
    try requireDelimited(visible(false,"结果",nil)==nil && visible(true,"其它",nil)==nil && visible(true,"","图片")==nil,
                         "An off-list file must not provide an active preview or implicit save destination")
    try fm.removeItem(at:document)
    let refreshed=try FolderArchive.index(root)
    try requireDelimited(refreshed.visibleEntry(selected,in:current,descendants:true,query:"",kind:nil)==nil,
                         "A removed source should not survive a fresh index as an active selection")
    try requireDelimited(visible(true,"甲 CSV","数据表")?.url==selected && visible(true,"甲 不存在",nil)==nil &&
        snap.matchingSections(in:current,descendants:true,query:"甲 CSV",kind:"数据表").flatMap{$0.1}.map{$0.url}==[selected],
        "Token search should agree with save scope")
    print("PASS multiword case-insensitive name/path terms agree with eligible selection")
    print("PASS off-list selection cannot target a hidden experiment through scope, type, query, or index refresh")
}

func testOriginalSavePrivateStaging()throws {
    let fm=FileManager.default
    let root=fm.temporaryDirectory.appendingPathComponent(UUID().uuidString,isDirectory:true)
    defer{try? fm.removeItem(at:root)}
    let experiment=root.appendingPathComponent("实验甲",isDirectory:true)
    let moved=root.appendingPathComponent("已移走的原实验",isDirectory:true)
    try fm.createDirectory(at:experiment,withIntermediateDirectories:true)
    let source=experiment.appendingPathComponent("结果.csv")
    let old=Data("样本,值\nA,12\n".utf8), replacement=Data("样本,值\nB,95\n".utf8)
    try old.write(to:source)
    let stamp=try EditAuxSourceStamp(source)
    var stageURL:URL?
    do {
        _=try ArchiveOriginalSave.run(source:source,root:root,expected:stamp){candidate in
            stageURL=candidate
            try fm.moveItem(at:experiment,to:moved)
            try fm.createDirectory(at:experiment,withIntermediateDirectories:true)
            try replacement.write(to:source)
            try Data("样本,值\nA,20\n".utf8).write(to:candidate,options:.withoutOverwriting)
        }
        throw ReadIssue("Original save unexpectedly succeeded across a location change")
    } catch let issue as ReadIssue {
        guard issue.message.contains("未覆盖") else {throw issue}
    }
    guard let stageURL,
          !FolderArchive.inside(stageURL,root),
          !fm.fileExists(atPath:stageURL.deletingLastPathComponent().path),
          try Data(contentsOf:source)==replacement,
          try Data(contentsOf:moved.appendingPathComponent(source.lastPathComponent))==old,
          try fm.contentsOfDirectory(atPath:experiment.path)==[source.lastPathComponent],
          try fm.contentsOfDirectory(atPath:moved.path)==[source.lastPathComponent] else{
        throw ReadIssue("Saving into a renamed experiment changed original/replacement bytes or leaked a stage")
    }
    print("PASS inline/original editing verifies a private candidate without touching either experiment after an external move")
}

func testNativeRejectsInvalidMainPart()throws {
    let fm=FileManager.default
    let root=fm.temporaryDirectory.appendingPathComponent(UUID().uuidString,isDirectory:true)
    defer{try? fm.removeItem(at:root)}
    let folder=root.appendingPathComponent("档案",isDirectory:true)
    try fm.createDirectory(at:folder,withIntermediateDirectories:true)
    let drafts=root.appendingPathComponent("草稿",isDirectory:true)
    let resources=Bundle.main.resourceURL
    for (kind,ext,part,body) in [
        (ArchiveNewType.word,"docx","word/document.xml","<not-document/>"),
        (.excel,"xlsx","xl/workbook.xml","<workbook xmlns=\"urn:wrong\"/>"),
        (.powerPoint,"pptx","ppt/presentation.xml","<p:presentation xmlns:p=\"http://schemas.openxmlformats.org/presentationml/2006/main\">")
    ] {
        let original=try FolderArchive.create(kind,name:"原件",at:folder,root:folder,resources:resources)
        let bytes=try Data(contentsOf:original)
        let session=try NativeRoundTrip.begin(original,root:folder,in:drafts)
        let content=root.appendingPathComponent(part)
        try fm.createDirectory(at:content.deletingLastPathComponent(),withIntermediateDirectories:true)
        try Data(body.utf8).write(to:content)
        let zip=Process()
        zip.executableURL=URL(fileURLWithPath:"/usr/bin/zip")
        zip.currentDirectoryURL=root
        zip.arguments=["-q",session.draft.path,part]
        try zip.run();zip.waitUntilExit()
        guard zip.terminationStatus==0 else{throw ReadIssue("Fixture ZIP write failed")}
        let exported=folder.appendingPathComponent("不能出现."+ext)
        do {try session.export(exported);throw ReadIssue("Invalid ZIP unexpectedly exported")}
        catch let e as ReadIssue {try requireDelimited(e.message.hasPrefix("工作副本的主文档无效"),e.message)}
        do {_=try session.saveOriginal();throw ReadIssue("Invalid ZIP unexpectedly replaced source")}
        catch let e as ReadIssue {try requireDelimited(e.message.hasPrefix("工作副本的主文档无效"),e.message)}
        let after=try Data(contentsOf:original)
        try requireDelimited(!fm.fileExists(atPath:exported.path) && after==bytes,"Corrupted Office file must not be exported or written over an original")
    }
    print("PASS DOCX/XLSX/PPTX with valid ZIP but wrong, wrong-namespace or malformed principal documents cannot be published")
}

func testDiscoverOriginalBackups()throws {
    let fm=FileManager.default
    let temp=fm.temporaryDirectory.appendingPathComponent(UUID().uuidString,isDirectory:true)
    defer{try? fm.removeItem(at:temp)}
    let root=temp.appendingPathComponent("档案",isDirectory:true)
    let experiment=root.appendingPathComponent("实验",isDirectory:true)
    let sibling=root.appendingPathComponent("另一实验",isDirectory:true)
    for path in [experiment,sibling] {try fm.createDirectory(at:path,withIntermediateDirectories:true)}
    func found(_ dir:URL)->URL? {ArchiveOriginalSave.availableBackupDirectory(experiment:dir,root:root)}
    try requireDelimited(found(experiment)==nil,"No backup folder should be created while browsing")
    let source=experiment.appendingPathComponent("原件.csv")
    try Data("x,1\n".utf8).write(to:source)
    let stamp=try EditAuxSourceStamp(source)
    let saved=try ArchiveOriginalSave.run(source:source,root:root,expected:stamp){try Data("x,2\n".utf8).write(to:$0)}
    let privateDir=saved.backup.deletingLastPathComponent()
    try requireDelimited(found(experiment)==privateDir && found(sibling)==nil,"Only the saved experiment should reveal its backup")
    let alias=sibling.appendingPathComponent(ArchiveOriginalSave.backupFolder)
    try fm.createSymbolicLink(at:alias,withDestinationURL:privateDir)
    try requireDelimited(found(sibling)==nil,"A link to another experiment's backups is not a backup directory")
    try fm.setAttributes([.posixPermissions:0o755],ofItemAtPath:privateDir.path)
    try requireDelimited(found(experiment)==nil,"Do not open backup folders with public permissions")
    print("PASS experiment backup discovery exposes only a private real backup directory without creating missing folders")
}

func testPublishEditedCopy()throws {
    let fm=FileManager.default
    let root=fm.temporaryDirectory.appendingPathComponent(UUID().uuidString,isDirectory:true)
    let original=root.appendingPathComponent("实验",isDirectory:true)
    let moved=root.appendingPathComponent("原实验已挪动",isDirectory:true)
    defer{try? fm.removeItem(at:root)}
    try fm.createDirectory(at:original,withIntermediateDirectories:true)
    let held=try FolderWriteTarget(original,root:root)
    let data=Data("标识,值\n0007,11\n".utf8)
    let created=try ArchiveOriginalSave.publishEditedCopy(named:" 编辑结果.csv ",ext:"csv",to:held){try data.write(to:$0)}
    try requireDelimited(created.lastPathComponent=="编辑结果.csv","Copy name should not duplicate the extension")
    let initial=try Data(contentsOf:created)
    try requireDelimited(initial==data,"Edited copy should preserve exact candidate bytes")
    let collision=try? ArchiveOriginalSave.publishEditedCopy(named:"编辑结果",ext:"csv",to:held){try Data("other".utf8).write(to:$0)}
    try requireDelimited(collision==nil,"Save copy must not overwrite an existing file")
    let malformed=try? ArchiveOriginalSave.publishEditedCopy(named:"损坏",ext:"csv",to:held){try Data("\"unclosed".utf8).write(to:$0)}
    try requireDelimited(malformed==nil && !fm.fileExists(atPath:original.appendingPathComponent("损坏.csv").path),"Do not publish an invalid edited copy")
    let failure=try? ArchiveOriginalSave.publishEditedCopy(named:"移动后",ext:"csv",to:held){candidate in
        try fm.moveItem(at:original,to:moved)
        try fm.createDirectory(at:original,withIntermediateDirectories:true)
        try data.write(to:candidate)
    }
    let movedBytes=try Data(contentsOf:moved.appendingPathComponent("编辑结果.csv"))
    try requireDelimited(failure==nil && movedBytes==data,"Copy must be rejected after destination move")
    let files=try fm.contentsOfDirectory(atPath:original.path)
    try requireDelimited(files.isEmpty,"Replacement experiment must remain empty without work files or edited copy")
    print("PASS edited copies are verified, preserve exact bytes, refuse collisions, and cannot drift into a changed experiment")
}

func testNativeExportTarget()throws {
    let fm=FileManager.default
    let root=fm.temporaryDirectory.appendingPathComponent(UUID().uuidString,isDirectory:true)
    defer{try? fm.removeItem(at:root)}
    let exports=root.appendingPathComponent("导出",isDirectory:true)
    let moved=root.appendingPathComponent("挪走的导出路径",isDirectory:true)
    try fm.createDirectory(at:exports,withIntermediateDirectories:true)
    let drafts=root.appendingPathComponent("草稿",isDirectory:true)
    let source=try FolderArchive.create(.word,name:"原件",at:root,root:root)
    let original=try Data(contentsOf:source)
    let session=try NativeRoundTrip.begin(source,root:root,in:drafts)
    var edited=original
    try requireDelimited(edited.suffix(2)==Data([0,0]),"Template expected zero ZIP comment")
    edited.replaceSubrange((edited.count-2)..<edited.count,with:[1,0])
    edited.append(65)
    try edited.write(to:session.draft,options:.atomic)
    let pinned=try FolderWriteTarget(exports,root:root)
    try session.export(named:"编辑副本.docx",to:pinned)
    let saved=exports.appendingPathComponent("编辑副本.docx")
    let untouched=try Data(contentsOf:source)
    let published=try Data(contentsOf:saved)
    try requireDelimited(published==edited && untouched==original,"Native export should keep exact bytes and never write the source")
    let duplicate:Void?=try? session.export(named:"编辑副本.docx",to:pinned)
    try requireDelimited(duplicate==nil,"Native export must refuse a same-name destination")
    try fm.moveItem(at:exports,to:moved)
    try fm.createDirectory(at:exports,withIntermediateDirectories:true)
    let refused:Void?=try? session.export(named:"另一份.docx",to:pinned)
    let listing=try fm.contentsOfDirectory(atPath:exports.path)
    try requireDelimited(refused==nil && listing.isEmpty,"Native export must not use substitute folder")
    print("PASS native Office export retains verified bytes and atomically refuses duplicate and moved destinations")
}

func testCooperativeArchiveRescan()throws {
    let fm=FileManager.default
    let base=fm.temporaryDirectory.appendingPathComponent(UUID().uuidString,isDirectory:true)
    defer{try? fm.removeItem(at:base)}
    let root=base.appendingPathComponent("初始目录",isDirectory:true)
    let latest=base.appendingPathComponent("新目录",isDirectory:true)
    for folder in [root,latest]{try fm.createDirectory(at:folder,withIntermediateDirectories:true)}
    for n in 1...30 {try Data([1]).write(to:root.appendingPathComponent("结果-\(n).txt"))}
    try Data([2]).write(to:latest.appendingPathComponent("最后选择.txt"))
    var visits=0
    do {
        _=try FolderArchive.index(root,cancelled:{visits+=1;return visits>=5})
        throw ReadIssue("A cancelled scan returned an incomplete result")
    }catch is CancellationError{}
    let newSnapshot=try FolderArchive.index(latest)
    try requireDelimited(visits==5 && newSnapshot.sections.values.flatMap{$0}.map{$0.title}==["最后选择.txt"],
                         "Cancelled root scan should stop and not affect the independently selected folder")
    let retry=try FolderArchive.index(root)
    try requireDelimited(retry.sections.values.flatMap{$0}.count==30,"Cancellation should not affect a new full scan")
    print("PASS switching archive root stops obsolete scanning without returning partial state or affecting a later scan")
}

func testBoundedArchiveBytes()throws {
    let fm=FileManager.default
    let folder=fm.temporaryDirectory.appendingPathComponent(UUID().uuidString,isDirectory:true)
    defer{try? fm.removeItem(at:folder)}
    try fm.createDirectory(at:folder,withIntermediateDirectories:false)
    let real=folder.appendingPathComponent("原文件")
    let alias=folder.appendingPathComponent("指向原件")
    let empty=folder.appendingPathComponent("空文件")
    try Data().write(to:empty)
    let payload=Data((0...180_000).map{UInt8(truncatingIfNeeded:$0)})
    try payload.write(to:real)
    try fm.createSymbolicLink(at:alias,withDestinationURL:real)
    let exact=try boundedBytes(real,max:payload.count)
    let zero=try boundedBytes(empty,max:0)
    try requireDelimited(exact==payload && zero.isEmpty,"Expected complete byte-for-byte multi-block and empty file reads")
    try requireDelimited((try? boundedBytes(real,max:payload.count-1))==nil &&
        (try? boundedBytes(alias,max:payload.count))==nil &&
        (try? boundedBytes(folder,max:payload.count))==nil,
        "Bounded reads must refuse a limit overrun, symbolic link, or directory")
    print("PASS bounded archive reader returns all 180001 input bytes, accepts empty, refuses over-cap/links/directories")
}

func testNight59()throws {
    let d=FolderArchive.canonical(FileManager.default.temporaryDirectory).appendingPathComponent(UUID().uuidString,isDirectory:true)
    try FileManager.default.createDirectory(at:d,withIntermediateDirectories:false)
    defer{try? FileManager.default.removeItem(at:d)}
    let q=d.appendingPathComponent("结果.csv")
    try Data([1]).write(to:q)
    let r=try ArchiveRevealReceipt(q)
    try requireDelimited(r.current(in:d)==q,"published measurement is visible")
    try Data([2]).write(to:q,options:.atomic)
    try requireDelimited(r.current(in:d)==nil,"do not reveal replacements")
    print("PASS recent output reveal refuses a same-name replacement")
}

func testNight60()throws {
    try requireDelimited(ImageJExitNotice.message(status:0,signal:false)==nil &&
        ImageJExitNotice.message(status:7,signal:false)?.contains("退出码 7")==true &&
        ImageJExitNotice.message(status:9,signal:true)?.contains("信号 9")==true,"exit state not classified")
    print("PASS normal exit is quiet; exit code and signal are distinguished")
}

func testNight61()throws {
    let fm=FileManager.default
    let d=FolderArchive.canonical(fm.temporaryDirectory).appendingPathComponent(UUID().uuidString,isDirectory:true)
    try fm.createDirectory(at:d,withIntermediateDirectories:false)
    defer{try? fm.removeItem(at:d)}
    let orig=try FolderArchive.create(.word,name:"原件",at:d,root:d)
    let session=try NativeRoundTrip.begin(orig,root:d,in:d.appendingPathComponent("草稿"))
    try requireDelimited(session.sourceIsCurrent,"new draft should match original")
    var copy=try Data(contentsOf:session.draft)
    copy.replaceSubrange((copy.count-2)..<copy.count,with:[1,0]);copy.append(65)
    try copy.write(to:session.draft,options:.atomic)
    let changed=Data("new original".utf8)
    try changed.write(to:orig,options:.atomic)
    try requireDelimited(!session.sourceIsCurrent && (try? session.saveOriginal())==nil,"stale original should not be writable")
    let output=d.appendingPathComponent("另存.docx")
    try session.export(output)
    let left=try Data(contentsOf:orig), written=try Data(contentsOf:output)
    try requireDelimited(left==changed && written==copy,"stale drafts should still export")
    print("PASS native draft cannot overwrite a replacement, and export preserves all draft bytes")
}

func testNight62()throws {
    let fm=FileManager.default
    let d=FolderArchive.canonical(fm.temporaryDirectory).appendingPathComponent(UUID().uuidString,isDirectory:true)
    let child=d.appendingPathComponent("实验甲",isDirectory:true)
    try fm.createDirectory(at:child,withIntermediateDirectories:true)
    defer{try? fm.removeItem(at:d)}
    var snapshot=try FolderArchive.index(d)
    try requireDelimited(snapshot.restoredFolder(root:d.path,folder:child.path)==child &&
        snapshot.restoredFolder(root:"/other",folder:child.path)==d,"wrong restoration")
    try fm.removeItem(at:child)
    snapshot=try FolderArchive.index(d)
    try requireDelimited(snapshot.restoredFolder(root:d.path,folder:child.path)==d,"missing folder should return root")
    print("PASS reopen is confined to the same indexed archive and falls back if a folder disappears")
}

func testNight63()throws {
    func file(_ title:String,_ time:Double?) -> Entry{
        Entry(url:URL(fileURLWithPath:"/synthetic/"+title),detail:"",size:0,date:time.map(Date.init(timeIntervalSince1970:)))
    }
    let files=[file("1.csv",nil),file("2.csv",3),file("10.csv",3),file("20.csv",4)]
    try requireDelimited(ArchiveFileOrder.name.sort(files)==files &&
        ArchiveFileOrder.newest.sort(files).map{$0.title}==["20.csv","2.csv","10.csv","1.csv"],"sort order")
    print("PASS newest-first uses natural name ties and unknown dates last")
}

func testNight74()throws {
    let fm=FileManager.default
    let base=FolderArchive.canonical(fm.temporaryDirectory).appendingPathComponent(UUID().uuidString,isDirectory:true)
    let root=base.appendingPathComponent("档案",isDirectory:true)
    try fm.createDirectory(at:root,withIntermediateDirectories:true)
    defer{try? fm.removeItem(at:base)}
    try Data([1]).write(to:root.appendingPathComponent("旧文件.csv"))
    var checks=0
    do {
        _=try FolderArchive.index(root,cancelled:{
            checks+=1
            if checks==2 {
                do {
                    try fm.moveItem(at:root,to:base.appendingPathComponent("移走"))
                    try fm.createDirectory(at:root,withIntermediateDirectories:false)
                    try Data([2]).write(to:root.appendingPathComponent("替代文件.csv"))
                } catch {preconditionFailure(error.localizedDescription)}
            }
            return false
        })
        throw ReadIssue("replaced scan improperly published")
    } catch let e as ReadIssue where e.message.contains("根目录被移动或替换") {}
    try requireDelimited(fm.fileExists(atPath:root.appendingPathComponent("替代文件.csv").path),"fixture swap did not run")
    print("PASS scan rejects a same-path root replacement even when its listing is readable")
}

func testNight75()throws {
    let fm=FileManager.default
    let base=FolderArchive.canonical(fm.temporaryDirectory).appendingPathComponent(UUID().uuidString,isDirectory:true)
    let root=base.appendingPathComponent("档案",isDirectory:true)
    let child=root.appendingPathComponent("实验",isDirectory:true)
    let nested=child.appendingPathComponent("嵌套",isDirectory:true)
    try fm.createDirectory(at:nested,withIntermediateDirectories:true)
    defer{try? fm.removeItem(at:base)}
    try Data([8]).write(to:nested.appendingPathComponent("旧观察.csv"))
    var calls=0
    let snapshot=try FolderArchive.index(root,cancelled:{
        calls+=1
        // Index root, experiment, then nested result. Replace the experiment while
        // the child's already listed paths still look like valid entries.
        if calls==7 {
            do {
                try fm.moveItem(at:child,to:base.appendingPathComponent("移走"))
                try fm.createDirectory(at:nested,withIntermediateDirectories:true)
                try Data([42]).write(to:nested.appendingPathComponent("替代观察.csv"))
            }catch{preconditionFailure(error.localizedDescription)}
        }
        return false
    })
    try requireDelimited(snapshot.sections.keys.allSatisfy{$0==root} &&
        snapshot.tree.children==nil && snapshot.blocked>0,"partly scanned replaced subtree was shown")
    print("PASS removed experiment and nested indexes are discarded together")
}

func testNight76()throws {
    let fm=FileManager.default
    let root=FolderArchive.canonical(fm.temporaryDirectory).appendingPathComponent(UUID().uuidString,isDirectory:true)
    let a=root.appendingPathComponent("A",isDirectory:true)
    let b=root.appendingPathComponent("B",isDirectory:true)
    for dir in [a,b]{try fm.createDirectory(at:dir,withIntermediateDirectories:true)}
    defer{try? fm.removeItem(at:root)}
    for file in [root.appendingPathComponent("Z.csv"),a.appendingPathComponent("X.csv")] {try Data([1]).write(to:file)}
    let folderBound=try FolderArchive.index(root,fileBudget:2,folderBudget:2)
    try requireDelimited(folderBound.capped && folderBound.sections.count==2 &&
        folderBound.sections.values.flatMap{$0}.count==2,"last allowed folder dropped its files")
    let fileBound=try FolderArchive.index(root,fileBudget:1,folderBudget:3)
    try requireDelimited(fileBound.capped && fileBound.sections.count==3 &&
        fileBound.sections.values.flatMap{$0}.count==1,"file cap hid unrelated directory structure")
    let exact=try FolderArchive.index(root,fileBudget:2,folderBudget:3)
    try requireDelimited(!exact.capped && exact.sections.values.flatMap{$0}.count==2,"exact limit should not falsely say data was omitted")
    print("PASS independent file/folder limits retain last allowed files and directory structure")
}

func testNight77()throws {
    let fm=FileManager.default
    let root=FolderArchive.canonical(fm.temporaryDirectory).appendingPathComponent(UUID().uuidString,isDirectory:true)
    let child=root.appendingPathComponent("实验",isDirectory:true)
    try fm.createDirectory(at:child,withIntermediateDirectories:true)
    defer{try? fm.removeItem(at:root)}
    let selection=child.appendingPathComponent("结果.csv")
    try Data([1]).write(to:selection)
    let fresh=try FolderArchive.index(root)
    try requireDelimited(fresh.selectionAfterReload(selection,in:root,descendants:true,query:"结果",kind:"数据表")==selection &&
        fresh.selectionAfterReload(selection,in:root,descendants:false,query:"结果",kind:"数据表")==nil &&
        fresh.selectionAfterReload(selection,in:child,descendants:true,query:"图",kind:nil)==nil,
        "reload should not preserve filtered selections that can reappear later")
    print("PASS a refresh restores selection only under the current visible scope and filters")
}

func testNight79()throws {
    let fm=FileManager.default
    let root=FolderArchive.canonical(fm.temporaryDirectory).appendingPathComponent(UUID().uuidString,isDirectory:true)
    let folder=root.appendingPathComponent("实验",isDirectory:true)
    try fm.createDirectory(at:folder,withIntermediateDirectories:true)
    defer{try? fm.removeItem(at:root)}
    let captured=try FolderArchive.index(root)
    try fm.moveItem(at:folder,to:root.appendingPathComponent("已移动"))
    try fm.createDirectory(at:folder,withIntermediateDirectories:false)
    do{_=try captured.writeTarget(folder);throw ReadIssue("stale row accepted")}
    catch let issue as ReadIssue where issue.message.contains("被替换"){}
    let fresh=try FolderArchive.index(root)
    let target=try fresh.writeTarget(folder)
    let created=try ArchiveCreation(target:target,type:.folder).create(.folder,name:"已确认")
    try requireDelimited(created.deletingLastPathComponent().path==folder.path,"freshly selected folder cannot be used")
    print("PASS archive snapshot cannot authorize writes into a same-path experiment replacement; a fresh scan can")
}

func testNight80()throws {
    let fm=FileManager.default
    let d=FolderArchive.canonical(fm.temporaryDirectory).appendingPathComponent(UUID().uuidString,isDirectory:true)
    let target=d.appendingPathComponent("归档",isDirectory:true)
    try fm.createDirectory(at:target,withIntermediateDirectories:true)
    defer{try? fm.removeItem(at:d)}
    let src=d.appendingPathComponent("源.txt")
    try Data([12]).write(to:src)
    let handle=try FolderWriteTarget(target,root:d)
    let result=handle.put([src],prepare:{_ in try Data([95]).write(to:src,options:.atomic)})
    let left=try Data(contentsOf:src), staged=try fm.contentsOfDirectory(atPath:target.path)
    try requireDelimited(result.files.isEmpty && result.failed.count==1 && staged.isEmpty && left==Data([95]),
        "import silently published stale data or changed the new source")
    print("PASS result publication rechecks source identity after copying and leaves replacements untouched")
}

func testNight81()throws {
    let fm=FileManager.default
    let d=FolderArchive.canonical(fm.temporaryDirectory).appendingPathComponent(UUID().uuidString,isDirectory:true)
    let target=d.appendingPathComponent("归档",isDirectory:true)
    try fm.createDirectory(at:target,withIntermediateDirectories:true)
    defer{try? fm.removeItem(at:d)}
    let src=d.appendingPathComponent("源.txt")
    try Data([12]).write(to:src)
    let handle=try FolderWriteTarget(target,root:d)
    var replacement:URL?
    let result=handle.put([src],prepare:{_ in
        let paths=try fm.contentsOfDirectory(at:target,includingPropertiesForKeys:nil)
        guard let path=paths.first else{throw ReadIssue("test needs staging path")}
        try Data([95]).write(to:path,options:.atomic)
        replacement=path
    })
    let written=try replacement.map{try Data(contentsOf:$0)}
    try requireDelimited(result.files.isEmpty && result.failed.first?.contains("暂存已被替换")==true &&
        written==Data([95]),"a substituted stage was published or removed")
    print("PASS replaced stage is neither published as the result nor deleted by cleanup")
}

func testNight82()throws {
    let fm=FileManager.default
    let d=FolderArchive.canonical(fm.temporaryDirectory).appendingPathComponent(UUID().uuidString,isDirectory:true)
    let target=d.appendingPathComponent("归档",isDirectory:true)
    try fm.createDirectory(at:target,withIntermediateDirectories:true)
    defer{try? fm.removeItem(at:d)}
    let name="x."+String(repeating:"u",count:253)
    let src=d.appendingPathComponent(name)
    try Data([12]).write(to:src)
    try Data([95]).write(to:target.appendingPathComponent(name))
    let result=try FolderWriteTarget(target,root:d).put([src])
    try requireDelimited(result.failed.isEmpty && result.files.count==1,"long-extension duplicate should not overflow")
    let copied=try Data(contentsOf:result.files[0]), original=try Data(contentsOf:target.appendingPathComponent(name))
    try requireDelimited(result.files[0].lastPathComponent.utf8.count<=255 && copied==Data([12]) && original==Data([95]),
        "duplicate import lost the original or damaged bytes")
    print("PASS duplicate name at the 255-byte limit keeps originals and installs separately with a safe suffix")
}

func testNight83()throws {
    let a=URL(fileURLWithPath:"/synthetic/archive",isDirectory:true)
    let b=a.appendingPathComponent("原实验",isDirectory:true), c=a.appendingPathComponent("新实验",isDirectory:true)
    let file=b.appendingPathComponent("结果.xlsx"), another=b.appendingPathComponent("备注.xlsx")
    let scope=ArchiveViewScope(root:a,folder:b,file:file)
    try requireDelimited(scope.admits(root:a,folder:b,file:file,loading:false) &&
        !scope.admits(root:a,folder:c,file:file,loading:false) &&
        !scope.admits(root:a,folder:b,file:another,loading:false) &&
        !scope.admits(root:a,folder:b,file:file,loading:true) &&
        !scope.admits(root:c,folder:b,file:file,loading:false),"obsolete async callback was admitted")
    print("PASS delayed Office draft is retained without opening over a switched archive, folder, or file")
}

func testNight85()throws {
    let fm=FileManager.default
    let d=FolderArchive.canonical(fm.temporaryDirectory).appendingPathComponent(UUID().uuidString,isDirectory:true)
    let root=d.appendingPathComponent("实验",isDirectory:true),drafts=d.appendingPathComponent("副本",isDirectory:true)
    try fm.createDirectory(at:root,withIntermediateDirectories:true)
    defer{try? fm.removeItem(at:d)}
    let src=try FolderArchive.create(.word,name:"无效主结构",at:root,root:root)
    let temp=d.appendingPathComponent("word/document.xml")
    try fm.createDirectory(at:temp.deletingLastPathComponent(),withIntermediateDirectories:true)
    try Data("<notWord/>".utf8).write(to:temp)
    let p=Process();p.executableURL=URL(fileURLWithPath:"/usr/bin/zip");p.currentDirectoryURL=d
    p.arguments=["-q",src.path,"word/document.xml"];try p.run();p.waitUntilExit()
    try requireDelimited(p.terminationStatus==0,"fixture was not rewritten")
    let original=try Data(contentsOf:src)
    let draft=try? NativeRoundTrip.begin(src,root:root,in:drafts)
    let remaining=try fm.contentsOfDirectory(atPath:drafts.path), intact=try Data(contentsOf:src)
    try requireDelimited(draft==nil && remaining.isEmpty && original==intact,"invalid original opened or left a staged draft")
    print("PASS invalid Office main XML never produces a working copy and original bytes remain intact")
}

func testNight86()throws {
    let fm=FileManager.default
    let d=FolderArchive.canonical(fm.temporaryDirectory).appendingPathComponent(UUID().uuidString,isDirectory:true)
    let root=d.appendingPathComponent("实验",isDirectory:true),base=d.appendingPathComponent("工作副本",isDirectory:true)
    try fm.createDirectory(at:root,withIntermediateDirectories:true)
    defer{try? fm.removeItem(at:d)}
    let original=try FolderArchive.create(.word,name:"原件",at:root,root:root)
    let originalBytes=try Data(contentsOf:original)
    let s=try NativeRoundTrip.begin(original,root:root,in:base)
    let folder=s.draft.deletingLastPathComponent()
    try fm.moveItem(at:folder,to:base.appendingPathComponent("被移动副本"))
    try fm.createDirectory(at:folder,withIntermediateDirectories:false,attributes:[.posixPermissions:0o700])
    var edited=originalBytes
    edited.replaceSubrange((edited.count-2)..<edited.count,with:[1,0]);edited.append(65)
    try edited.write(to:s.draft)
    let out=root.appendingPathComponent("不应生成.docx")
    try requireDelimited((try? s.saveOriginal())==nil && (try? s.export(out))==nil && !fm.fileExists(atPath:out.path),
        "another private directory was mistaken for the draft")
    let intact=try Data(contentsOf:original)
    try requireDelimited(intact==originalBytes,"original modified from a replaced draft directory")
    print("PASS Office save and export refuse substituted draft directory; file-level atomic Save remains supported")
}

func testNight87()throws {
    let fm=FileManager.default
    let d=FolderArchive.canonical(fm.temporaryDirectory).appendingPathComponent(UUID().uuidString,isDirectory:true)
    try fm.createDirectory(at:d,withIntermediateDirectories:false)
    defer{try? fm.removeItem(at:d)}
    let original=try FolderArchive.create(.excel,name:"实际工作簿",at:d,root:d)
    let link=d.appendingPathComponent("别名.xlsx")
    try fm.createSymbolicLink(at:link,withDestinationURL:original)
    let exact=try WorkbookEditBook.load(original)
    try requireDelimited(!exact.sheets.isEmpty && (try? WorkbookEditBook.load(link))==nil,"workbook path type was not enforced")
    print("PASS actual template workbook opens as a regular file; symlink is not loaded for internal editing")
}

func replaceNightOfficeMember(_ source:URL,_ part:String,text:String,base:URL)throws {
    let file=base.appendingPathComponent(part)
    try FileManager.default.createDirectory(at:file.deletingLastPathComponent(),withIntermediateDirectories:true)
    try Data(text.utf8).write(to:file)
    let p=Process();p.executableURL=URL(fileURLWithPath:"/usr/bin/zip");p.currentDirectoryURL=base
    p.arguments=["-q",source.path,part];try p.run();p.waitUntilExit()
    guard p.terminationStatus==0 else{throw ReadIssue("could not prepare Office fixture")}
}

func testNight88()throws {
    let fm=FileManager.default
    let d=FolderArchive.canonical(fm.temporaryDirectory).appendingPathComponent(UUID().uuidString,isDirectory:true)
    try fm.createDirectory(at:d,withIntermediateDirectories:false)
    defer{try? fm.removeItem(at:d)}
    let original=try FolderArchive.create(.excel,name:"重复表名",at:d,root:d)
    let first=try WorkbookEditBook.load(original)
    guard let xml=zipPart(original,"xl/workbook.xml").map({String(decoding:$0,as:UTF8.self)}),
          let origName=first.sheets.first?.name,xml.contains("</sheets>") else{throw ReadIssue("missing workbook fixture")}
    let additional="<sheet name=\""+origName.lowercased()+"\" sheetId=\"9\" state=\"hidden\" r:id=\"rId9\"/>"
    try replaceNightOfficeMember(original,"xl/workbook.xml",text:xml.replacingOccurrences(of:"</sheets>",with:additional+"</sheets>"),base:d)
    do{_=try WorkbookEditBook.load(original);throw ReadIssue("duplicate visible/hidden sheet identity accepted")}
    catch where error.localizedDescription.contains("名称重复") {}
    print("PASS duplicate worksheet names, including hidden case-insensitive aliases, refuse ambiguous editing")
}

func testNight89()throws {
    let fm=FileManager.default
    let d=FolderArchive.canonical(fm.temporaryDirectory).appendingPathComponent(UUID().uuidString,isDirectory:true)
    try fm.createDirectory(at:d,withIntermediateDirectories:false)
    defer{try? fm.removeItem(at:d)}
    let original=try FolderArchive.create(.excel,name:"命名空间",at:d,root:d)
    let normal=try WorkbookEditBook.load(original)
    guard let sheet=normal.sheets.first,let data=zipPart(original,sheet.id) else{throw ReadIssue("fixture sheet missing")}
    let xml=String(decoding:data,as:UTF8.self).replacingOccurrences(of:"http://schemas.openxmlformats.org/spreadsheetml/2006/main",with:"urn:synthetic:not-spreadsheet")
    try replaceNightOfficeMember(original,sheet.id,text:xml,base:d)
    do{_=try WorkbookEditBook.load(original);throw ReadIssue("same-name elements from wrong namespace were accepted")}
    catch where error.localizedDescription.contains("工作表内容无效") {}
    print("PASS actual XLSX editor distinguishes SpreadsheetML from look-alike tags in another namespace")
}

func nightCells(_ values:[String:String])throws->String {
    let fm=FileManager.default
    let dir=FolderArchive.canonical(fm.temporaryDirectory).appendingPathComponent(UUID().uuidString,isDirectory:true)
    try fm.createDirectory(at:dir,withIntermediateDirectories:false)
    defer{try? fm.removeItem(at:dir)}
    let template=try FolderArchive.create(.excel,name:"模板",at:dir,root:dir)
    let book=try WorkbookEditBook.load(template)
    guard let sheet=book.sheets.first else{throw ReadIssue("missing fixture sheet")}
    let out=dir.appendingPathComponent("输出.xlsx")
    try book.saveCopy(to:out,changes:[sheet.id:values])
    guard let xml=zipPart(out,sheet.id).map({String(decoding:$0,as:UTF8.self)}),
          try WorkbookEditBook.load(out).sheets.count==1 else{throw ReadIssue("edited fixture cannot reopen")}
    return xml
}
func nightCellXML(_ xml:String,_ address:String)->String {
    let normalized=xml.replacingOccurrences(of:"\\s+(?=>)",with:"",options:.regularExpression)
    guard let range=normalized.range(of:"<c(?=[\\s>])[^>]*\\br=\""+address+"\"[^>]*>[\\s\\S]*?</c>",options:.regularExpression)
    else{return ""}
    return String(normalized[range])
}

func testNight90()throws {
    let xml=try nightCells(["A2":"0.123456789012345","A3":"1.23456789012345e5","A4":"0007","A5":"1234567890123456"])
    try requireDelimited(nightCellXML(xml,"A2").contains("<v>0.123456789012345</v>") &&
        nightCellXML(xml,"A3").contains("<v>1.23456789012345e5</v>") &&
        nightCellXML(xml,"A4").contains("inlineStr") && nightCellXML(xml,"A5").contains("inlineStr"),
        "numbers and numeric-looking identifiers were not distinguished: "+xml)
    print("PASS edited XLSX emits real numeric cells for 15-digit fractional/scientific values and retains padded/long identifiers as text")
}

func testNight91()throws {
    let xml=try nightCells(["A2":"1e-999","A3":"-1e-999","A4":"0e-300","A5":"1e-300"])
    try requireDelimited(nightCellXML(xml,"A2").contains("inlineStr") && nightCellXML(xml,"A2").contains("1e-999") &&
        nightCellXML(xml,"A3").contains("inlineStr") && nightCellXML(xml,"A3").contains("-1e-999") &&
        nightCellXML(xml,"A4").contains("<v>0e-300</v>") && nightCellXML(xml,"A5").contains("<v>1e-300</v>"),
        "nonzero input that underflows must not be stored as numeric zero")
    print("PASS extreme nonzero underflow is retained verbatim as text; real zero and representable small values remain numeric")
}

func testNight92()throws {
    let fm=FileManager.default
    let d=FolderArchive.canonical(fm.temporaryDirectory).appendingPathComponent(UUID().uuidString,isDirectory:true)
    let root=d.appendingPathComponent("实验",isDirectory:true), base=d.appendingPathComponent("副本",isDirectory:true)
    try fm.createDirectory(at:root,withIntermediateDirectories:true)
    defer{try? fm.removeItem(at:d)}
    let original=try FolderArchive.create(.word,name:"观察",at:root,root:root)
    let initial=try Data(contentsOf:original)
    let session=try NativeRoundTrip.begin(original,root:root,in:base)
    var edited=initial
    edited.replaceSubrange((edited.count-2)..<edited.count,with:[1,0]);edited.append(65)
    try edited.write(to:session.draft,options:.atomic)
    let dir=session.draft.deletingLastPathComponent()
    try fm.setAttributes([.posixPermissions:0o755],ofItemAtPath:dir.path)
    let target=root.appendingPathComponent("观察副本.docx")
    try requireDelimited((try? session.export(target))==nil && !fm.fileExists(atPath:target.path),"non-private draft exported")
    try fm.setAttributes([.posixPermissions:0o700],ofItemAtPath:dir.path)
    try session.export(target)
    let output=try Data(contentsOf:target)
    try requireDelimited(output==edited,"original private draft should remain exportable")
    print("PASS retained draft must still be private; revoking/reinstating permissions rejects and then permits correct export")
}

func testNight93()throws {
    let fm=FileManager.default
    let d=FolderArchive.canonical(fm.temporaryDirectory).appendingPathComponent(UUID().uuidString,isDirectory:true)
    let experiment=d.appendingPathComponent("实验",isDirectory:true), drafts=d.appendingPathComponent("草稿",isDirectory:true)
    try fm.createDirectory(at:experiment,withIntermediateDirectories:true)
    defer{try? fm.removeItem(at:d)}
    let file=try FolderArchive.create(.word,name:"原件",at:experiment,root:d)
    let origin=try FolderArchive.index(d).writeTarget(experiment)
    try fm.moveItem(at:experiment,to:d.appendingPathComponent("移走"))
    try fm.createDirectory(at:experiment,withIntermediateDirectories:false)
    _=try FolderArchive.create(.word,name:"原件",at:experiment,root:d)
    try requireDelimited((try? NativeRoundTrip.begin(file,origin:origin,in:drafts))==nil && !fm.fileExists(atPath:drafts.path),
        "delayed native open opened a valid but different experiment")
    let fresh=try FolderArchive.index(d).writeTarget(experiment)
    let session=try NativeRoundTrip.begin(file,origin:fresh,in:drafts)
    try requireDelimited(session.sourceDirectoryID==fresh.directoryIdentity && session.sourceIsCurrent,"new session not bound")
    print("PASS native drafting refuses stale directory before creating private drafts and opens after a fresh explicit scan")
}

func testNight94()throws {
    let fm=FileManager.default
    let root=FolderArchive.canonical(fm.temporaryDirectory).appendingPathComponent(UUID().uuidString,isDirectory:true)
    let experiment=root.appendingPathComponent("实验",isDirectory:true)
    try fm.createDirectory(at:experiment,withIntermediateDirectories:true)
    defer{try? fm.removeItem(at:root)}
    let original=experiment.appendingPathComponent("数据.csv")
    try Data("id,value\n0007,12\n".utf8).write(to:original)
    let pinned=try FolderArchive.index(root).writeTarget(experiment)
    try fm.moveItem(at:experiment,to:root.appendingPathComponent("移走"))
    try fm.createDirectory(at:experiment,withIntermediateDirectories:false)
    try Data("id,value\n0008,95\n".utf8).write(to:original)
    try requireDelimited((try? ArchiveOriginalSave.openSnapshot(original,within:pinned))==nil,"inline opened a substituted experiment")
    let fresh=try FolderArchive.index(root).writeTarget(experiment)
    _=try ArchiveOriginalSave.openSnapshot(original,within:fresh)
    print("PASS inline editor opening rejects an old index target; verified current directory remains editable")
}

func testNight95()throws {
    let fm=FileManager.default
    let root=FolderArchive.canonical(fm.temporaryDirectory).appendingPathComponent(UUID().uuidString,isDirectory:true)
    let dir=root.appendingPathComponent("实验",isDirectory:true)
    try fm.createDirectory(at:dir,withIntermediateDirectories:true)
    defer{try? fm.removeItem(at:root)}
    let image=dir.appendingPathComponent("同名.pgm")
    try Data("P2\n1 1\n255\n12\n".utf8).write(to:image)
    let pinned=try FolderArchive.index(root).writeTarget(dir)
    try fm.moveItem(at:dir,to:root.appendingPathComponent("移走"))
    try fm.createDirectory(at:dir,withIntermediateDirectories:false)
    try Data("P2\n1 1\n255\n95\n".utf8).write(to:image)
    try requireDelimited((try? ImageJReceipt(file:image,target:pinned))==nil,"pending ImageJ launch armed wrong image")
    let fresh=try FolderArchive.index(root).writeTarget(dir)
    let valid=try ImageJReceipt(file:image,target:fresh)
    try requireDelimited(valid.destination.url==fresh.url,"current image not armed")
    print("PASS ImageJ launch rejects an outdated archive target before starting the process")
}

func testNight96()throws {
    let fm=FileManager.default
    let root=FolderArchive.canonical(fm.temporaryDirectory).appendingPathComponent(UUID().uuidString,isDirectory:true)
    try fm.createDirectory(at:root,withIntermediateDirectories:true)
    defer{try? fm.removeItem(at:root)}
    let image=root.appendingPathComponent("图.pgm")
    try Data([1]).write(to:image)
    let q=try ImageJResultSpool(base:root,receipt:ImageJReceipt(file:image,root:root))
    let staged=q.folder.appendingPathComponent("measurement-1.csv")
    try Data([1]).write(to:staged);let old=try EditAuxSourceStamp(staged)
    try Data([2]).write(to:staged,options:.atomic)
    try requireDelimited((try? q.removePublishedResult(staged,expected:old))==nil,"cleaner accepted replacement")
    let retained=try Data(contentsOf:staged)
    try requireDelimited(retained==Data([2]),"replaced result lost")
    try q.removePublishedResult(staged,expected:EditAuxSourceStamp(staged))
    try requireDelimited(!fm.fileExists(atPath:staged.path),"exact processed copy not removable")
    print("PASS ImageJ spool cleanup removes only exact already-published result, not a same-path replacement")
}

func testNight97()throws {
    let fm=FileManager.default
    let root=FolderArchive.canonical(fm.temporaryDirectory).appendingPathComponent(UUID().uuidString,isDirectory:true)
    let dir=root.appendingPathComponent("实验",isDirectory:true)
    try fm.createDirectory(at:dir,withIntermediateDirectories:true)
    defer{try? fm.removeItem(at:root)}
    let existing=dir.appendingPathComponent("已在这里.csv"), valid=root.appendingPathComponent("外来.csv")
    try Data([1]).write(to:existing);try Data([2]).write(to:valid)
    let invalid=root.appendingPathComponent("不存在.csv")
    let target=try FolderWriteTarget(dir,root:root)
    let result=target.put([existing,valid,invalid])
    let mixed=ExperimentCopySummary(placed:result.files.count,skipped:result.skipped,failed:result.failed.count).text(destination:"实验")
    let none=ExperimentCopySummary(placed:0,skipped:0,failed:1).text(destination:"实验")
    try requireDelimited(mixed=="已归档 1 个到 实验；1 个已经在目标目录；1 个未完成" && !none.contains("已归档") && none=="1 个未完成",
        "copy receipt hid partial failure or overstated success")
    print("PASS actual mixed import reports written/already-present/failed separately; all-failed reports no success")
}
