import Foundation
import Darwin

struct ReadIssue: LocalizedError {
    let message: String
    init(_ message: String) { self.message = message }
    var errorDescription: String? { message }
}
enum ArchiveFileOrder:String, CaseIterable {
    case name="按名称", newest="最新在前"
    func sort(_ entries:[Entry])->[Entry] {
        guard self == .newest else{return entries}
        return entries.sorted{
            let a=$0.date ?? .distantPast,b=$1.date ?? .distantPast
            return a==b ? $0.title.localizedStandardCompare($1.title) == .orderedAscending : a>b
        }
    }
}
struct ArchiveViewScope:Equatable {
    let root:URL
    let folder:URL?
    let file:URL?
    func admits(root:URL?,folder:URL?,file:URL?,loading:Bool)->Bool{
        !loading && self.root==root && self.folder==folder && self.file==file
    }
}

struct FolderSnapshot {
    let id = UUID()
    let tree: Folder
    let sections: [URL: [Entry]]
    let populatedFolders: [URL]
    let directoryIDs:[URL:ArchiveDirectoryID]
    let blocked: Int
    let capped: Bool
    func writeTarget(_ folder:URL)throws->FolderWriteTarget {
        let normalized=folder.standardizedFileURL
        guard let identity=directoryIDs[normalized] else{throw ReadIssue("请刷新并重新选择目标目录。")}
        return try FolderWriteTarget(normalized,root:tree.url,expected:identity)
    }
    func restoredFolder(root:String,folder:String)->URL {
        let candidate=URL(fileURLWithPath:folder,isDirectory:true).standardizedFileURL
        guard root==tree.url.path,!folder.isEmpty,FolderArchive.inside(candidate,tree.url),sections[candidate] != nil else{return tree.url}
        return candidate
    }
    func ancestors(of folder:URL) -> [URL] {
        guard sections[folder] != nil, FolderArchive.inside(folder,tree.url) else{return []}
        var ancestors:[URL]=[]
        var cursor=folder
        while cursor != tree.url {
            let parent=cursor.deletingLastPathComponent().standardizedFileURL
            guard parent != cursor, sections[parent] != nil else{return []}
            ancestors.append(parent)
            cursor=parent
        }
        return ancestors
    }
    func matchingSections(in folder:URL, descendants:Bool, query:String, kind:String?) -> [(URL,[Entry])] {
        guard let direct = sections[folder] else { return [] }
        let terms=query.split(whereSeparator:{ $0.isWhitespace }).map(String.init)
        var groups: [(URL,[Entry])] = []
        func append(_ url: URL, entries: [Entry]) {
            guard let first = entries.first else { return }
            // All entries in this section share the same relative folder path.
            let nameTerms = Self.remainingTerms(terms, in: first.detail)
            if nameTerms.isEmpty && kind == nil {
                groups.append((url, entries))
                return
            }
            var visible: [Entry] = []
            for entry in entries {
                if Task.isCancelled { return }
                if Self.matches(entry, nameTerms: nameTerms, kind: kind) { visible.append(entry) }
            }
            if !visible.isEmpty { groups.append((url, visible)) }
        }
        append(folder, entries: direct)
        if descendants {
            let atRoot = folder == tree.url
            for url in populatedFolders where url != folder {
                if Task.isCancelled { return [] }
                if atRoot || FolderArchive.inside(url, folder), let entries = sections[url] {
                    append(url, entries: entries)
                }
            }
        }
        return groups
    }
    func selectionAfterReload(_ candidate:URL?,in folder:URL,descendants:Bool,query:String,kind:String?)->URL? {
        visibleEntry(candidate,in:folder,descendants:descendants,query:query,kind:kind)?.url
    }
    func visibleEntry(_ selected:URL?,in folder:URL,descendants:Bool,query:String,kind:String?)->Entry? {
        guard let selected else{return nil}
        let parent=selected.deletingLastPathComponent().standardizedFileURL
        guard Self.includes(parent,under:folder,descendants:descendants) else{return nil}
        let terms=query.split(whereSeparator:{ $0.isWhitespace }).map(String.init)
        guard let entry = sections[parent]?.first(where: { $0.url == selected }),
              Self.matches(entry, nameTerms: Self.remainingTerms(terms, in: entry.detail), kind: kind)
        else { return nil }
        return entry
    }
    private static func includes(_ candidate:URL,under folder:URL,descendants:Bool)->Bool {
        candidate==folder || (descendants && FolderArchive.inside(candidate,folder))
    }
    private static func remainingTerms(_ terms: [String], in folderPath: String) -> [String] {
        terms.filter { !folderPath.localizedCaseInsensitiveContains($0) }
    }
    private static func matches(_ item: Entry, nameTerms: [String], kind: String?) -> Bool {
        if !nameTerms.isEmpty {
            let name = item.title
            guard nameTerms.allSatisfy({ name.localizedCaseInsensitiveContains($0) }) else { return false }
        }
        return kind == nil || item.kind == kind
    }
}

