import Foundation
#if canImport(Darwin)
import Darwin
#else
import Glibc
#endif

/// A single launch binds a measurement to the exact file read by ImageJ.
/// Publication is intentionally separate from the ImageJ process and window title.
struct ImageJReceipt {
    let destination: ExperimentDestination
    private let sourceAtLaunch: EditAuxSourceStamp

    init(file: URL, root: URL) throws {
        let target=try FolderWriteTarget(file.deletingLastPathComponent(),root:root)
        try self.init(file:file,target:target)
    }
    init(file:URL,target:FolderWriteTarget)throws {
        try target.check()
        let initial=try EditAuxSourceStamp(file)
        destination=try ExperimentDestination(file:file,target:target)
        try destination.check()
        guard try EditAuxSourceStamp(file) == initial else {
            throw ReadIssue("启动时原图发生变化，未启动测量。请重新打开原图。")
        }
        sourceAtLaunch = initial
    }

    func publish(_ result: URL, confirmSpool: (() throws -> Void)? = nil) throws -> URL {
        guard result.pathExtension.lowercased() == "csv" else {
            throw ReadIssue("测量结果不是 CSV，未归档。")
        }
        guard (try? EditAuxSourceStamp(destination.file)) == sourceAtLaunch else {
            throw ReadIssue("原图已经移动、替换或修改，结果保留在临时位置，未写入实验目录。")
        }
        let placed = destination.put([result], fileName: { _ in
            Self.outputName(for: destination.file, payload: result)
        }) { fd in
            let h = FileHandle(fileDescriptor: fd, closeOnDealloc: false)
            guard let data = try h.read(upToCount: 65_537), data.count <= 65_536,
                  let text = String(data: data, encoding: .utf8),
                  !text.contains("\0"), text.last == "\n" else {
                throw ReadIssue("结果不是完整的 UTF-8 测量文件。")
            }
            try Self.verify(text: text, image: destination.file.lastPathComponent)
            try confirmSpool?()
            guard (try? EditAuxSourceStamp(destination.file)) == sourceAtLaunch else {
                throw ReadIssue("原图在归档期间发生变化，未保存结果。")
            }
        }
        guard let file = placed.files.first else {
            throw ReadIssue(placed.failed.first ?? "结果没有写入。")
        }
        return file
    }

    static func outputName(for image:URL,payload:URL)->String {
        let source=image.deletingPathExtension().lastPathComponent
            .trimmingCharacters(in:.whitespacesAndNewlines)
        let stem=ExperimentDestination.boundedStem(source,bytes:160)
        let key=payload.deletingPathExtension().lastPathComponent
        let token=String(key.dropFirst("measurement-".count))
        let safe=key.hasPrefix("measurement-") && !token.isEmpty && token.utf8.count<=45 &&
            token.utf8.allSatisfy{(48...57).contains($0) || $0==45}
        return (stem.isEmpty || stem.hasPrefix(".") ? "图像" : stem) + "-测量-" +
            (safe ? token : String(UUID().uuidString.prefix(12)))+".csv"
    }

    static func verify(text: String, image: String) throws {
        let rows = try ArchiveDelimited(
            source: ArchiveTextFile(value: text, encoding: .utf8, bom: Data()),
            separator: ","
        ).rows
        let header = ["Image","Scope","Channel","Slice","Frame","LengthUnit","Area","Mean","Min","Max","StdDev"]
        guard rows.count == 2, rows[0] == header, rows[1].count == header.count else {
            throw ReadIssue("测量 CSV 的表头或数据行不完整。")
        }
        let row = rows[1]
        guard row[0] == image, ["whole-plane", "area-roi"].contains(row[1]),
              row[2...4].allSatisfy({ (Int($0) ?? 0) > 0 }),
              !row[5].isEmpty,
              row[6...10].allSatisfy({ Double($0)?.isFinite == true }),
              let area=Double(row[6]), area>0,
              let mean=Double(row[7]), let lo=Double(row[8]), let hi=Double(row[9]), hi>=lo,
              Self.inMeasuredRange(mean, lo:lo, hi:hi),
              let sd=Double(row[10]), sd>=0 else {
            throw ReadIssue("测量结果与来源图像不一致，或包含无效数字。")
        }
    }
    private static func inMeasuredRange(_ value:Double,lo:Double,hi:Double)->Bool {
        // Account for independently rounded console values without allowing a visibly
        // impossible mean. Use differences, not expanded endpoints that could overflow.
        if value>=lo && value<=hi{return true}
        let magnitude=max(abs(lo),abs(hi),abs(value))
        let tolerance=magnitude*1e-9
        return value<lo ? lo-value<=tolerance : value-hi<=tolerance
    }
}

