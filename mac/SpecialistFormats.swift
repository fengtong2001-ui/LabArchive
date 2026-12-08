import Foundation
import AppKit
import SwiftUI
import Darwin

enum SpecialistApp:String {
    case prism="GraphPad Prism", illustrator="Adobe Illustrator", flow="FlowJo"
    static func forExtension(_ ext:String)->Self? {
        switch ext{
        case "prism","pzfx","pzf":return .prism
        case "ai","ait","eps","svg":return .illustrator
        case "wsp","jo","acs","fcs","wspt","lmd":return .flow
        default:return nil
        }
    }
    var url:URL? {
        let ws=NSWorkspace.shared
        let ids:[String], names:[String]
        switch self {
        case .prism:ids=["com.GraphPad.Prism"];names=["Prism","GraphPad Prism"]
        case .illustrator:ids=["com.adobe.illustrator"];names=["Adobe Illustrator"]
        case .flow:ids=["com.treestar.flowjo","com.flowjo.FlowJo","com.flowjo.FlowJo10","com.flowjo.mac"];names=["FlowJo"]
        }
        if let a=ids.compactMap({ws.urlForApplication(withBundleIdentifier:$0)}).first {return a}
        let fm=FileManager.default
        let roots=[URL(fileURLWithPath:"/Applications"),fm.homeDirectoryForCurrentUser.appendingPathComponent("Applications")]
        for r in roots {
            let visible=(try? fm.contentsOfDirectory(at:r,includingPropertiesForKeys:nil,options:[.skipsHiddenFiles])) ?? []
            var options=visible
            for dir in visible where names.contains(where:{dir.lastPathComponent.localizedCaseInsensitiveContains($0)}) && dir.pathExtension.lowercased() != "app" {
                options += (try? fm.contentsOfDirectory(at:dir,includingPropertiesForKeys:nil,options:[.skipsHiddenFiles])) ?? []
            }
            if let a=options.first(where:{u in
                u.pathExtension.lowercased()=="app" && names.contains(where:{
                    u.deletingPathExtension().lastPathComponent.localizedCaseInsensitiveContains($0)
                }) && Bundle(url:u)?.executableURL != nil
            }){return a}
        }
        return nil
    }
}
func boundedBytes(_ path:URL,max:Int)throws->Data{
    let fd=open(path.path,O_RDONLY|O_NOFOLLOW|O_NONBLOCK|O_CLOEXEC)
    guard fd>=0 else{throw ReadIssue("无法读取原文件；不读取符号链接。")}
    let handle=FileHandle(fileDescriptor:fd,closeOnDealloc:true)
    defer{try? handle.close()}
    let source=try EditAuxSourceStamp.descriptor(fd)
    guard max>=0,source.size>=0,UInt64(source.size)<=UInt64(max) else{throw ReadIssue("文件超过读取上限。")}
    var data=Data()
    let expected=Int(source.size)
    while data.count<expected {
        let remaining=expected-data.count
        guard let chunk=try handle.read(upToCount:min(65_536,remaining)),!chunk.isEmpty else{
            throw ReadIssue("文件在读取期间被截断，未采用部分数据。")
        }
        data.append(chunk)
    }
    guard (try handle.read(upToCount:1) ?? Data()).isEmpty,
          try EditAuxSourceStamp.descriptor(fd)==source,
          (try? EditAuxSourceStamp(path))==source else{
        throw ReadIssue("文件在读取期间变化或已移动，请重新打开。")
    }
    return data
}
func safeSpecialistXML(_ d:Data)throws->XMLDocument {
    guard let txt=String(data:d,encoding:.utf8),!txt.contains("\u{0}"),
          txt.range(of:"<!DOCTYPE",options:.caseInsensitive)==nil,txt.range(of:"<!ENTITY",options:.caseInsensitive)==nil
    else{throw ReadIssue("只读取无实体声明的 UTF-8 XML，不会加载外部内容。")}
    return try XMLDocument(data:d,options:[.nodeLoadExternalEntitiesNever,.nodePreserveAll])
}

struct PrismSheet:Identifiable {
    let id:String
    let name:String
    let cells:[String:String]
    let editRanges:[String:NSRange]
    var readOnly:Bool{editRanges.isEmpty}
    var table:[[String]] {
        let coordinates=cells.keys.compactMap(ArchiveGridAddress.parse)
        guard let r=coordinates.map(\.0).max(),let c=coordinates.map(\.1).max() else{return []}
        return (0...min(299,r)).map {i in (0...min(17,c)).map {j in cells[ArchiveGridAddress.column(j)+String(i+1)] ?? ""}}
    }
}

