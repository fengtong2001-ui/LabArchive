import Foundation
func testImageJReceipt() throws {
    let f=FileManager.default
    let tmp=f.temporaryDirectory.appendingPathComponent("labReceipt-"+UUID().uuidString,isDirectory:true)
    try f.createDirectory(at:tmp,withIntermediateDirectories:true)
    defer{try? f.removeItem(at:tmp)}
    let root=FolderArchive.canonical(tmp)
    let first=root.appendingPathComponent("实验 甲",isDirectory:true)
    let second=root.appendingPathComponent("实验 乙",isDirectory:true)
    try f.createDirectory(at:first,withIntermediateDirectories:true)
    try f.createDirectory(at:second,withIntermediateDirectories:true)
    let image=first.appendingPathComponent("图.tif"), other=second.appendingPathComponent("图.tif")
    try Data([10]).write(to:image); try Data([95]).write(to:other)
    let result=root.appendingPathComponent("测量.csv")
    try Data("Image,Scope,Channel,Slice,Frame,LengthUnit,Area,Mean,Min,Max,StdDev\n图.tif,whole-plane,1,1,1,pixel,4,10,10,10,0\n".utf8).write(to:result)
    let session=try ImageJReceipt(file:image,root:root)
    let out=try session.publish(result)
    guard out.deletingLastPathComponent().path==first.path, out.lastPathComponent.hasPrefix("图-测量-"),
        !f.fileExists(atPath:second.appendingPathComponent("测量.csv").path) else {
        throw ReadIssue("实验目标串了")
    }
    try Data([5]).write(to:image,options:.atomic)
    do {
        _=try session.publish(result)
        throw ReadIssue("替换原图后，仍然允许发布")
    } catch let e as ReadIssue {
        guard e.message.contains("原图已经") else{throw e}
    }
    let secondSession=try ImageJReceipt(file:other,root:root)
    try f.moveItem(at:second,to:root.appendingPathComponent("移走的实验",isDirectory:true))
    try f.createDirectory(at:second,withIntermediateDirectories:false)
    try Data([5]).write(to:other)
    do {
        _=try secondSession.publish(result)
        throw ReadIssue("替换原目录后，仍允许发布")
    } catch let e as ReadIssue {
        guard e.message.contains("原图已经") else{throw e}
    }
    guard !f.fileExists(atPath:second.appendingPathComponent("测量.csv").path),
          f.fileExists(atPath:result.path) else {throw ReadIssue("拒绝后影响了恢复或写入了新目录")}
    print("PASS: receipt pins source/directory and retains unfiled CSV, same-name control")
}

func testImageJSpool() throws {
    let f=FileManager.default
    let tmp=f.temporaryDirectory.appendingPathComponent("imageJSpool-"+UUID().uuidString,isDirectory:true)
    let experiment=tmp.appendingPathComponent("实验",isDirectory:true)
    try f.createDirectory(at:experiment,withIntermediateDirectories:true)
    defer{try? f.removeItem(at:tmp)}
    let old=experiment.appendingPathComponent("图.tif")
    try Data([1]).write(to:old)
    let spool=try ImageJResultSpool(base:tmp,receipt:ImageJReceipt(file:old,root:tmp))
    let early=spool.folder.appendingPathComponent("measurement-early.part")
    try Data("Image,Scope,Channel,Slice,Frame,LengthUnit,Area,Mean,Min,Max,StdDev\n图.tif,whole-plane,1,1,1,pixel,4,10,10,10,0\n".utf8).write(to:early)
    let empty=try spool.drain()
    guard empty.files.isEmpty,empty.pending.isEmpty else{throw ReadIssue("读入了未提交文件")}
    let good=spool.folder.appendingPathComponent("measurement-early.csv")
    let link=spool.folder.appendingPathComponent("measurement-bad.csv")
    try f.moveItem(at:early,to:good)
    try f.createSymbolicLink(at:link,withDestinationURL:old)
    let first=try spool.drain(),second=try spool.drain()
    guard first.files.count==1,first.pending.count==1,second.files.isEmpty,second.pending.isEmpty,
          f.fileExists(atPath:link.path), !f.fileExists(atPath:good.path)
    else{throw ReadIssue("暂存发布规则不正确")}
    try spool.removeIfEmpty()
    guard f.fileExists(atPath:spool.folder.path) else{throw ReadIssue("删掉了待恢复的暂存目录")}
    print("PASS: spool ignores partial, refuses symlink, publishes once and retains pending")
}