/// A private per-launch inbox. Partial or unknown files are never published.
final class ImageJResultSpool: @unchecked Sendable {
    let folder: URL
    private let receipt: ImageJReceipt
    private let identity: Identity
    private struct Identity: Equatable {
        let device: dev_t
        let inode: ino_t
        init(_ folder: URL) throws {
            var s = stat()
            guard lstat(folder.path,&s)==0, s.st_mode & S_IFMT == S_IFDIR,
                  s.st_uid==geteuid(),s.st_mode & 0o077 == 0 else {
                throw ReadIssue("测量暂存目录已丢失、被替换或不再私有。")
            }
            device=s.st_dev;inode=s.st_ino
        }
    }
    private let operation = NSLock()
    private var rejected = Set<String>()
    private var delivered = Set<String>()

    init(base: URL, receipt: ImageJReceipt) throws {
        self.receipt = receipt
        folder = base.appendingPathComponent("ImageJ-" + UUID().uuidString, isDirectory: true)
        try FileManager.default.createDirectory(
            at: folder, withIntermediateDirectories: false, attributes: [.posixPermissions: 0o700]
        )
        identity=try Identity(folder)
    }

    private func checkFolder() throws {
        guard try Identity(folder) == identity else {
            throw ReadIssue("测量暂存目录已被换成另一目录，未处理其中任何结果。")
        }
    }

    func removePublishedResult(_ entry:URL,expected:EditAuxSourceStamp)throws {
        try checkFolder()
        guard entry.deletingLastPathComponent().standardizedFileURL==folder.standardizedFileURL,
              entry.lastPathComponent.hasPrefix("measurement-"),entry.pathExtension=="csv",
              (try? EditAuxSourceStamp(entry))==expected else{
            throw ReadIssue("已归档的暂存项后来发生改变；不会删除新的文件。")
        }
        try FileManager.default.removeItem(at:entry)
    }

    /// Serialize drains and cleanup so overlapping refreshes cannot publish the same CSV twice.
    func drain(limit:Int=24) throws -> (files: [URL], pending: [String], more:Bool) {
        operation.lock();defer{operation.unlock()}
        let fm = FileManager.default
        try checkFolder()
        let names = try fm.contentsOfDirectory(atPath: folder.path).filter { name in
            name.hasPrefix("measurement-") && name.hasSuffix(".csv") &&
                !rejected.contains(name) && !delivered.contains(name)
        }.sorted()
        let count=max(1,min(limit,128))
        var placed: [URL] = [], pending: [String] = []
        for name in names.prefix(count) {
            let u = folder.appendingPathComponent(name)
            do {
                try checkFolder()
                let info = try u.resourceValues(forKeys: [.isRegularFileKey, .isSymbolicLinkKey, .fileSizeKey])
                guard info.isRegularFile == true, info.isSymbolicLink != true,
                      let size = info.fileSize, (1...65_536).contains(size) else {
                    throw ReadIssue("结果文件不是有效大小的普通文件。")
                }
                let before=try EditAuxSourceStamp(u)
                placed.append(try receipt.publish(u, confirmSpool: checkFolder))
                delivered.insert(name)
                do { try removePublishedResult(u,expected:before) }
                catch { pending.append(name + "：已归档，但无法清理暂存副本。") }
            } catch {
                rejected.insert(name)
                pending.append(name + "：" + error.localizedDescription)
            }
        }
        return (placed,pending,names.count>count)
    }