struct PrismBook {
    let sheets:[PrismSheet]
    let canWrite:Bool
    private let source:String
    private let bom:Data
    static func numeric(_ input:String)->Bool {
        input.range(of:#"^[+-]?(?:[0-9]+(?:\.[0-9]*)?|\.[0-9]+)(?:[eE][+-]?[0-9]+)?$"#,options:.regularExpression) != nil && Double(input)?.isFinite==true
    }
    static func load(_ url:URL)throws->Self{
        let raw=try boundedBytes(url,max:12_000_000)
        let mark=Data([239,187,191]),bom=raw.starts(with:mark) ? mark:Data()
        let bytes=raw.dropFirst(bom.count)
        guard let source=String(data:bytes,encoding:.utf8) else{throw ReadIssue("只支持 GraphPad 的 UTF-8 PZFX。")}
        let doc=try safeSpecialistXML(Data(bytes))
        guard let root=doc.rootElement(),root.localName=="GraphPadPrismFile" else{throw ReadIssue("不是 GraphPad Prism 的 PZFX 工作簿。")}
        func children(_ x:XMLElement,_ names:Set<String>)->[XMLElement]{
            (x.children ?? []).compactMap{$0 as? XMLElement}.filter{names.contains($0.localName ?? "")}
        }
        var elements:[XMLElement]=[],stack:[(XMLElement,Int)]=[(root,0)],hasScript=false,nodes=0
        while let (e,depth)=stack.popLast(){
            nodes+=1
            guard nodes<=200000,depth<80 else{throw ReadIssue("PZFX 结构过大。")}
            let name=(e.localName ?? "").lowercased()
            if name=="d"{elements.append(e)}
            if name.contains("script"){hasScript=true}
            stack += (e.children ?? []).compactMap{$0 as? XMLElement}.reversed().map{($0,depth+1)}
        }
        // PZFX is edited by replacing the text inside the original numeric <d> tags.
        // Every other byte, including opaque GraphPad analyses and graphs, stays intact.
        let rx=try NSRegularExpression(pattern:#"(?s)<!--.*?-->|<!\[CDATA\[.*?\]\]>|<\?.*?\?>|<(?:[\w.-]+:)?d(?=[\s/>])(?:[^"'>]|"[^"]*"|'[^']*')*?(?:/>|>(.*?)</(?:[\w.-]+:)?d\s*>)"#)
        let ns=source as NSString
        let markers=rx.matches(in:source,range:NSRange(location:0,length:ns.length)).filter{
            let token=ns.substring(with:NSRange(location:$0.range.location,length:min(2,$0.range.length)))
            return token != "<!" && token != "<?"
        }
        var locations:[ObjectIdentifier:NSRange]=[:]
        let matched=markers.count==elements.count
        if matched && !hasScript {
            for (e,m) in zip(elements,markers) {
                let rg=m.range(at:1)
                guard rg.location != NSNotFound,rg.length<=256,
                      e.attributes?.contains(where:{$0.localName=="Excluded" && ["1","true"].contains($0.stringValue?.lowercased() ?? "")}) != true
                else{continue}
                let inner=ns.substring(with:rg)
                let trimmed=inner.trimmingCharacters(in:.whitespacesAndNewlines)
                if ((trimmed.isEmpty || numeric(trimmed)) && trimmed==(e.stringValue ?? "").trimmingCharacters(in:.whitespacesAndNewlines)){
                    locations[ObjectIdentifier(e)]=rg
                }
            }
        }
        var tables:[PrismSheet]=[],seen=Set<String>()
        for t in children(root,["Table","HugeTable"]).prefix(100){
            guard let id=t.attribute(forName:"ID")?.stringValue,!id.isEmpty,seen.insert(id).inserted else{continue}
            let name=children(t,["Title"]).first?.stringValue ?? id
            let supported=["XY","OneWay","TwoWay"].contains(t.attribute(forName:"TableType")?.stringValue ?? "")
                && t.attribute(forName:"ExtTableType")==nil
            var cols=0,table:[String:String]=[:],keys:[String:NSRange]=[:]
            for column in children(t,["RowTitlesColumn","XColumn","YColumn","X2Column"]) {
                let kind=column.localName ?? ""
                let subs=children(column,["Subcolumn"])
                let writeColumn=supported && ["YColumn","XColumn"].contains(kind) && !(kind=="XColumn" && t.attribute(forName:"XFormat")?.stringValue != "numbers")
                let title=children(column,["Title"]).first?.stringValue ?? (kind=="RowTitlesColumn" ? "行标题":kind=="XColumn" ? "X":"Y")
                for (j,sub) in subs.enumerated() where cols<128 {
                    let letter=ArchiveGridAddress.column(cols)
                    cols+=1;table[letter+"1"]=title+(subs.count>1 ? " · "+String(j+1):"")
                    for (i,row) in children(sub,["d"]).prefix(4999).enumerated() {
                        let key=letter+String(i+2)
                        if let text=row.stringValue,!text.isEmpty{table[key]=text}
                        if writeColumn,let location=locations[ObjectIdentifier(row)]{keys[key]=location}
                    }
                }
            }
            if cols>0{tables.append(.init(id:id,name:name,cells:table,editRanges:keys))}
        }
        guard !tables.isEmpty else{throw ReadIssue("PZFX 内没有可预览的数据表。")}
        return Self(sheets:tables,canWrite:tables.contains{!$0.readOnly},source:source,bom:bom)
    }
    func validate(sheet id:String,edits:[String:String])throws {
        guard let sheet=sheets.first(where:{$0.id==id}),!sheet.readOnly else{throw ReadIssue("该 Prism 数据表只读。")}
        for (key,raw) in edits where (sheet.cells[key] ?? "") != raw {
            let s=raw.trimmingCharacters(in:.whitespacesAndNewlines)
            guard sheet.editRanges[key] != nil,s.utf8.count<=100,s.isEmpty || Self.numeric(s) else{
                throw ReadIssue("只改现有普通数值格或留空；表头、被排除单元格和表结构不改（\(key)）。")
            }
        }
    }
    func write(to url:URL,changes:[String:[String:String]])throws{
        let output=NSMutableString(string:source)
        var replacements:[(NSRange,String)]=[]
        for (id,edits) in changes where !edits.isEmpty {
            try validate(sheet:id,edits:edits)
            guard let sheet=sheets.first(where:{$0.id==id}) else{throw ReadIssue("找不到 Prism 数据表。")}
            for (key,raw) in edits where (sheet.cells[key] ?? "") != raw {
                if let rg=sheet.editRanges[key]{replacements.append((rg,raw.trimmingCharacters(in:.whitespacesAndNewlines)))}
            }
        }
        for (rg,value) in replacements.sorted(by:{$0.0.location>$1.0.location}) {output.replaceCharacters(in:rg,with:value)}
        guard url.pathExtension.lowercased()=="pzfx" else{throw ReadIssue("仅写出 PZFX。")}
        try (bom+Data((output as String).utf8)).write(to:url,options:.withoutOverwriting)
    }
}

struct AssaySummary {
    let heading:String
    let note:String
    let columns:[String]
    let rows:[[String]]
    static func fcs(_ url:URL)throws->Self {
        let h=try FileHandle(forReadingFrom:url);defer{try? h.close()}
        let size=try h.seekToEnd();try h.seek(toOffset:0)
        guard let d=try h.read(upToCount:58),d.count==58,
              let head=String(data:d,encoding:.ascii),["FCS2.0","FCS3.0","FCS3.1","FCS3.2"].contains(String(head.prefix(6)))
        else{throw ReadIssue("无法识别 FCS 文件头。")}
        let b=Array(head)
        guard let start=UInt64(String(b[10..<18]).trimmingCharacters(in:.whitespaces)),let end=UInt64(String(b[18..<26]).trimmingCharacters(in:.whitespaces)),
              start>=58,end>=start,end<size,end-start<2_000_000 else{throw ReadIssue("FCS TEXT 区段无效或过大。")}
        try h.seek(toOffset:start)
        guard let data=try h.read(upToCount:Int(end-start+1)),let delim=data.first,delim>0,delim<128 else{throw ReadIssue("FCS TEXT 分隔符无效。")}
        var tokens:[[UInt8]]=[],buffer:[UInt8]=[]
        let arr=Array(data);var i=1
        while i<arr.count {
            if arr[i]==delim {
                if i+1<arr.count,arr[i+1]==delim{buffer.append(delim);i+=2;continue}
                tokens.append(buffer);buffer=[]
            }else{buffer.append(arr[i])}
            i+=1
        }
        if !buffer.isEmpty{tokens.append(buffer)}
        guard tokens.count%2==0,tokens.count<=24000 else{throw ReadIssue("无法安全读取 FCS 关键词。")}
        var words:[String:String]=[:]
        for j in stride(from:0,to:tokens.count,by:2) {
            let key=String(decoding:tokens[j],as:UTF8.self).uppercased()
            if words[key]==nil{words[key]=String(decoding:tokens[j+1],as:UTF8.self)}
        }
        guard let total=words["$TOT"].flatMap(Int.init),total>=0,let par=words["$PAR"].flatMap(Int.init),par>0,par<=1024 else{throw ReadIssue("找不到有效的事件数或通道数。")}
        let table=(1...min(par,180)).map { c in [String(c),words["$P\(c)N"] ?? "未命名",words["$P\(c)S"] ?? "",words["$P\(c)R"] ?? ""] }
        return .init(heading:"\(head.prefix(6)) · \(total.formatted()) 个事件 · \(par) 个通道",
                     note:"仅读取第一数据集的采集元数据，不执行补偿、门控或改写事件。",columns:["通道","参数","标记","量程"],rows:table)
    }
    static func workspace(_ url:URL,root:URL?)throws->Self {
        let x=try safeSpecialistXML(boundedBytes(url,max:12_000_000))
        guard let base=x.rootElement(),base.localName=="Workspace" else{throw ReadIssue("无法识别 FlowJo 的 XML 工作区。")}
        var stack:[(XMLElement,Int)]=[(base,0)],data:[String]=[],count=0
        while let (e,dep)=stack.popLast(){
            count+=1
            guard dep<100,count<200000 else{throw ReadIssue("FlowJo 工作区结构过大。")}
            if ["Dataset","DataSet"].contains(e.localName ?? "") {
                for k in ["uri","URI","path"] {if let v=e.attribute(forName:k)?.stringValue,!v.isEmpty{data.append(v);break}}
            }
            stack += (e.children ?? []).compactMap{$0 as? XMLElement}.reversed().map{($0,dep+1)}
        }
        let parent=url.deletingLastPathComponent()
        let scope=root ?? parent
        let table=data.prefix(200).enumerated().map {(i,ref)->[String] in
            let resolved:URL?
            if let u=URL(string:ref),let scheme=u.scheme {resolved=scheme.lowercased()=="file" && (u.host?.isEmpty != false || u.host=="localhost") ? u:nil}
            else{resolved=URL(fileURLWithPath:ref.removingPercentEncoding ?? ref,relativeTo:parent).standardizedFileURL}
            let candidate=resolved?.standardizedFileURL
            let valid:Bool
            if let candidate,FolderArchive.inside(candidate,scope),FolderArchive.canonical(candidate)==candidate,
                let info=try? candidate.resourceValues(forKeys:[.isRegularFileKey,.isSymbolicLinkKey]) {valid=info.isRegularFile==true && info.isSymbolicLink != true}
            else{valid=false}
            let display=candidate?.lastPathComponent ?? ((ref.removingPercentEncoding ?? ref) as NSString).lastPathComponent
            return [String(i+1),String(display.prefix(150)),valid ? "档案内可找到":"未确认在档案内"]
        }
        return .init(heading:"\(data.count) 条样本引用",note:"WSP 本身不包含 FCS。迁移时请一并保留样本，必要时回 FlowJo 重新关联。不会访问远程或档案目录外的路径。",columns:["序号","样本文件","检查"],rows:table)
    }
}

struct AssayPane:View {
    let details:AssaySummary
    var body:some View{
        VStack(alignment:.leading,spacing:0){
            HStack(alignment:.top,spacing:10){
                Image(systemName:"list.bullet.rectangle").font(.system(size:15,weight:.medium)).foregroundStyle(LabPalette.accent)
                    .frame(width:28,height:28)
                    .background(LabPalette.accent.opacity(0.10),in:RoundedRectangle(cornerRadius:7))
                VStack(alignment:.leading,spacing:4){
                    Text(details.heading).font(.headline)
                    Text(details.note).font(.caption).foregroundStyle(.secondary).fixedSize(horizontal:false,vertical:true)
                }
            }.padding(.horizontal,14).padding(.vertical,11).frame(maxWidth:.infinity,alignment:.leading)
             .background(LabPalette.chrome)
            Divider()
            if !details.rows.isEmpty{TablePane(rows:[details.columns]+details.rows,firstHeader:true)}
            else{Spacer()}
        }.frame(maxHeight:.infinity,alignment:.top)
    }
}