struct ArchiveDirectoryID: Equatable {
    let dev:dev_t
    let inode:ino_t
    init(dev:dev_t,inode:ino_t){self.dev=dev;self.inode=inode}
    init(_ url:URL)throws {
        var info=stat()
        guard lstat(url.path,&info)==0,info.st_mode & S_IFMT == S_IFDIR else {
            throw ReadIssue("档案目录已移动、不可读或变成链接。")
        }
        dev=info.st_dev;inode=info.st_ino
    }
}

enum FolderArchive {
    static let fm = FileManager.default
    static let fileLimit = 60_000
    static let folderLimit = 15_000
    static let keys: Set<URLResourceKey> = [.isDirectoryKey,.isRegularFileKey,.isSymbolicLinkKey,.isPackageKey,.fileSizeKey,.contentModificationDateKey]
    static func canonical(_ url: URL) -> URL { url.standardizedFileURL.resolvingSymlinksInPath().standardizedFileURL }
    static func inside(_ child: URL, _ root: URL) -> Bool {
        let p = child.standardizedFileURL.pathComponents, r = root.standardizedFileURL.pathComponents
        return p.count >= r.count && Array(p.prefix(r.count)) == r
    }
    static func relative(_ child: URL, _ root: URL) -> String {
        guard inside(child, root) else { return child.lastPathComponent }
        return child.standardizedFileURL.pathComponents.dropFirst(root.standardizedFileURL.pathComponents.count).joined(separator:" / ")
    }
    static func index(_ picked: URL,fileBudget:Int=fileLimit,folderBudget:Int=folderLimit,
                      cancelled:()->Bool={Task.isCancelled}) throws -> FolderSnapshot {
        if cancelled(){throw CancellationError()}
        let root = canonical(picked)
        let rootID=try ArchiveDirectoryID(root)
        var directoryIDs=[URL:ArchiveDirectoryID]()
        var sections = [URL:[Entry]](), blocked = 0, folders = 0, total = 0, capped = false
        func walk(_ dir: URL, depth: Int) throws -> Folder? {
            if cancelled(){throw CancellationError()}
            guard let identity=try? ArchiveDirectoryID(dir) else{blocked+=1;return nil}
            func discardMovedFolder()->Folder? {
                for key in Array(sections.keys) where FolderArchive.inside(key,dir){
                    sections.removeValue(forKey:key);directoryIDs.removeValue(forKey:key)
                }
                blocked+=1
                return nil
            }
            folders += 1
            let items: [URL]
            do {
                items = try fm.contentsOfDirectory(at:dir, includingPropertiesForKeys:Array(keys),options:[.skipsHiddenFiles])
                    .sorted { $0.lastPathComponent.localizedStandardCompare($1.lastPathComponent) == .orderedAscending }
            } catch {
                if depth == 0 { throw ReadIssue("无法读取所选文件夹：\(error.localizedDescription)") }
                blocked += 1; return nil
            }
            var entries = [Entry](), children = [Folder]()
            lazy var detail = relative(dir,root)
            for item in items {
                if cancelled(){throw CancellationError()}
                guard let info = try? item.resourceValues(forKeys:keys) else { blocked += 1; continue }
                if info.isSymbolicLink == true || info.isPackage == true { continue }
                let u = item.standardizedFileURL
                if info.isDirectory == true {
                    if depth >= 48 || folders >= max(1,folderBudget) { capped = true }
                    else if let child=try walk(u,depth:depth+1){children.append(child)}
                } else if info.isRegularFile == true {
                    if total >= max(0,fileBudget) {capped=true;continue}
                    total += 1
                    entries.append(Entry(url:u,detail:detail,size:info.fileSize ?? 0,date:info.contentModificationDate))
                }
            }
            guard (try? ArchiveDirectoryID(dir))==identity else{return discardMovedFolder()}
            sections[dir] = entries
            directoryIDs[dir]=identity
            return Folder(url:dir,children:children.isEmpty ? nil : children)
        }
        let tree = try walk(root,depth:0)
        if cancelled(){throw CancellationError()}
        guard let tree,(try? ArchiveDirectoryID(root))==rootID else {
            throw ReadIssue("扫描期间档案根目录被移动或替换，请重新选择。")
        }
        let populated = sections.compactMap { $0.value.isEmpty ? nil : $0.key }.sorted {
            $0.path.localizedStandardCompare($1.path) == .orderedAscending
        }
        return FolderSnapshot(tree:tree,sections:sections,populatedFolders:populated,directoryIDs:directoryIDs,blocked:blocked,capped:capped)
    }
    static func validatedTarget(_ target: URL, root: URL) throws -> URL {
        let realRoot = canonical(root), expected = target.standardizedFileURL, real = canonical(expected)
        guard inside(expected,realRoot), expected.path == real.path,
              try real.resourceValues(forKeys:[.isDirectoryKey]).isDirectory == true
        else { throw ReadIssue("目标文件夹已移动、是链接，或不在当前档案目录内。请刷新后再选。") }
        return real
    }
    static func addFolder(to target: URL, root: URL, name input: String) throws -> URL {
        try FolderWriteTarget(target,root:root).addFolder(name:input)
    }
    static func exists(_ url: URL) -> Bool {
        fm.fileExists(atPath:url.path) || (try? fm.destinationOfSymbolicLink(atPath:url.path)) != nil
    }
    static func copy(_ sources: [URL], to target: URL, root: URL) -> (files:[URL], failed:[String], skipped:Int) {
        do { return try FolderWriteTarget(target,root:root).put(sources, copyAttributes:true) }
        catch { return ([], [error.localizedDescription], 0) }
    }
}

