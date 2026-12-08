import Foundation
import AppKit
import Darwin

struct ExperimentCopySummary {
    let placed:Int
    let skipped:Int
    let failed:Int

    func text(destination:String)->String{
        var parts:[String]=[]
        if placed>0 {parts.append("已归档 \(placed) 个到 "+destination)}
        if skipped>0 {parts.append("\(skipped) 个已经在目标目录")}
        if failed>0 {parts.append("\(failed) 个未完成")}
        return parts.isEmpty ? "没有文件需要归档。":parts.joined(separator:"；")
    }
}

struct ExperimentDestination {
    let file:URL
    let root:URL
    private let target:FolderWriteTarget
    var url:URL{target.url}

    init(file:URL,root:URL)throws{
        try self.init(file:file,target:FolderWriteTarget(file.deletingLastPathComponent(),root:root))
    }
    init(file:URL,target:FolderWriteTarget)throws {
        let absolute=file.standardizedFileURL
        guard absolute.deletingLastPathComponent().standardizedFileURL==target.url else{
            throw ReadIssue("该结果与选择的实验目录不一致。")
        }
        self.target=target
        let v=try absolute.resourceValues(forKeys:[.isRegularFileKey,.isSymbolicLinkKey])
        guard v.isRegularFile==true,v.isSymbolicLink != true else{throw ReadIssue("原件已移动，或不是普通文件。请刷新后再试。")}
        self.file=absolute;self.root=target.root
    }

    func check()throws{try target.check()}

    static func boundedStem(_ name:String,bytes:Int) -> String {
        guard bytes>0 else{return ""}
        var sequence="", used=0
        for ch in name {
            let count=String(ch).utf8.count
            guard used+count<=bytes else {break}
            sequence.append(ch);used+=count
        }
        return sequence
    }

    func put(_ sources:[URL], fileName:((URL) throws -> String)? = nil, prepare:((Int32) throws -> Void)? = nil)->(files:[URL],failed:[String],skipped:Int){
        return target.put(sources, fileName:fileName, prepare:prepare)
    }
}

extension FolderWriteTarget {
    func put(_ sources:[URL], fileName:((URL) throws -> String)? = nil, prepare:((Int32) throws -> Void)? = nil, copyAttributes:Bool = false)->(files:[URL],failed:[String],skipped:Int){
        var result=([URL](),[String](),0)
        let dirFD=fd
        do{try check()}catch{return ([],[error.localizedDescription],0)}
        for source in sources{
            do{
                try check()
                let input=open(source.path,O_RDONLY|O_NOFOLLOW|O_NONBLOCK|O_CLOEXEC)
                guard input>=0 else{throw ReadIssue("结果文件无法读取或是符号链接。")}
                defer{close(input)}
                let initial=try EditAuxSourceStamp.descriptor(input)
                if FolderArchive.canonical(source.deletingLastPathComponent())==url{result.2+=1;continue}
                let temp=".labarchive-result-"+UUID().uuidString
                let output=openat(dirFD,temp,O_RDWR|O_CREAT|O_EXCL|O_NOFOLLOW|O_CLOEXEC,0o600)
                guard output>=0 else{throw ReadIssue("无法在实验文件夹准备新结果。")}
                defer{if ownsStage(temp,descriptor:output){_ = unlinkat(dirFD,temp,0)};close(output)}
                guard fcopyfile(input,output,nil,copyfile_flags_t(COPYFILE_DATA | (copyAttributes ? COPYFILE_XATTR : 0)))==0,
                      fsync(output)==0,try EditAuxSourceStamp.descriptor(output).size==initial.size,
                      try EditAuxSourceStamp.descriptor(input)==initial else{
                    throw ReadIssue("结果复制不完整或源文件刚刚发生了修改。")
                }
                if let prepare {
                    guard lseek(output,0,SEEK_SET)>=0 else{throw ReadIssue("无法复核暂存输出。")}
                    try prepare(output)
                }
                let name=try fileName?(source) ?? source.lastPathComponent
                guard !name.isEmpty, !name.hasPrefix("."), !name.contains("/"), !name.contains("\0"),
                      name.utf8.count<=255 else{throw ReadIssue("结果文件名无效。")}
                let projected=URL(fileURLWithPath:name)
                let ext=projected.pathExtension, stem=projected.deletingPathExtension().lastPathComponent
                var added=false
                for n in 1...999{
                    let number=" ("+String(n)+")"
                    let extensionTail=ext.isEmpty ? "":"."+ext
                    let suffix=number+extensionTail
                    let renamingUsesWholeName=suffix.utf8.count>=255
                    let tail=renamingUsesWholeName ? number:suffix
                    let stemForCopy=renamingUsesWholeName ? name:stem
                    let short=ExperimentDestination.boundedStem(stemForCopy,bytes:255-tail.utf8.count)
                    let next=n==1 ? name:short+tail
                    try check()
                    guard (try? EditAuxSourceStamp(source))==initial,
                          (try? EditAuxSourceStamp.descriptor(input))==initial else{
                        throw ReadIssue("归档时选定源文件被移动、更改或替换。")
                    }
                    guard ownsStage(temp,descriptor:output) else{throw ReadIssue("结果暂存已被替换，未发布。")}
                    if renameatx_np(dirFD,temp,dirFD,next,UInt32(RENAME_EXCL))==0{
                        result.0.append(url.appendingPathComponent(next));added=true;break
                    }
                    if errno != EEXIST {throw ReadIssue("系统未能保存新结果。")}
                }
                if !added{throw ReadIssue("目标文件夹内同名结果太多。")}
            }catch{result.1.append(source.lastPathComponent+"："+error.localizedDescription)}
        }
        return result
    }
}