func testImageJSchema() throws {
    let header = "Image,Scope,Channel,Slice,Frame,LengthUnit,Area,Mean,Min,Max,StdDev\n"
    let good = header+"\"图,像.tif\",area-roi,1,1,1,pixel,1,10,8,11,0\n"
    try ImageJReceipt.verify(text:good,image:"图,像.tif")
    let roundoff=header+"\"图,像.tif\",area-roi,2,3,4,um,1,0.9999999999999,1,1,0\n"
    try ImageJReceipt.verify(text:roundoff,image:"图,像.tif")
    for bad in [good.replacingOccurrences(of:"图,像",with:"另一张"),
                good.replacingOccurrences(of:",10,8,",with:",NaN,8,"),
                good.replacingOccurrences(of:",10,8,11,",with:",20,8,11,"),
                good.replacingOccurrences(of:",10,8,11,",with:",-1,8,11,"),
                good.replacingOccurrences(of:",10,8,11,",with:",1e308,-1e308,-1e307,"),
                good.replacingOccurrences(of:",1,1,1,",with:",0,1,1,"),
                good + "extra,row\n", String(good.dropLast(4))] {
        do { try ImageJReceipt.verify(text:bad,image:"图,像.tif") }
        catch { continue }
        throw ReadIssue("accepts malformed or foreign CSV")
    }
    print("PASS: safe copy validates exact CSV source, shape, plane, finite values and coherent min/mean/max")
}

func testOriginalImageJLinked() throws {
    guard let jar=ProcessInfo.processInfo.environment["LAB_IMAGEJ_JAR"],!jar.isEmpty else {return}
    let f=FileManager.default
    let home=f.temporaryDirectory.appendingPathComponent("imageJLinked-"+UUID().uuidString,isDirectory:true)
    try f.createDirectory(at:home,withIntermediateDirectories:true)
    defer{try? f.removeItem(at:home)}
    let base=FolderArchive.canonical(home)
    let producer=URL(fileURLWithPath:"qa/CloudImageJ.java").standardizedFileURL.path
    let macro=URL(fileURLWithPath:"mac/Resources/ImageJ-保存本图测量结果.ijm").standardizedFileURL.path
    let image="样本,图.pgm"
    let pairs=[("甲",12),("乙",95),("替换",99)]
    for (key,value) in pairs {
        let dir=base.appendingPathComponent(key,isDirectory:true)
        try f.createDirectory(at:dir,withIntermediateDirectories:false)
        let pic=dir.appendingPathComponent(image)
        try Data(("P2\n2 2\n255\n"+Array(repeating:String(value),count:4).joined(separator:" ")+"\n").utf8).write(to:pic)
    }
    for (key,value) in pairs {
        let dir=base.appendingPathComponent(key,isDirectory:true),pic=dir.appendingPathComponent(image)
        let queue=try ImageJResultSpool(base:base,receipt:ImageJReceipt(file:pic,root:base))
        let other=base.appendingPathComponent(key=="乙" ? "甲":"乙",isDirectory:true).appendingPathComponent(image)
        let proc=Process()
        proc.executableURL=URL(fileURLWithPath:"/usr/bin/env")
        proc.arguments=["java","-Djava.awt.headless=true","-Dfile.encoding=UTF-8","-cp",jar,producer,macro,
                        key=="替换" ? "REPLACED_PARENT":"FULL","临时窗口标题.pgm",pic.path,other.path,queue.folder.path]
        let capture=Pipe()
        proc.standardOutput=capture;proc.standardError=capture
        try proc.run()
        let output=String(decoding:capture.fileHandleForReading.readDataToEndOfFile(),as:UTF8.self)
        proc.waitUntilExit()
        guard proc.terminationStatus==0,output.contains("Queued:"),
              output.contains("RESULTS_UNCHANGED=2.5") else {throw ReadIssue("真实 ImageJ 运行失败："+output)}
        let drained=try queue.drain()
        if key=="替换" {
            let staged=try f.contentsOfDirectory(at:queue.folder,includingPropertiesForKeys:nil)
            let replacementFiles=try f.contentsOfDirectory(at:dir,includingPropertiesForKeys:nil)
            guard drained.files.isEmpty,drained.pending.count==1,staged.count==1,
                  !replacementFiles.contains(where:{$0.pathExtension=="csv"})
            else{throw ReadIssue("同路径替换可能误写：未通过")}
            print("PASS: real ImageJ old image result remains recoverable; renamed-and-replaced folder received no CSV")
        } else {
            guard drained.files.count==1,drained.pending.isEmpty,
                  let out=drained.files.first, out.deletingLastPathComponent().path==dir.path else{
                throw ReadIssue("真实测量 CSV 落盘异常")
            }
            let rows=try ArchiveDelimited.load(out).rows
            guard rows[1][7]==String(value),rows[1][0]==image else{throw ReadIssue("真实测量来源或数值错误")}
            print("PASS: real ImageJ -> spool -> verified archive writer \(key) mean=\(value)")
        }
    }

    let refreshed=try FolderArchive.index(base)
    for (experiment,expected) in [("甲","12"),("乙","95")] {
        let dir=base.appendingPathComponent(experiment,isDirectory:true)
        let sections=refreshed.matchingSections(in:dir,descendants:false,query:"图 测量",kind:"数据表")
        guard sections.count==1,sections[0].0==dir,sections[0].1.count==1,
              let result=sections[0].1.first, result.ext=="csv",
              refreshed.visibleEntry(result.url,in:dir,descendants:false,query:"图 测量",kind:"数据表") != nil
        else{throw ReadIssue("重新扫描后实际测量未显示在正确实验的表格搜索中")}
        let data=try ArchiveDelimited.load(result.url)
        guard data.rows.count==2,data.rows[1][0]==image,data.rows[1][7]==expected
        else{throw ReadIssue("归档后的重新读取不匹配真实测量")}
    }
    let replacement=base.appendingPathComponent("替换",isDirectory:true)
    guard refreshed.matchingSections(in:replacement,descendants:false,query:"测量",kind:"数据表").isEmpty
    else{throw ReadIssue("替代目录显示了不是自己的测量")}
    print("PASS actual ImageJ output reindexes and is searchable in its own experiment only; replaced folder has no results")
}