/// Holds the original directory open across a file picker or asynchronous write.
final class FolderWriteTarget: @unchecked Sendable {
    let url: URL
    let root: URL
    let fd: Int32
    private let original: stat

    init(_ target: URL, root: URL,expected:ArchiveDirectoryID?=nil) throws {
        self.root = FolderArchive.canonical(root)
        url = try FolderArchive.validatedTarget(target, root: self.root)
        let opened = open(url.path, O_RDONLY | O_DIRECTORY | O_NOFOLLOW | O_CLOEXEC)
        guard opened >= 0 else { throw ReadIssue("无法打开原文件夹，请刷新后再试。") }
        var descriptor = stat()
        do {
            guard fstat(opened, &descriptor) == 0 else { throw Self.stale }
            if let expected, ArchiveDirectoryID(dev:descriptor.st_dev,inode:descriptor.st_ino) != expected {throw Self.stale}
            try Self.verify(url: url, root: self.root, original: descriptor)
        } catch {
            close(opened)
            throw error
        }
        fd = opened
        original = descriptor
    }

    func addFolder(name input:String) throws -> URL {
        let name = input.trimmingCharacters(in:.whitespacesAndNewlines)
        guard !name.isEmpty, !name.hasPrefix("."), !name.hasSuffix("."),
              !name.contains("/"), !name.contains(":"),
              !name.unicodeScalars.contains(where:{CharacterSet.controlCharacters.contains($0)}),
              name.utf8.count <= 240
        else { throw ReadIssue("请输入有效的文件夹名称，不要使用路径、斜杠、冒号或首尾句点。") }
        try check()
        guard mkdirat(fd,name,0o777) == 0 else {
            if errno == EEXIST { throw ReadIssue("同一位置已有同名文件或文件夹。") }
            throw ReadIssue("无法创建文件夹。请检查原目录是否可写。")
        }
        return url.appendingPathComponent(name,isDirectory:true)
    }

    func publishNewFile(_ bytes:Data, name:String) throws -> URL {
        guard !name.isEmpty, !name.hasPrefix("."), !name.contains("/"), !name.contains("\0"),
              name.utf8.count <= 240 else { throw ReadIssue("文件名称无效。") }
        try check()
        let stage=".labarchive-new-"+UUID().uuidString
        let output=openat(fd,stage,O_WRONLY|O_CREAT|O_EXCL|O_NOFOLLOW|O_CLOEXEC,0o600)
        guard output>=0 else { throw ReadIssue("无法在原文件夹暂存新文件。") }
        defer { if ownsStage(stage,descriptor:output){_=unlinkat(fd,stage,0)};close(output) }
        try bytes.withUnsafeBytes { (buffer:UnsafeRawBufferPointer) in
            guard let start=buffer.baseAddress else{return}
            var offset=0
            while offset<buffer.count {
                let n=write(output,start.advanced(by:offset),buffer.count-offset)
                if n<0 && errno==EINTR { continue }
                guard n>0 else { throw ReadIssue("未能完整写入新文件。") }
                offset+=n
            }
        }
        guard fsync(output)==0 else { throw ReadIssue("新文件尚未同步到磁盘。") }
        try check()
        guard ownsStage(stage,descriptor:output) else{throw ReadIssue("新文件暂存已被替换，未发布。")}
        guard renameatx_np(fd,stage,fd,name,UInt32(RENAME_EXCL))==0 else {
            if errno==EEXIST { throw ReadIssue("这里已有「\(name)」。原文件未被覆盖。") }
            throw ReadIssue("无法保存新文件。")
        }
        return url.appendingPathComponent(name)
    }

    func ownsStage(_ stage:String,descriptor:Int32)->Bool{
        var original=stat(), named=stat()
        return fstat(descriptor,&original)==0 && fstatat(fd,stage,&named,AT_SYMLINK_NOFOLLOW)==0 &&
            named.st_dev==original.st_dev && named.st_ino==original.st_ino && named.st_mode & S_IFMT == S_IFREG
    }

    deinit { close(fd) }

    var directoryIdentity:ArchiveDirectoryID { ArchiveDirectoryID(dev:original.st_dev,inode:original.st_ino) }
    func check() throws { try Self.verify(url: url, root: root, original: original) }

    private static var stale: ReadIssue { ReadIssue("原文件夹已移动或被替换；没有写入替代目录，请刷新后再试。") }

    private static func verify(url: URL, root: URL, original: stat) throws {
        _ = try FolderArchive.validatedTarget(url, root: root)
        var current = stat()
        guard lstat(url.path, &current) == 0, (current.st_mode & S_IFMT) == S_IFDIR,
              current.st_dev == original.st_dev, current.st_ino == original.st_ino
        else { throw stale }
    }
}
