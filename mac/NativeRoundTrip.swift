import Foundation
import AppKit
import SwiftUI
import Darwin
import UniformTypeIdentifiers

enum ArchiveNativeEditor: String {
    case wps = "WPS Office"
    static func supported(_ ext:String)->Self? {
        switch ext {
        case "docx","xlsx","pptx":return .wps
        default:return nil
        }
    }
    var url:URL? {
        switch self {
        case .wps:return NSWorkspace.shared.urlForApplication(withBundleIdentifier:"com.kingsoft.wpsoffice.mac") ??
            ["/Applications/wpsoffice.app","/Applications/WPS Office.app"].map {URL(fileURLWithPath:$0)}.first{Bundle(url:$0)?.bundleIdentifier?.hasPrefix("com.kingsoft") == true}
        }
    }
    var short:String{"WPS"}
}

private final class OfficeDocumentRoot:NSObject,XMLParserDelegate {
    private(set) var name:String?
    private(set) var namespace:String?
    private(set) var failed=false
    func parser(_ parser:XMLParser,didStartElement elementName:String,namespaceURI:String?,qualifiedName:String?,attributes attributeDict:[String:String]){
        if name==nil{name=elementName;namespace=namespaceURI}
    }
    func parser(_ parser:XMLParser,parseErrorOccurred parseError:Error){failed=true}
    static func matches(_ data:Data,_ name:String,_ namespaces:[String])->Bool {
        let structure=OfficeDocumentRoot()
        let parser=XMLParser(data:data)
        parser.shouldProcessNamespaces=true
        parser.shouldResolveExternalEntities=false
        parser.delegate=structure
        return parser.parse() && parser.parserError==nil && !structure.failed &&
            structure.name==name && structure.namespace.map{namespaces.contains($0)}==true
    }
}