func testImageJNaming() throws {
    let image=URL(fileURLWithPath:"/tmp/"+String(repeating:"染",count:78)+".tif")
    let payload=URL(fileURLWithPath:"/tmp/measurement-123456-55.csv")
    let got=ImageJReceipt.outputName(for:image,payload:payload)
    guard got.hasSuffix("-测量-123456-55.csv"),got.utf8.count<=255,
          ExperimentDestination.boundedStem("测🙂量",bytes:6)=="测" else{throw ReadIssue("名称截断破坏 Unicode")}
    print("PASS: descriptive filenames preserve Unicode character boundaries and useful IDs")
}

func testReplacedSpool() throws {
    let f=FileManager.default
    let tmp=f.temporaryDirectory.appendingPathComponent("swap-spool-"+UUID().uuidString,isDirectory:true)
    try f.createDirectory(at:tmp,withIntermediateDirectories:true)
    defer{try? f.removeItem(at:tmp)}
    let photo=tmp.appendingPathComponent("x.tif")
    try Data([10]).write(to:photo)
    let s=try ImageJResultSpool(base:tmp,receipt:ImageJReceipt(file:photo,root:tmp))
    try f.moveItem(at:s.folder,to:tmp.appendingPathComponent("renamed",isDirectory:true))
    try f.createDirectory(at:s.folder,withIntermediateDirectories:false,attributes:[.posixPermissions:0o700])
    var noDrain=false,noCleanup=false
    do {_=try s.drain()}catch{noDrain=true}
    do {try s.removeIfEmpty()}catch{noCleanup=true}
    guard noDrain,noCleanup,f.fileExists(atPath:s.folder.path) else {
        throw ReadIssue("新暂存目录被误读取或移除")
    }
    print("PASS: even an ordinary same-path spool replacement is neither read nor removed")
}

func testImageJLauncherChoice() throws {
    let f=FileManager.default
    let d=f.temporaryDirectory.appendingPathComponent("launcher-"+UUID().uuidString,isDirectory:true)
    defer{try? f.removeItem(at:d)}
    let fiji=d.appendingPathComponent("Fiji.app",isDirectory:true)
    let legacy=d.appendingPathComponent("ImageJ 自定义.app",isDirectory:true)
    try f.createDirectory(at:fiji,withIntermediateDirectories:true)
    for part in ["jre/bin","Contents/Java"]{try f.createDirectory(at:legacy.appendingPathComponent(part,isDirectory:true),withIntermediateDirectories:true)}
    let binary=legacy.appendingPathComponent("jre/bin/java")
    let jar=legacy.appendingPathComponent("Contents/Java/ij.jar")
    try Data().write(to:binary);try Data().write(to:jar)
    try f.setAttributes([.posixPermissions:0o644],ofItemAtPath:binary.path)
    guard ImageJLauncherChoice.preferred([fiji,legacy])==fiji else{throw ReadIssue("未装好时应回落到 Fiji")}
    try f.setAttributes([.posixPermissions:0o700],ofItemAtPath:binary.path)
    guard ImageJLauncherChoice.preferred([fiji,legacy])==legacy,ImageJLauncherChoice.preferred([])==nil
    else{throw ReadIssue("没有优先支持安全归档的 ImageJ 安装")}
    print("PASS: bundled runtime wins over manual-only Fiji, with validated fallback")
}

