import AppKit
import Foundation
import SwiftUI

enum ArchiveNewType: String, CaseIterable, Identifiable {
    case folder, excel, word, powerPoint, text, csv, markdown
    var id: Self { self }
    var label: String {
        switch self {
        case .folder:return "文件夹"
        case .excel:return "Excel 工作簿"
        case .word:return "Word 文档"
        case .powerPoint:return "PowerPoint 演示文稿"
        case .text:return "纯文本"
        case .csv:return "CSV 表格"
        case .markdown:return "Markdown 文档"
        }
    }
    var ext: String? {
        switch self {
        case .folder:return nil
        case .excel:return "xlsx"
        case .word:return "docx"
        case .powerPoint:return "pptx"
        case .text:return "txt"
        case .csv:return "csv"
        case .markdown:return "md"
        }
    }
    var symbol: String {
        switch self {
        case .folder:return "folder.badge.plus"
        case .excel:return "tablecells"
        case .csv:return "tablecells.badge.ellipsis"
        case .word:return "doc.richtext"
        case .powerPoint:return "rectangle.on.rectangle.angled"
        case .text:return "doc.text"
        case .markdown:return "text.document"
        }
    }
    var usesTemplate: Bool { self == .excel || self == .word || self == .powerPoint }
    func filename(_ input: String) throws -> String {
        let trimmed = input.trimmingCharacters(in:.whitespacesAndNewlines)
        guard !trimmed.isEmpty,!trimmed.hasPrefix("."),!trimmed.hasSuffix("."),
              !trimmed.contains("/"),!trimmed.contains(":"),
              !trimmed.unicodeScalars.contains(where:{CharacterSet.controlCharacters.contains($0)})
        else { throw ReadIssue("请输入名称，不要使用路径、斜杠、冒号，或在名称首尾加句点。") }
        let name: String
        if let ext {
            let typed = (trimmed as NSString).pathExtension.lowercased()
            if typed == ext {
                name=trimmed
            } else if Self.allCases.compactMap(\.ext).contains(typed) {
                throw ReadIssue("所输后缀与文件类型不符。请只输名称，或用 .\(ext)。")
            } else { name=trimmed+"."+ext }
        } else { name=trimmed }
        guard name.utf8.count <= 240 else { throw ReadIssue("名称过长，请缩短后再试。") }
        return name
    }
    func contents(resources:URL?) throws -> Data {
        if usesTemplate,let ext {
            guard let path=resources?.appendingPathComponent("OfficeTemplates",isDirectory:true).appendingPathComponent("Empty.\(ext)"),
                  FileManager.default.fileExists(atPath:path.path)
            else{throw ReadIssue("找不到内置的 \(label) 模板。请重新安装软件。")}
            let data=try Data(contentsOf:path,options:.mappedIfSafe)
            guard data.starts(with:[0x50,0x4b,0x03,0x04]) else{throw ReadIssue("内置模板损坏，未创建文件。")}
            return data
        }
        return Data()
    }
}
extension FolderArchive {
    static func create(_ type: ArchiveNewType, name: String, at target: URL, root: URL, resources: URL?=Bundle.main.resourceURL) throws -> URL {
        try FolderWriteTarget(target,root:root).create(type,name:name,resources:resources)
    }
}
extension FolderWriteTarget {
    func create(_ type:ArchiveNewType,name:String,resources:URL?=Bundle.main.resourceURL) throws -> URL {
        let filename=try type.filename(name)
        if type == .folder {return try addFolder(name:filename)}
        try check()
        return try publishNewFile(try type.contents(resources:resources), name:filename)
    }
}

struct ArchiveCreation: Identifiable {
    let id=UUID()
    let destination:FolderWriteTarget
    var target:URL {destination.url}
    var root:URL {destination.root}
    let type:ArchiveNewType
    init(target:URL,root:URL,type:ArchiveNewType) throws {
        destination=try FolderWriteTarget(target,root:root)
        self.type=type
    }
    init(target:FolderWriteTarget,type:ArchiveNewType) {
        destination=target; self.type=type
    }
    func create(_ kind:ArchiveNewType, name:String) throws -> URL {
        try destination.create(kind,name:name)
    }
    var displayPath:String {let rel=FolderArchive.relative(target,root);return rel.isEmpty ? root.lastPathComponent : root.lastPathComponent+" / "+rel}
}
struct ArchiveCreateSheet: View {
    let request:ArchiveCreation
    let dismiss:()->Void
    let onCreate:(ArchiveNewType,String)throws->Void
    @LabState private var type:ArchiveNewType
    @LabState private var name=""
    @LabState private var error=""
    @FocusState private var focusName:Bool
    init(_ request:ArchiveCreation,dismiss:@escaping ()->Void,onCreate:@escaping (ArchiveNewType,String)throws->Void){
        self.request=request;self.dismiss=dismiss;self.onCreate=onCreate
        _type=LabState(wrappedValue:request.type)
    }
    var body:some View {
        VStack(alignment:.leading,spacing:18){
            HStack(spacing:11){
                Image(systemName:type.symbol).font(.system(size:17,weight:.medium)).foregroundStyle(LabPalette.accent)
                    .frame(width:34,height:34)
                    .background(LabPalette.accent.opacity(0.12),in:RoundedRectangle(cornerRadius:9))
                VStack(alignment:.leading,spacing:2){
                    Text("新建").font(.title3.bold())
                    Text(type.label).font(.caption).foregroundStyle(.secondary)
                }
            }
            VStack(alignment:.leading,spacing:5){
                Text("保存到").font(.caption.weight(.semibold)).foregroundStyle(.secondary)
                Label(request.displayPath,systemImage:"folder").font(.callout)
                    .textSelection(.enabled).fixedSize(horizontal:false,vertical:true)
            }
            Divider()
            VStack(alignment:.leading,spacing:5){
                Text("类型").font(.caption.weight(.semibold)).foregroundStyle(.secondary)
                Picker("类型",selection:$type){
                    ForEach(ArchiveNewType.allCases){t in Label(t.label,systemImage:t.symbol).tag(t)}
                }.labelsHidden()
            }
            VStack(alignment:.leading,spacing:5){
                Text("名称").font(.caption.weight(.semibold)).foregroundStyle(.secondary)
                HStack(spacing:9){
                    TextField("输入名称",text:$name).textFieldStyle(.roundedBorder).focused($focusName).onSubmit{submit()}
                    if let ext=type.ext {Text("."+ext).font(.callout.monospaced()).foregroundStyle(.secondary)}
                }
            }
            if !error.isEmpty {
                Label(error,systemImage:"exclamationmark.triangle").font(.callout).foregroundStyle(.red)
                    .fixedSize(horizontal:false,vertical:true)
            }
            HStack(spacing:10){
                Spacer()
                Button("取消",action:dismiss).keyboardShortcut(.cancelAction)
                Button("创建"){submit()}.buttonStyle(.borderedProminent).tint(LabPalette.accent).keyboardShortcut(.defaultAction)
                    .disabled(name.trimmingCharacters(in:.whitespacesAndNewlines).isEmpty)
            }
        }.padding(24).frame(width:410)
            .tint(LabPalette.accent)
            .onAppear{focusName=true}
            .onChange(of:name){_ in error=""}
            .onChange(of:type){_ in error=""}
    }
    func submit(){
        guard !name.trimmingCharacters(in:.whitespacesAndNewlines).isEmpty else{return}
        do{try onCreate(type,name)}
        catch{self.error=error.localizedDescription;focusName=true}
    }
}