enum ImageJHandoff {
    static var app:URL? {
        let w=NSWorkspace.shared
        let registered=["ImageJ","net.imagej.ImageJ","sc.fiji","org.fiji"].compactMap{
            w.urlForApplication(withBundleIdentifier:$0)
        }
        let common=["/Applications/ImageJ.app","/Applications/Fiji.app"].map{
            URL(fileURLWithPath:$0)
        }.filter {Bundle(url:$0)?.executableURL != nil}
        return ImageJLauncherChoice.preferred(registered+common)
    }
    private static func spoolLocation(createParent:Bool) throws -> URL {
        try FileManager.default.url(for:.applicationSupportDirectory,in:.userDomainMask,
                                    appropriateFor:nil,create:createParent)
            .appendingPathComponent("实验档案测量暂存",isDirectory:true)
    }
    @MainActor
    static func revealPendingResults() throws -> String {
        let base=try spoolLocation(createParent:false)
        let inventory=try ImageJRecoveryInventory.read(base)
        guard inventory.csv>0 || inventory.partial>0 else{return "还没有保留的 ImageJ 测量。"}
        NSWorkspace.shared.activateFileViewerSelecting(Array(inventory.sessions.prefix(12)))
        return "本机暂存：\(inventory.csv) 份 CSV，\(inventory.partial) 份未完成；不会自动归档。"
    }
    private static func spoolBase() throws -> URL {
        let base=try spoolLocation(createParent:true)
        if mkdir(base.path,0o700) != 0 && errno != EEXIST {
            throw ReadIssue("无法创建测量暂存目录。")
        }
        var info=stat()
        guard lstat(base.path,&info)==0, info.st_mode & S_IFMT == S_IFDIR,
              info.st_uid==geteuid(), info.st_mode & 0o077 == 0 else {
            throw ReadIssue("测量暂存目录不是当前用户的私有文件夹，已停止。")
        }
        return base
    }

    @MainActor
    static func launchBundledLegacy(app:URL,file:URL,target:FolderWriteTarget,
                                    onEvent:@escaping ([URL],[String],URL)->Void)throws->Bool {
        guard let runtime=ImageJLauncherChoice.bundledRuntime(in:app) else{return false}
        let (java,jar)=runtime
        guard let starter=Bundle.main.url(forResource:"LabArchive-ImageJ-Start",withExtension:"ijm"),
              let hotkey=Bundle.main.url(forResource:"LabArchive-ImageJ-Shortcut",withExtension:"ijm") else {
            throw ReadIssue("此版缺少测量资源，请重新安装。")
        }
        let queue=try ImageJResultSpool(base:spoolBase(),receipt:ImageJReceipt(file:file,target:target))
        guard ![file.path,hotkey.path,queue.folder.path].contains(where:{$0.contains("\n")}) else {
            try? queue.removeIfEmpty()
            throw ReadIssue("路径包含换行符，不能安全传给 ImageJ。")
        }
        let p=Process()
        p.executableURL=java;p.currentDirectoryURL=app
        p.arguments=["-Dfile.encoding=UTF-8","-Xdock:name=ImageJ","-jar",jar.path,"-ijpath",app.path,
                     "-port0","-macro",starter.path,[file.path,hotkey.path,queue.folder.path].joined(separator:"\n")]
        do {try p.run()} catch {try? queue.removeIfEmpty();throw error}
        Task { @MainActor in
            var reportedUnavailable=false
            func poll() async -> Bool {
                do {
                    let r=try await Task.detached(priority:.utility){try queue.drain()}.value
                    if !r.files.isEmpty || !r.pending.isEmpty {onEvent(r.files,r.pending,queue.folder)}
                    reportedUnavailable=false
                    return r.more
                }catch{
                    if !reportedUnavailable{onEvent([],[error.localizedDescription],queue.folder)}
                    reportedUnavailable=true
                    return false
                }
            }
            repeat {
                let more=await poll()
                if !p.isRunning{break}
                if more{await Task.yield()}
                else{try? await Task.sleep(nanoseconds:550_000_000)}
            }while !Task.isCancelled
            guard !Task.isCancelled else{return}
            // Drain every remaining batch because ImageJ can enqueue a last result at exit.
            while !Task.isCancelled,await poll(){await Task.yield()}

            try? queue.removeIfEmpty()
            if let problem=ImageJExitNotice.message(status:p.terminationStatus,signal:p.terminationReason == .uncaughtSignal){
                onEvent([],[problem],queue.folder)
            }
        }
        return true
    }
    static var macro:URL? { Bundle.main.url(forResource:"ImageJ-保存本图测量结果",withExtension:"ijm") }
}