func testImageJRecoveryInventory() throws {
    let fm=FileManager.default
    let path=fm.temporaryDirectory.appendingPathComponent(UUID().uuidString,isDirectory:true)
    defer{try? fm.removeItem(at:path)}
    let none=try ImageJRecoveryInventory.read(path)
    guard none.csv==0,none.partial==0,!fm.fileExists(atPath:path.path) else{throw ReadIssue("恢复目录不应被扫描器创建")}
    let session=path.appendingPathComponent("ImageJ-"+UUID().uuidString,isDirectory:true)
    try fm.createDirectory(at:path,withIntermediateDirectories:false,attributes:[.posixPermissions:0o700])
    try fm.createDirectory(at:session,withIntermediateDirectories:false,attributes:[.posixPermissions:0o700])
    let csv=session.appendingPathComponent("measurement-1.csv")
    for url in [csv,session.appendingPathComponent("measurement-2.csv.part"),session.appendingPathComponent("unknown.csv")] {
        try Data("原始暂存".utf8).write(to:url)
    }
    try fm.createSymbolicLink(at:session.appendingPathComponent("measurement-3.csv"),withDestinationURL:csv)
    try fm.createSymbolicLink(at:path.appendingPathComponent("ImageJ-"+UUID().uuidString),withDestinationURL:session)
    let second=path.appendingPathComponent("ImageJ-"+UUID().uuidString,isDirectory:true)
    let empty=path.appendingPathComponent("ImageJ-"+UUID().uuidString,isDirectory:true)
    for folder in [second,empty]{try fm.createDirectory(at:folder,withIntermediateDirectories:false,attributes:[.posixPermissions:0o700])}
    try Data([1]).write(to:second.appendingPathComponent("measurement-9.csv.part"))
    try fm.setAttributes([.modificationDate:Date(timeIntervalSince1970:1)],ofItemAtPath:session.path)
    try fm.setAttributes([.modificationDate:Date(timeIntervalSince1970:2)],ofItemAtPath:second.path)
    let result=try ImageJRecoveryInventory.read(path)
    guard result.csv==1,result.partial==2,result.sessions==[second,session],try fm.contentsOfDirectory(atPath:session.path).count==4,
          try String(contentsOf:csv,encoding:.utf8)=="原始暂存"
    else{throw ReadIssue("恢复盘点计入链接或修改了文件")}
    try fm.setAttributes([.posixPermissions:0o755],ofItemAtPath:path.path)
    do{_=try ImageJRecoveryInventory.read(path);throw ReadIssue("恢复盘点接受了非私有目录")}
    catch let error as ReadIssue where error.localizedDescription.contains("不是私有") {}
    print("PASS: read-only recovery inventory separates CSV and .part, never follows links or scans public base")
}

func testSpoolCleanupWithoutDeletingData()throws {
    let fm=FileManager.default
    let root=fm.temporaryDirectory.appendingPathComponent(UUID().uuidString,isDirectory:true)
    try fm.createDirectory(at:root,withIntermediateDirectories:true)
    defer{try? fm.removeItem(at:root)}
    let source=root.appendingPathComponent("图.tif")
    try Data([1]).write(to:source)
    let receipt=try ImageJReceipt(file:source,root:root)
    let empty=try ImageJResultSpool(base:root,receipt:receipt)
    let waiting=try ImageJResultSpool(base:root,receipt:receipt)
    let emptyFolder=empty.folder
    let part=waiting.folder.appendingPathComponent("measurement-42.csv.part")
    let unknownDir=waiting.folder.appendingPathComponent("其它结果",isDirectory:true)
    let nested=unknownDir.appendingPathComponent("保留.txt")
    try fm.createDirectory(at:unknownDir,withIntermediateDirectories:true)
    try Data([1,2,3]).write(to:part)
    try Data([4,5,6]).write(to:nested)
    try empty.removeIfEmpty()
    try waiting.removeIfEmpty()
    let retained=try Data(contentsOf:part)
    let retainedUnknown=try Data(contentsOf:nested)
    guard !fm.fileExists(atPath:emptyFolder.path),retained==Data([1,2,3]),retainedUnknown==Data([4,5,6]) else{
        throw ReadIssue("Atomic cleanup either kept an empty session or removed unfinished data")
    }
    print("PASS atomic empty-only spool cleanup retains partial data and never recursively removes an unknown directory")
}

