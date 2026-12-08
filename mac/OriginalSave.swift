import Foundation
import Darwin

struct EditAuxSourceStamp: Equatable {
    let device:dev_t, inode:ino_t, size:off_t
    let modSeconds:Int, modNanos:Int, changeSeconds:Int, changeNanos:Int
    let permissions:mode_t, links:nlink_t
    init(_ url:URL)throws {
        var info=stat()
        guard lstat(url.path,&info)==0 else{throw ReadIssue("原文件已移动或无法读取。")}
        try self.init(info)
    }
    init(_ raw:stat)throws {
        guard raw.st_mode & S_IFMT == S_IFREG else {throw ReadIssue("只编辑普通文件，不会通过符号链接写入。")}
        device=raw.st_dev;inode=raw.st_ino;size=raw.st_size
        modSeconds=raw.st_mtimespec.tv_sec;modNanos=raw.st_mtimespec.tv_nsec
        changeSeconds=raw.st_ctimespec.tv_sec;changeNanos=raw.st_ctimespec.tv_nsec
        permissions=raw.st_mode;links=raw.st_nlink
    }
    static func descriptor(_ fd:Int32)throws->Self {
        var info=stat()
        guard fstat(fd,&info)==0 else{throw ReadIssue("无法复核已打开的文件。")}
        return try Self(info)
    }
}

struct ArchiveRevealReceipt {
    let url:URL
    private let stamp:EditAuxSourceStamp
    init(_ url:URL)throws {self.url=url;stamp=try EditAuxSourceStamp(url)}
    func current(in root:URL)->URL? {
        guard (try? FolderArchive.validatedTarget(url.deletingLastPathComponent(),root:root)) != nil,
              (try? EditAuxSourceStamp(url))==stamp else{return nil}
        return url
    }
}