    /// Atomically remove only an empty session. A late measurement or partial file
    /// must be kept even if the owner process looked finished at the prior poll.
    func removeIfEmpty() throws {
        operation.lock();defer{operation.unlock()}
        try checkFolder()
        if rmdir(folder.path)==0 {return}
        if errno==ENOTEMPTY || errno==EEXIST {return}
        throw ReadIssue("暂存目录未清理；未删除其中任何测量。")
    }
}

enum ImageJLauncherChoice {
    static func bundledRuntime(in app: URL) -> (java: URL, jar: URL)? {
        let fm=FileManager.default
        let java=app.appendingPathComponent("jre/bin/java"), jar=app.appendingPathComponent("Contents/Java/ij.jar")
        guard fm.isExecutableFile(atPath:java.path),
              (try? jar.resourceValues(forKeys:[.isRegularFileKey]).isRegularFile) == true else{return nil}
        return (java,jar)
    }

    /// Prefer the installation that can actually route results, then fall back to native open.
    static func preferred(_ candidates:[URL])->URL? {
        candidates.first(where:{bundledRuntime(in:$0) != nil}) ?? candidates.first
    }
}

enum ImageJExitNotice {
    static func message(status:Int32,signal:Bool)->String? {
        guard status != 0 || signal else{return nil}
        let reason=signal ? "信号 \(status)":"退出码 \(status)"
        return "ImageJ 非正常退出（"+reason+"）；已经归档的结果保留。"
    }
}

/// Read-only view of unpublished outputs, including spools left across app restarts.
/// Discovery never implies permission to replay a measurement without its receipt.
struct ImageJRecoveryInventory {
    let csv: Int
    let partial: Int
    let sessions:[URL]

    static func read(_ base:URL) throws -> Self {
        let fm=FileManager.default
        var info=stat()
        if lstat(base.path,&info) != 0 {
            if errno==ENOENT {return Self(csv:0,partial:0,sessions:[])}
            throw ReadIssue("无法检查测量暂存目录。")
        }
        guard privateDirectory(info) else {throw ReadIssue("测量暂存目录不是私有文件夹，未打开。")}
        var csv=0, partial=0
        var sessions:[(URL,Date)]=[]
        for name in try fm.contentsOfDirectory(atPath:base.path) where name.hasPrefix("ImageJ-") {
            guard UUID(uuidString:String(name.dropFirst(7))) != nil else {continue}
            let session=base.appendingPathComponent(name,isDirectory:true)
            guard lstat(session.path,&info)==0,privateDirectory(info) else{continue}
            let prior=csv+partial
            let modified=(try? session.resourceValues(forKeys:[.contentModificationDateKey]).contentModificationDate) ?? .distantPast
            for item in (try? fm.contentsOfDirectory(atPath:session.path)) ?? [] where item.hasPrefix("measurement-") {
                guard lstat(session.appendingPathComponent(item).path,&info)==0,
                      (info.st_mode & S_IFMT)==S_IFREG, info.st_uid==geteuid()
                else{continue}
                if item.hasSuffix(".csv.part"){partial+=1}
                else if item.hasSuffix(".csv"){csv+=1}
            }
            if csv+partial>prior{sessions.append((session,modified))}
        }
        let latest=sessions.sorted{$0.1 == $1.1 ? $0.0.path<$1.0.path : $0.1>$1.1}.map(\.0)
        return Self(csv:csv,partial:partial,sessions:latest)
    }

    private static func privateDirectory(_ info:stat)->Bool {
        (info.st_mode & S_IFMT)==S_IFDIR && info.st_uid==geteuid() && (info.st_mode & 0o077)==0
    }
}
