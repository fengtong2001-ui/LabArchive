import AppKit
import SwiftUI

// 检查更新只读取 GitHub Releases 的公开信息：不下载、不替换应用。
// 发现新版本时弹出该版本的更新说明，「下载新版本」在浏览器里打开安装包，覆盖安装仍由用户完成。
enum UpdateChecker {
    static let repository = "fengtong2001-ui/LabArchive"
    static let interval: TimeInterval = 24 * 60 * 60

    struct Release: Decodable {
        struct Asset: Decodable {
            let name: String
            let browserDownloadUrl: URL
        }
        let tagName: String
        let body: String?
        let htmlUrl: URL
        let assets: [Asset]
    }

    static func fetchLatest() async throws -> Release {
        var request = URLRequest(url: URL(string: "https://api.github.com/repos/\(repository)/releases/latest")!)
        request.setValue("application/vnd.github+json", forHTTPHeaderField: "Accept")
        request.setValue("LabArchive/" + ReleaseNotes.currentVersion, forHTTPHeaderField: "User-Agent")
        request.timeoutInterval = 15
        let (data, response) = try await URLSession.shared.data(for: request)
        let status = (response as? HTTPURLResponse)?.statusCode ?? 0
        guard status == 200 else { throw UpdateError.http(status) }
        let decoder = JSONDecoder()
        decoder.keyDecodingStrategy = .convertFromSnakeCase
        return try decoder.decode(Release.self, from: data)
    }

    static func available(_ release: Release) -> AvailableUpdate? {
        let version = clean(release.tagName)
        guard isNewer(version, than: ReleaseNotes.currentVersion) else { return nil }
        let lines = (release.body ?? "").components(separatedBy: .newlines)
            .map { $0.trimmingCharacters(in: .whitespaces) }
            .filter { !$0.isEmpty }
        let zip = release.assets.first { $0.name.hasSuffix(".zip") }?.browserDownloadUrl
        return AvailableUpdate(version: version,
                               lines: lines.isEmpty ? ["这个版本没有写更新说明。"] : lines,
                               download: zip ?? release.htmlUrl)
    }

    static func clean(_ tag: String) -> String {
        tag.trimmingCharacters(in: CharacterSet(charactersIn: "vV "))
    }

    static func isNewer(_ remote: String, than local: String) -> Bool {
        let a = numbers(remote), b = numbers(local)
        for i in 0..<max(a.count, b.count) {
            let x = i < a.count ? a[i] : 0, y = i < b.count ? b[i] : 0
            if x != y { return x > y }
        }
        return false
    }

    private static func numbers(_ text: String) -> [Int] {
        clean(text).split(separator: ".").map { part in Int(part.prefix { $0.isNumber }) ?? 0 }
    }
}

enum UpdateError: LocalizedError {
    case http(Int)
    var errorDescription: String? {
        switch self {
        case .http(let code): return "GitHub 返回状态 \(code)，请稍后再试。"
        }
    }
}

struct AvailableUpdate: Identifiable {
    let version: String
    let lines: [String]
    let download: URL
    var id: String { version }
}

extension Notification.Name {
    static let checkForUpdates = Notification.Name("local.labarchive.checkForUpdates")
}

struct UpdateAvailableSheet: View {
    let update: AvailableUpdate
    let later: () -> Void
    var body: some View {
        VStack(alignment: .leading, spacing: 16) {
            HStack(spacing: 11) {
                Image(systemName: "arrow.down.circle").font(.system(size: 17, weight: .medium)).foregroundStyle(LabPalette.accent)
                    .frame(width: 34, height: 34)
                    .background(LabPalette.accent.opacity(0.12), in: RoundedRectangle(cornerRadius: 9))
                VStack(alignment: .leading, spacing: 2) {
                    Text("发现新版本 v\(update.version)").font(.title3.bold())
                    Text("当前版本 v\(ReleaseNotes.currentVersion)").font(.caption).foregroundStyle(.secondary)
                }
            }
            ScrollView {
                ReleaseNoteList(lines: update.lines).frame(maxWidth: .infinity, alignment: .leading)
            }.frame(maxHeight: 340)
            Text("下载后解压，把「实验档案」拖进「应用程序」文件夹覆盖旧版即可。")
                .font(.caption).foregroundStyle(.secondary).fixedSize(horizontal: false, vertical: true)
            HStack(spacing: 10) {
                Spacer()
                Button("稍后", action: later).keyboardShortcut(.cancelAction)
                Button("下载新版本") {
                    NSWorkspace.shared.open(update.download)
                    later()
                }.buttonStyle(.borderedProminent).tint(LabPalette.accent).keyboardShortcut(.defaultAction)
            }
        }
        .padding(23).frame(width: 470)
        .tint(LabPalette.accent)
    }
}
