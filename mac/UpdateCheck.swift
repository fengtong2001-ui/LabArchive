import AppKit
import SwiftUI

// 检查更新只读取公开的网页和仓库文件：不下载、不替换应用。
// 不用 GitHub API：匿名 API 请求每个 IP 每小时只有 60 次，共用网络很容易超限。
// 发现新版本时弹出该版本的更新说明，「下载新版本」在浏览器里打开安装包，覆盖安装仍由用户完成。
enum UpdateChecker {
    static let repository = "fengtong2001-ui/LabArchive"
    static let interval: TimeInterval = 24 * 60 * 60

    // 「最新版本」页面会跳转到最新 Release 的标签页，跳转后的地址里带着版本标签。
    static func check() async throws -> AvailableUpdate? {
        let tag = try await latestTag()
        let version = clean(tag)
        guard isNewer(version, than: ReleaseNotes.currentVersion) else { return nil }
        let lines = (try? await notes(tag: tag, version: version)) ?? []
        let zip = URL(string: "https://github.com/\(repository)/releases/download/\(tag)/LabArchive-\(version).zip")!
        return AvailableUpdate(version: version,
                               lines: lines.isEmpty ? ["这个版本没有写更新说明。"] : lines,
                               download: zip)
    }

    private static func latestTag() async throws -> String {
        var request = URLRequest(url: URL(string: "https://github.com/\(repository)/releases/latest")!)
        request.httpMethod = "HEAD"
        request.timeoutInterval = 15
        let (_, response) = try await URLSession.shared.data(for: request)
        let status = (response as? HTTPURLResponse)?.statusCode ?? 0
        guard status == 200, let url = response.url, url.pathComponents.dropLast().last == "tag",
              let tag = url.pathComponents.last else { throw UpdateError.http(status) }
        return tag
    }

    // 公告内容与应用内升级后弹出的是同一份：取该标签下 ReleaseNotes.md 里对应版本的段落。
    private static func notes(tag: String, version: String) async throws -> [String] {
        let url = URL(string: "https://raw.githubusercontent.com/\(repository)/\(tag)/mac/Resources/ReleaseNotes.md")!
        var request = URLRequest(url: url)
        request.timeoutInterval = 15
        let (data, response) = try await URLSession.shared.data(for: request)
        let status = (response as? HTTPURLResponse)?.statusCode ?? 0
        guard status == 200, let text = String(data: data, encoding: .utf8) else { throw UpdateError.http(status) }
        return ReleaseNotes.parse(text, version: version) ?? []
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

enum UpdateError: Error {
    case http(Int)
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