func testConcurrentSpoolDrain()throws {
    let fm=FileManager.default
    let root=fm.temporaryDirectory.appendingPathComponent(UUID().uuidString,isDirectory:true)
    defer{try? fm.removeItem(at:root)}
    let group=root.appendingPathComponent("实验",isDirectory:true)
    try fm.createDirectory(at:group,withIntermediateDirectories:true)
    let id="同名.tif"
    let image=group.appendingPathComponent(id)
    try Data([3]).write(to:image)
    let spool=try ImageJResultSpool(base:root,receipt:ImageJReceipt(file:image,root:root))
    let header="Image,Scope,Channel,Slice,Frame,LengthUnit,Area,Mean,Min,Max,StdDev\n"
    for i in 1...8 {
        let file=spool.folder.appendingPathComponent("measurement-\(i).csv")
        try Data((header+id+",whole-plane,1,1,1,pixel,4,\(i),\(i),\(i),0\n").utf8).write(to:file)
    }
    let lock=NSLock()
    var outcomes:[Int]=[], issues:[String]=[]
    DispatchQueue.concurrentPerform(iterations:8){_ in
        do{
            let r=try spool.drain()
            lock.lock();defer{lock.unlock()}
            outcomes.append(r.files.count);issues+=r.pending
        }catch{
            lock.lock();defer{lock.unlock()}
            issues.append(error.localizedDescription)
        }
    }
    let files=try fm.contentsOfDirectory(at:group,includingPropertiesForKeys:nil).filter{$0.pathExtension=="csv"}
    let means=try Set(files.map{Int(try ArchiveDelimited.load($0).rows[1][7]) ?? 0})
    guard outcomes.sorted()==[0,0,0,0,0,0,0,8],issues.isEmpty,files.count==8,means==Set(1...8) else{
        throw ReadIssue("Concurrent drain lost or duplicated a measurement")
    }
    print("PASS eight concurrent drain requests archive eight distinct CSVs exactly once")
}

func testBatchedSpoolDrain()throws {
    let fm=FileManager.default
    let root=fm.temporaryDirectory.appendingPathComponent(UUID().uuidString,isDirectory:true)
    defer{try? fm.removeItem(at:root)}
    let group=root.appendingPathComponent("实验",isDirectory:true)
    try fm.createDirectory(at:group,withIntermediateDirectories:true)
    let image=group.appendingPathComponent("序列.tif")
    try Data([1]).write(to:image)
    let spool=try ImageJResultSpool(base:root,receipt:ImageJReceipt(file:image,root:root))
    let header="Image,Scope,Channel,Slice,Frame,LengthUnit,Area,Mean,Min,Max,StdDev\n"
    for i in 101...132 {
        let str=header+"序列.tif,whole-plane,1,1,1,pixel,4,\(i),\(i),\(i),0\n"
        try Data(str.utf8).write(to:spool.folder.appendingPathComponent("measurement-\(i).csv"))
    }
    try Data("Incomplete".utf8).write(to:spool.folder.appendingPathComponent("measurement-100.csv"))
    let a=try spool.drain(limit:7)
    let b=try spool.drain(limit:7)
    var total=a.files.count+b.files.count
    var r=b
    while r.more {
        r=try spool.drain(limit:7)
        total+=r.files.count
    }
    let none=try spool.drain()
    guard a.more && b.more && a.files.count==6 && a.pending.count==1 && b.files.count==7 &&
        total==32 && r.files.count==5 && !r.more && none.files.isEmpty && none.pending.isEmpty && !none.more,
        try fm.contentsOfDirectory(atPath:spool.folder.path)==["measurement-100.csv"] else{
        throw ReadIssue("Expected bounded publication, successful final drain, and one retained bad result")
    }
    print("PASS 33 queued results process in bounded batches; 32 written, one invalid left, final drain is empty")
}
