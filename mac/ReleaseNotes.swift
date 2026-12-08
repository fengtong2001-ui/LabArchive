import AppKit
import SwiftUI

// 更新公告：内容放在 mac/Resources/ReleaseNotes.md，按 `# 版本号` 分段。
// 每次发版只改这个文件，程序读到当前版本对应的那一段就在首次打开时弹出来。
enum ReleaseNotes {
    static var currentVersion:String {
        (Bundle.main.object(forInfoDictionaryKey:"CFBundleShortVersionString") as? String) ?? ""
    }
    static func parse(_ text:String, version:String) -> [String]? {
        var result:[String] = [], found = false
        for raw in text.components(separatedBy:.newlines) {
            let line = raw.trimmingCharacters(in:.whitespaces)
            if line.hasPrefix("# ") {
                if found { break }
                found = line.dropFirst(2).trimmingCharacters(in:.whitespaces) == version
                continue
            }
            if found && !line.isEmpty { result.append(line) }
        }
        return found && !result.isEmpty ? result : nil
    }
    static func section(for version:String) -> [String]? {
        guard let url = Bundle.main.url(forResource:"ReleaseNotes", withExtension:"md"),
              let text = try? String(contentsOf:url, encoding:.utf8) else {return nil}
        return parse(text, version:version)
    }
}

struct ReleaseNotesPayload: Identifiable {
    let version:String
    let lines:[String]
    var id:String { version }
}

struct ReleaseNotesSheet: View {
    let notes:ReleaseNotesPayload
    let acknowledge:()->Void
    var body:some View {
        VStack(alignment:.leading,spacing:16){
            HStack(spacing:11){
                Image(systemName:"sparkles").font(.system(size:17,weight:.medium)).foregroundStyle(LabPalette.accent)
                    .frame(width:34,height:34)
                    .background(LabPalette.accent.opacity(0.12),in:RoundedRectangle(cornerRadius:9))
                Text("实验档案 \(notes.version) 更新公告").font(.title3.bold())
            }
            ScrollView{
                ReleaseNoteList(lines:notes.lines).frame(maxWidth:.infinity,alignment:.leading)
            }.frame(maxHeight:340)
            HStack(spacing:10){
                Spacer()
                Button("知道了"){acknowledge()}.buttonStyle(.borderedProminent).tint(LabPalette.accent)
                    .keyboardShortcut(.defaultAction)
            }
        }
        .padding(23).frame(width:470)
        .tint(LabPalette.accent)
        .onDisappear{acknowledge()}
    }
}
struct ReleaseNoteList: View {
    let lines:[String]
    var body:some View {
        VStack(alignment:.leading,spacing:9){
            ForEach(Array(lines.enumerated()),id:\.offset){_,line in row(line)}
        }
    }
    @ViewBuilder private func row(_ line:String) -> some View {
        if line.hasPrefix("## ") {
            Text(String(line.dropFirst(3))).font(.headline).padding(.top,3)
        } else if line.hasPrefix("- ") {
            HStack(alignment:.top,spacing:9){
                Circle().fill(LabPalette.accent).frame(width:5,height:5).padding(.top,7)
                Text(String(line.dropFirst(2))).font(.callout).fixedSize(horizontal:false,vertical:true)
            }
        } else {
            Text(line).font(.callout).foregroundStyle(.secondary).fixedSize(horizontal:false,vertical:true)
        }
    }
}