struct NativeRoundTrip: Identifiable {
    let id:UUID
    let editor:ArchiveNativeEditor
    let source:URL
    let sourceDirectoryID:ArchiveDirectoryID
    let root:URL
    let draft:URL
    let expected:EditAuxSourceStamp
    private let startBytes:Data
    private let draftDirectoryID:ArchiveDirectoryID
    private static let cap=48*1024*1024
    private static let officeParts=["xlsx":"xl/workbook.xml","docx":"word/document.xml","pptx":"ppt/presentation.xml"]
    static var drafts:URL {
        FileManager.default.urls(for:.applicationSupportDirectory,in:.userDomainMask)[0]
            .appendingPathComponent("实验档案-原版工作副本",isDirectory:true)
    }
    private static func privateDirectory(_ u:URL,createIfMissing:Bool=true)throws {
        if createIfMissing && mkdir(u.path,0o700) != 0 && errno != EEXIST {throw ReadIssue("无法创建本机工作副本目录。")}
        var s=stat()
        guard lstat(u.path,&s)==0,s.st_mode & S_IFMT == S_IFDIR,s.st_uid==geteuid(),s.st_mode & 0o077 == 0
        else{throw ReadIssue("本机工作副本目录不是私有目录，已停止。")}
    }
    static func begin(_ file:URL,root:URL,in base:URL = Self.drafts)throws->Self {
        let target=try FolderWriteTarget(file.deletingLastPathComponent(),root:root)
        return try begin(file,origin:target,in:base)
    }
    static func begin(_ file:URL,origin:FolderWriteTarget,in base:URL = Self.drafts)throws->Self {
        guard file.deletingLastPathComponent().standardizedFileURL==origin.url else{
            throw ReadIssue("原文件不在选定实验目录。")
        }
        try origin.check()
        guard let editor=ArchiveNativeEditor.supported(file.pathExtension.lowercased()) else{throw ReadIssue("该格式没有安全回写入口。")}
        let stamp=try EditAuxSourceStamp(file)
        let data=try boundedBytes(file,max:cap)
        guard try EditAuxSourceStamp(file)==stamp else{throw ReadIssue("读取期间原文件已变化，请重试。")}
        try validate(data,ext:file.pathExtension.lowercased())
        try origin.check()
        try privateDirectory(base)
        let id=UUID(), dir=base.appendingPathComponent(id.uuidString,isDirectory:true)
        try privateDirectory(dir)
        let draftDirectoryID=try ArchiveDirectoryID(dir)
        let copy=dir.appendingPathComponent(file.lastPathComponent)
        do {
            try data.write(to:copy,options:.withoutOverwriting)
            try zipCheck(copy,ext:file.pathExtension.lowercased())
        }catch{
            try? FileManager.default.removeItem(at:copy)
            _=rmdir(dir.path)
            throw error
        }
        return Self(id:id,editor:editor,source:file,sourceDirectoryID:origin.directoryIdentity,root:origin.root,draft:copy,expected:stamp,startBytes:data,draftDirectoryID:draftDirectoryID)
    }
    private static func validate(_ data:Data,ext:String)throws {
        if let component=officeParts[ext] {
            let m=try WorkbookEditBook.members(data)
            guard m["[Content_Types].xml"] ?? 0 > 0,m[component] ?? 0 > 0,
                  !m.keys.contains(where:{$0.lowercased().contains("vbaproject") || $0.lowercased().contains("macrosheet") || $0.lowercased().hasPrefix("_xmlsignatures/")})
            else{throw ReadIssue("格式不符，或文档带宏/签名，不能回写。")}
        }else{throw ReadIssue("文件格式不受支持。")}
    }
    private func editedBytes()throws->Data {
        let directory=draft.deletingLastPathComponent()
        guard (try? ArchiveDirectoryID(directory))==draftDirectoryID else{
            throw ReadIssue("工作副本文件夹被移动或替换，未读取或写入档案。")
        }
        try Self.privateDirectory(directory,createIfMissing:false)
        let pre=try EditAuxSourceStamp(draft), bytes=try boundedBytes(draft,max:Self.cap)
        guard (try? ArchiveDirectoryID(directory))==draftDirectoryID,try EditAuxSourceStamp(draft)==pre else{throw ReadIssue("原软件还在写入工作副本。请保存并关闭该文档后再试。")}
        try Self.privateDirectory(directory,createIfMissing:false)
        guard startBytes != bytes else{throw ReadIssue("没有检测到已保存的改动。请先在原软件按 ⌘S。")}
        try Self.validate(bytes,ext:source.pathExtension.lowercased())
        return bytes
    }
    private static func zipCheck(_ u:URL,ext:String)throws {
        let p=Process();p.executableURL=URL(fileURLWithPath:"/usr/bin/unzip");p.arguments=["-tqq",u.path]
        p.standardInput=FileHandle.nullDevice;p.standardOutput=FileHandle.nullDevice;p.standardError=FileHandle.nullDevice
        try p.run();p.waitUntilExit()
        guard p.terminationStatus==0 else{throw ReadIssue("原软件保存的文档未通过完整性检查。")}
        let types=["xlsx":("workbook","spreadsheetml"),"docx":("document","wordprocessingml"),"pptx":("presentation","presentationml")]
        guard let (name,language)=types[ext],let component=officeParts[ext],
              let member=zipPart(u,component,max:10*1024*1024),
              let xml=String(data:member,encoding:.utf8),!xml.utf8.contains(0),
              !xml.contains("<!DOCTYPE"),!xml.contains("<!ENTITY"),
              OfficeDocumentRoot.matches(member,name,
                ["http://schemas.openxmlformats.org/"+language+"/2006/main","http://purl.oclc.org/ooxml/"+language+"/main"])
        else{throw ReadIssue("工作副本的主文档无效，不能另存或回写。原件未改动。")}
    }
    var sourceIsCurrent:Bool {
        (try? ArchiveDirectoryID(source.deletingLastPathComponent())) == sourceDirectoryID &&
            (try? FolderArchive.validatedTarget(source.deletingLastPathComponent(),root:root)) != nil &&
            (try? EditAuxSourceStamp(source))==expected
    }
    func saveOriginal()throws->URL {
        guard sourceIsCurrent else{throw ReadIssue("原件已移动或改变；草稿仍可另存。")}
        let data=try editedBytes()
        let result=try ArchiveOriginalSave.replace(source:source,root:root,expected:expected,write:{ staged in
            try data.write(to:staged,options:.withoutOverwriting)
        },verify:{ staged in
            try Self.zipCheck(staged,ext:source.pathExtension.lowercased())
        })
        return result.backup
    }
    func export(_ dest:URL)throws {
        let leaf=dest.lastPathComponent
        let parent=FolderArchive.canonical(dest.deletingLastPathComponent())
        let target=try FolderWriteTarget(parent,root:parent)
        try export(named:leaf,to:target)
    }
    func export(named leaf:String,to target:FolderWriteTarget)throws {
        let ext=source.pathExtension.lowercased()
        guard (leaf as NSString).pathExtension.lowercased()==ext else{throw ReadIssue("另存必须保留原格式的扩展名。")}
        try target.check()
        let data=try editedBytes()
        let dir=FileManager.default.temporaryDirectory
            .appendingPathComponent("LabArchive-native-export-"+UUID().uuidString,isDirectory:true)
        guard mkdir(dir.path,0o700)==0 else{throw ReadIssue("无法创建私有校验目录；副本未另存。")}
        defer{try? FileManager.default.removeItem(at:dir)}
        let tmp=dir.appendingPathComponent("candidate."+ext)
        try data.write(to:tmp,options:.withoutOverwriting)
        try Self.zipCheck(tmp,ext:ext)
        _=try target.publishNewFile(data,name:leaf)
    }
}