enum ArchiveOriginalSave {
    static let backupFolder = ".实验档案备份"
    struct Saved {
        let backup:URL
        let document:ArchiveEditable
        let stamp:EditAuxSourceStamp?
    }
    static func openSnapshot(_ source:URL,within target:FolderWriteTarget?=nil)throws->(EditAuxSourceStamp,ArchiveEditable){
        if let target {
            guard source.deletingLastPathComponent().standardizedFileURL==target.url else{throw ReadIssue("编辑文件不在原实验目录。")}
            try target.check()
        }
        let before=try EditAuxSourceStamp(source)
        let document=try ArchiveEditable.load(source)
        guard try EditAuxSourceStamp(source)==before else{throw ReadIssue("读取期间文件发生变化。请重新打开。")}
        try target?.check()
        return (before,document)
    }
    static func directories(_ source:URL, root:URL)throws->(URL,URL) {
        let p=try FolderArchive.validatedTarget(source.deletingLastPathComponent(),root:root)
        let b=p.appendingPathComponent(backupFolder,isDirectory:true)
        return (p,b)
    }
    static func availableBackupDirectory(experiment:URL,root:URL)->URL? {
        let url=experiment.appendingPathComponent(backupFolder,isDirectory:true)
        guard let destination=try? FolderArchive.validatedTarget(url,root:root) else{return nil}
        var info=stat()
        guard lstat(destination.path,&info)==0, info.st_mode & S_IFMT==S_IFDIR,
              info.st_uid==geteuid(), info.st_mode & 0o077==0 else{return nil}
        return destination
    }
    static func publishEditedCopy(named input:String,ext:String,to target:FolderWriteTarget,
                                  write:(URL)throws->Void)throws->URL {
        let new=input.trimmingCharacters(in:.whitespacesAndNewlines)
        guard !new.isEmpty,!new.hasPrefix("."),!new.hasSuffix("."),!new.contains("/"),!new.contains(":"),
              !new.unicodeScalars.contains(where:{CharacterSet.controlCharacters.contains($0)}),
              ArchiveEditable.extensions.contains(ext) else{throw ReadIssue("请输入有效的副本名称。")}
        let name=(new as NSString).pathExtension.lowercased()==ext ? new:new+"."+ext
        guard name.utf8.count<=240 else{throw ReadIssue("副本名称过长。")}
        try target.check()
        let dir=FileManager.default.temporaryDirectory
            .appendingPathComponent("LabArchive-copy-"+UUID().uuidString,isDirectory:true)
        guard mkdir(dir.path,0o700)==0 else{throw ReadIssue("无法创建私有暂存，未保存副本。")}
        defer{try? FileManager.default.removeItem(at:dir)}
        let proposal=dir.appendingPathComponent("candidate."+ext)
        try write(proposal)
        let before=try EditAuxSourceStamp(proposal)
        _=try ArchiveEditable.load(proposal)
        let bytes=try boundedBytes(proposal,max:24*1024*1024)
        guard try EditAuxSourceStamp(proposal)==before,bytes.count==before.size else{
            throw ReadIssue("编辑副本在校验期间发生变化，未保存。")
        }
        return try target.publishNewFile(bytes,name:name)
    }
    static func run(source:URL,root:URL,expected:EditAuxSourceStamp,write:(URL)throws->Void)throws->Saved {
        let r=try replace(source:source,root:root,expected:expected,write:write,verify:ArchiveEditable.load)
        return Saved(backup:r.backup,document:r.payload,stamp:r.stamp)
    }
    static func replace<T>(source:URL,root:URL,expected:EditAuxSourceStamp,write:(URL)throws->Void,verify:(URL)throws->T)throws->(backup:URL,payload:T,stamp:EditAuxSourceStamp?) {
        // Coordinate with macOS editors and file providers that use document coordination.
        let coord=NSFileCoordinator(filePresenter:nil)
        var coordination:NSError?
        var outcome:Result<(backup:URL,payload:T,stamp:EditAuxSourceStamp?),Error>?
        coord.coordinate(writingItemAt:source,options:.forReplacing,error:&coordination){ url in
            outcome=Result {
                guard url.standardizedFileURL==source.standardizedFileURL else{throw ReadIssue("原文件位置已变化，未覆盖。")}
                return try writeCoordinated(source:source,root:root,expected:expected,write:write,verify:verify)
            }
        }
        if let outcome{return try outcome.get()}
        throw ReadIssue("无法协调原文件的写入，未覆盖。"+(coordination.map{"（"+$0.localizedDescription+"）"} ?? ""))
    }
    private static func writeCoordinated<T>(source:URL,root:URL,expected:EditAuxSourceStamp,write:(URL)throws->Void,verify:(URL)throws->T)throws->(backup:URL,payload:T,stamp:EditAuxSourceStamp?) {
        let fm=FileManager.default
        let (parent,backups)=try directories(source,root:root)
        let parentFD=open(parent.path,O_RDONLY|O_NOFOLLOW|O_DIRECTORY|O_CLOEXEC)
        guard parentFD>=0 else{throw ReadIssue("原文件所在的目录无法安全打开。")}
        defer{close(parentFD)}
        let originalName=source.lastPathComponent
        let incoming=openat(parentFD,originalName,O_RDONLY|O_NOFOLLOW|O_NONBLOCK|O_CLOEXEC)
        guard incoming>=0 else{throw ReadIssue("原文件已移动或无法读取，未覆盖。")}
        defer{close(incoming)}
        func originalUnchanged()throws {
            guard try EditAuxSourceStamp.descriptor(incoming)==expected else{throw ReadIssue("原文件已被其他应用修改。未覆盖，草稿可以另存。")}
            var current=stat()
            guard fstatat(parentFD,originalName,&current,AT_SYMLINK_NOFOLLOW)==0,
                  (try? EditAuxSourceStamp(current))==expected,
                  (try? EditAuxSourceStamp(source))==expected
            else{throw ReadIssue("原文件已被移动、替换或修改。未覆盖，草稿可以另存。")}
        }
        try originalUnchanged()
        guard expected.links==1,faccessat(parentFD,originalName,W_OK,0)==0,expected.permissions & 0o222 != 0 else{
            throw ReadIssue("原文件没有写入权限，或与别处共用硬链接。请另存副本。")
        }
        // Editors produce their candidate in a private workspace, not by deriving a
        // writable URL through the experiment path while it may be renamed.
        let work=FileManager.default.temporaryDirectory
            .appendingPathComponent("LabArchive-edit-"+UUID().uuidString,isDirectory:true)
        guard mkdir(work.path,0o700)==0 else{throw ReadIssue("无法创建私有编辑暂存，未覆盖。")}
        defer{try? fm.removeItem(at:work)}
        let proposal=work.appendingPathComponent("staged."+source.pathExtension)
        try write(proposal)
        let candidate=open(proposal.path,O_RDONLY|O_NOFOLLOW|O_NONBLOCK|O_CLOEXEC)
        guard candidate>=0 else{throw ReadIssue("无法打开待保存文件，未覆盖。")}
        defer{close(candidate)}
        let proposed=try EditAuxSourceStamp.descriptor(candidate)
        guard proposed.links==1,(try? EditAuxSourceStamp(proposal))==proposed else{
            throw ReadIssue("待保存文件不是独立的普通文件，未覆盖。")
        }
        let reopened=try verify(proposal)
        guard try EditAuxSourceStamp.descriptor(candidate)==proposed,
              (try? EditAuxSourceStamp(proposal))==proposed else{throw ReadIssue("校验期间待保存文件改变，未覆盖。")}
        try originalUnchanged()

        let tempName=".labarchive-save-"+UUID().uuidString
        let stageFD=openat(parentFD,tempName,O_RDWR|O_CREAT|O_EXCL|O_NOFOLLOW|O_CLOEXEC,0o600)
        guard stageFD>=0 else{throw ReadIssue("无法创建安全写入文件，未覆盖。")}
        defer{
            // Never delete any replacement installed at the same name.
            var leaf=stat(), held=stat()
            if fstatat(parentFD,tempName,&leaf,AT_SYMLINK_NOFOLLOW)==0,
               fstat(stageFD,&held)==0,leaf.st_dev==held.st_dev,leaf.st_ino==held.st_ino {
                _=unlinkat(parentFD,tempName,0)
            }
            close(stageFD)
        }
        guard fcopyfile(candidate,stageFD,nil,copyfile_flags_t(COPYFILE_DATA))==0,
              try EditAuxSourceStamp.descriptor(candidate)==proposed,
              try EditAuxSourceStamp.descriptor(stageFD).size==proposed.size,
              fcopyfile(incoming,stageFD,nil,copyfile_flags_t(COPYFILE_METADATA))==0,
              futimens(stageFD,nil)==0,
              fsync(stageFD)==0 else {throw ReadIssue("未能保留原件权限及属性，或无法写入磁盘。未覆盖。")}
        try originalUnchanged()

        if mkdirat(parentFD,backupFolder,0o700) != 0 && errno != EEXIST {throw ReadIssue("无法创建备份文件夹，未覆盖。")}
        let backupFD=openat(parentFD,backupFolder,O_RDONLY|O_DIRECTORY|O_NOFOLLOW|O_CLOEXEC)
        guard backupFD>=0 else{throw ReadIssue("备份路径不可写或是符号链接，未覆盖。")}
        defer{close(backupFD)}
        var backupInfo=stat()
        guard fstat(backupFD,&backupInfo)==0,backupInfo.st_uid==geteuid(),
              backupInfo.st_mode & 0o077 == 0 else {throw ReadIssue("备份文件夹不是当前用户的私有文件夹，未覆盖。")}
        let dt=DateFormatter()
        dt.locale=Locale(identifier:"en_US_POSIX");dt.dateFormat="yyyyMMdd-HHmmss"
        let stem=String(source.deletingPathExtension().lastPathComponent.unicodeScalars.prefix(35))
        let backupName=stem+"-保存前-"+dt.string(from:Date())+"-"+String(UUID().uuidString.prefix(8))+"."+source.pathExtension
        let backup=backups.appendingPathComponent(backupName)
        let bf=openat(backupFD,backupName,O_WRONLY|O_CREAT|O_EXCL|O_NOFOLLOW|O_CLOEXEC,0o600)
        guard bf>=0 else{throw ReadIssue("无法建立可恢复备份，未覆盖。")}
        var keepBackup=false
        defer{close(bf);if !keepBackup{_ = unlinkat(backupFD,backupName,0)}}
        guard lseek(incoming,0,SEEK_SET)==0,
              fcopyfile(incoming,bf,nil,copyfile_flags_t(COPYFILE_DATA|COPYFILE_METADATA))==0,
              fsync(bf)==0,(try? EditAuxSourceStamp.descriptor(bf).size)==expected.size
        else{throw ReadIssue("原文件备份未完整写入，未覆盖。")}
        // Directory fsync support varies; the backup file data itself is fsynced above.
        _=fsync(backupFD)
        _=try FolderArchive.validatedTarget(parent,root:root)
        _=try FolderArchive.validatedTarget(backups,root:root)
        var stagedNow=stat(),backupNow=stat()
        let verifiedStage=try EditAuxSourceStamp.descriptor(stageFD)
        let verifiedBackup=try EditAuxSourceStamp.descriptor(bf)
        guard fstatat(parentFD,tempName,&stagedNow,AT_SYMLINK_NOFOLLOW)==0,
              (try? EditAuxSourceStamp(stagedNow))==verifiedStage,
              lstat(backup.path,&backupNow)==0,(try? EditAuxSourceStamp(backupNow))==verifiedBackup else{
            throw ReadIssue("准备好的文件或备份已移位，未覆盖。")
        }
        try originalUnchanged()
        // Same-volume atomic replacement. A failed rename leaves the source intact.
        guard renameat(parentFD,tempName,parentFD,originalName)==0 else{
            throw ReadIssue("系统拒绝替换原文件，未覆盖。")
        }
        keepBackup=true
        _=fsync(parentFD)
        let current=try? EditAuxSourceStamp.descriptor(stageFD)
        let fresh=try? EditAuxSourceStamp(source)
        return (backup,reopened,current == fresh ? current:nil)
    }
}