struct NativeRoundTripSheet:View {
    let session:NativeRoundTrip
    let close:()->Void
    let saved:(URL,URL?)->Void
    @LabState private var issue=""
    @LabState private var busy=false
    @LabState private var confirming=false
    @LabState private var opened=false
    @LabState private var sourceIsCurrent=true
    var body:some View {
        VStack(alignment:.leading,spacing:16){
            HStack(spacing:11){
                Image(systemName:"square.and.pencil").font(.system(size:17,weight:.medium)).foregroundStyle(LabPalette.accent)
                    .frame(width:34,height:34)
                    .background(LabPalette.accent.opacity(0.12),in:RoundedRectangle(cornerRadius:9))
                VStack(alignment:.leading,spacing:2){
                    Text("在 "+session.editor.short+" 中编辑工作副本").font(.title3.bold())
                    Text(session.source.lastPathComponent).font(.callout).foregroundStyle(.secondary).lineLimit(2).textSelection(.enabled)
                }
            }
            Text("在原软件里完成编辑，按 ⌘S 保存并关闭这份文档，再回到这里另存或回写。不选择回写，就不会改动原文件。")
                .font(.callout).foregroundStyle(.secondary).fixedSize(horizontal:false,vertical:true)
                .padding(11).frame(maxWidth:.infinity,alignment:.leading)
                .background(LabPalette.accent.opacity(0.08),in:RoundedRectangle(cornerRadius:8))
            HStack(spacing:10){Button("打开工作副本",action:open);Button("在访达显示工作副本"){NSWorkspace.shared.activateFileViewerSelecting([session.draft])}}
            if !sourceIsCurrent {Label("原件已移动或改变，草稿可另存。",systemImage:"exclamationmark.triangle").font(.callout).foregroundStyle(.orange)}
            if !issue.isEmpty {Label(issue,systemImage:"exclamationmark.triangle").font(.callout).foregroundStyle(.red).fixedSize(horizontal:false,vertical:true)}
            Divider()
            HStack(spacing:10){
                Button("保留副本并关闭",action:close).keyboardShortcut(.cancelAction).disabled(busy)
                Spacer()
                if busy{ProgressView().controlSize(.small)}
                Button("另存为新文件",action:export).disabled(busy)
                Button("回写原文件"){confirming=true}.buttonStyle(.borderedProminent).tint(LabPalette.accent).disabled(busy || !sourceIsCurrent)
            }
        }.padding(23).frame(width:530)
        .tint(LabPalette.accent)
        .onAppear{sourceIsCurrent=session.sourceIsCurrent;if !opened{opened=true;open()}}
        .onReceive(NotificationCenter.default.publisher(for:NSApplication.didBecomeActiveNotification)){_ in
            sourceIsCurrent=session.sourceIsCurrent
        }
        .interactiveDismissDisabled(busy)
        .alert("回写原文件？",isPresented:$confirming){
            Button("取消",role:.cancel){}
            Button("备份后回写"){perform(destination:nil)}
        }message:{Text("回写前会保留旧版。如果原文件被其他软件改过，将拒绝覆盖。")}
    }
    private func open(){
        guard let app=session.editor.url else{issue="这台电脑没找到 "+session.editor.rawValue;return}
        NSWorkspace.shared.open([session.draft],withApplicationAt:app,configuration:.init()){_, err in
            if let err{DispatchQueue.main.async{issue=err.localizedDescription}}
        }
    }
    private func export(){
        let panel=NSSavePanel()
        panel.title="另存为新文件";panel.nameFieldStringValue=session.source.deletingPathExtension().lastPathComponent+"-编辑版."+session.source.pathExtension
        panel.directoryURL=session.source.deletingLastPathComponent()
        if let ext=UTType(filenameExtension:session.source.pathExtension){panel.allowedContentTypes=[ext]}
        panel.begin{ response in
            guard response == .OK,let dest=panel.url else{return}
            do{
                let parent=FolderArchive.canonical(dest.deletingLastPathComponent())
                let target=try FolderWriteTarget(parent,root:parent)
                perform(destination:(dest,target))
            }catch{issue=error.localizedDescription}
        }
    }
    private func perform(destination:(url:URL,target:FolderWriteTarget)?){
        issue="";busy=true
        Task {
            let result=await Task.detached(priority:.userInitiated){Result<URL?,Error>{
                if let destination {try session.export(named:destination.url.lastPathComponent,to:destination.target);return nil}
                return try session.saveOriginal()
            }}.value
            busy=false
            switch result {
            case .success(let backup):saved(destination?.url ?? session.source,backup)
            case .failure(let error):issue=error.localizedDescription
            }
        }
    }
}

