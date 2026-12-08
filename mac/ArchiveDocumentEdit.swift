import Foundation
import AppKit
import SwiftUI

struct ArchiveTextFile {
    let value:String
    let encoding:String.Encoding
    let bom:Data
    static func load(_ url:URL) throws -> ArchiveTextFile {
        let size = try url.resourceValues(forKeys:[.fileSizeKey]).fileSize ?? 0
        guard size <= 2_000_000 else{throw ReadIssue("文件大于 2 MB。为避免截断，请用默认应用编辑。")}
        let d=try Data(contentsOf:url)
        guard d.count<=2_000_000 else{throw ReadIssue("文件过大，请用默认应用编辑。")}
        let modes:[([UInt8],String.Encoding)]=[([239,187,191],.utf8),([255,254],.utf16LittleEndian),([254,255],.utf16BigEndian)]
        for (prefix,encoding) in modes where d.starts(with:prefix) {
            let body=d.dropFirst(prefix.count)
            guard let value=String(data:body,encoding:encoding), !value.utf8.contains(0),
                  value.data(using:encoding)==body else {
                throw ReadIssue("文件包含无效编码或二进制内容；未进入编辑模式。")
            }
            return .init(value:value,encoding:encoding,bom:Data(prefix))
        }
        if let s=String(data:d,encoding:.utf8),!s.utf8.contains(0){return .init(value:s,encoding:.utf8,bom:Data())}
        throw ReadIssue("只支持编辑 UTF-8 或带 BOM 的 UTF-16 文本；请用默认应用打开其它编码。")
    }
    func encoded(_ value:String) throws -> Data {
        guard !value.utf8.contains(0), let d=value.data(using:encoding), d.count+bom.count<=2_000_000 else{
            throw ReadIssue("保存内容包含空字符、超过 2 MB 或无法保留原编码。")
        }
        return bom+d
    }
}
struct ArchiveDelimited {
    let source:ArchiveTextFile
    let separator:Character
    let newline:String
    let trailing:Bool
    let rows:[[String]]
    private let rawRows:[[String]]
    private let terminators:[String]
    static func load(_ url:URL) throws -> ArchiveDelimited {
        let source=try ArchiveTextFile.load(url)
        let sep=separator(for:url.pathExtension,in:source.value)
        return try .init(source:source,separator:sep)
    }
    // A quoted header may contain the other separator or span physical lines.
    static func separator(for ext:String,in value:String)->Character {
        if ext.lowercased()=="tsv"{return "\t"}
        var quoted=false,comma=false,semicolon=false
        for c in value {
            if c=="\"" { quoted.toggle();continue }
            guard !quoted else{continue}
            if c.isNewline{break}
            if c=="," {comma=true}
            if c==";" {semicolon=true}
        }
        return semicolon && !comma ? ";" : ","
    }
    init(source:ArchiveTextFile, separator:Character) throws {
        self.source=source;self.separator=separator
        let chars=Array(source.value)
        var i=0, fieldStart=0, quoted=false, afterQuote=false, field=""
        var row:[String]=[], rawRow:[String]=[], table:[[String]]=[], rawTable:[[String]]=[], endings:[String]=[]
        func push(until end:Int){
            row.append(field);rawRow.append(String(chars[fieldStart..<end]))
            field="";afterQuote=false;fieldStart=end+1
        }
        func finish(until end:Int,ending:String) throws {
            push(until:end)
            guard row.count<=128 && table.count<5000 else {throw ReadIssue("表格超过可编辑上限（5,000 行或 128 列）；未改动原文件。")}
            table.append(row);rawTable.append(rawRow);endings.append(ending)
            row=[];rawRow=[]
        }
        while i<chars.count {
            let c=chars[i];i+=1
            if quoted {
                if c=="\"" {
                    if i<chars.count && chars[i]=="\"" {field.append(c);i+=1}
                    else {quoted=false;afterQuote=true}
                }else{field.append(c)}
            }else if c==separator {push(until:i-1);if row.count>128 {throw ReadIssue("表格超过 128 列。")}}
            else if c.isNewline{try finish(until:i-1,ending:String(c))}
            else if afterQuote{throw ReadIssue("发现不标准的引号。请用默认应用编辑，以免改坏原表。")}
            else if c=="\"" && field.isEmpty{quoted=true}
            else{field.append(c)}
        }
        guard !quoted else{throw ReadIssue("发现未闭合的引号，已停止编辑。")}
        if !field.isEmpty || !row.isEmpty || afterQuote{try finish(until:chars.count,ending:"")}
        rows=table;rawRows=rawTable;terminators=endings
        newline=endings.first{!$0.isEmpty} ?? "\n"
        trailing=endings.last.map{!$0.isEmpty} ?? false
    }
    var cells:[String:String] {
        var result:[String:String]=[:]
        for (i,row) in rows.enumerated(){for (j,value) in row.enumerated() where !value.isEmpty{result[ArchiveGridAddress.column(j)+String(i+1)]=value}}
        return result
    }
    func encoded(changes:[String:String]) throws -> Data {
        var next=rows
        for (key,value) in changes {
            guard let (r,c)=ArchiveGridAddress.parse(key),r<5000,c<128 else{throw ReadIssue("超出表格可编辑范围。")}
            while next.count<=r{next.append([])}
            while next[r].count<=c{next[r].append("")}
            next[r][c]=value
        }
        let joined=next.enumerated().map { r,row in
            let values=row.enumerated().map { c,s in
                let original=r<rows.count && c<rows[r].count ? rawRows[r][c] : nil
                if let original,rows[r][c]==s {return original}
                if original?.first=="\"" || s.contains(separator) || (separator==";" && s.contains(",")) || s.contains("\"") || s.contains(where:{$0.isNewline}){
                    return "\""+s.replacingOccurrences(of:"\"",with:"\"\"")+"\""
                }
                return s
            }.joined(separator:String(separator))
            let originalEnding=r<terminators.count ? terminators[r] : ""
            let ending = !originalEnding.isEmpty ? originalEnding : (r+1<next.count || trailing ? newline : "")
            // At EOF an unquoted empty record is indistinguishable from no record.
            return (values.isEmpty && ending.isEmpty ? "\"\"" : values)+ending
        }.joined()
        return try source.encoded(joined)
    }
}
enum ArchiveGridAddress {
    static func column(_ index:Int)->String {
        var n=index+1,out=""
        while n>0 {n-=1;out=String(UnicodeScalar(65+n%26)!)+out;n/=26}
        return out
    }
    static func parse(_ key:String)->(Int,Int)? {
        var column=0,number=0,part=0
        for x in key.utf8 {
            if x>=65&&x<=90&&part==0 {column=column*26+Int(x-64);if column>16384{return nil}}
            else if x>=48&&x<=57 {part=1;number=number*10+Int(x-48);if number>1048576{return nil}}
            else{return nil}
        }
        guard number>0,column>0 else{return nil}
        return (number-1,column-1)
    }
}

enum ArchiveEditable {
    case sheet(WorkbookEditBook), prism(PrismBook), delimited(ArchiveDelimited), text(ArchiveTextFile)
    static let extensions:Set<String>=["xlsx","pzfx","csv","tsv","txt","md","log"]
    static func load(_ url:URL)throws->ArchiveEditable {
        switch url.pathExtension.lowercased(){
        case "xlsx":return .sheet(try WorkbookEditBook.load(url))
        case "pzfx":return .prism(try PrismBook.load(url))
        case "csv","tsv":return .delimited(try ArchiveDelimited.load(url))
        case "txt","md","log":return .text(try ArchiveTextFile.load(url))
        default:throw ReadIssue("此格式仅支持预览。请用对应的编辑器打开。")
        }
    }
    func writeEdited(to url:URL, edits:[String:[String:String]], formats:[String:[String:SheetStyleChange]], text:String)throws{
        switch self{
        case .sheet(let b):try b.saveCopy(to:url,changes:edits,formats:formats)
        case .prism(let b):try b.write(to:url,changes:edits)
        case .delimited(let d):try d.encoded(changes:edits[""] ?? [:]).write(to:url,options:.withoutOverwriting)
        case .text(let t):try t.encoded(text).write(to:url,options:.withoutOverwriting)
        }
    }
}
struct ArchiveInlineEditor:View {
    let entry:Entry
    let root:URL
    let initialTarget:FolderWriteTarget
    let close:()->Void
    let saved:(URL)->Void
    let originalSaved:()->Void
    @LabState private var doc:ArchiveEditable?=nil
    @LabState private var stamp:EditAuxSourceStamp?=nil
    @LabState private var sheet=""
    @LabState private var selection="A1"
    @LabState private var draft=""
    @LabState private var localChanges:[String:[String:String]]=[:]
    @LabState private var textValue=""
    @LabState private var failure=""
    @LabState private var status=""
    @LabState private var loading=true
    @LabState private var saving=false
    @LabState private var confirmClose=false
    @LabState private var askSave=false
    @LabState private var confirmOverwrite=false
    @LabState private var originalError=""
    @LabState private var lastBackup:URL?=nil
    @LabState private var backupLocation:URL?=nil
    @LabState private var copyName=""
    @LabState private var copyTarget:FolderWriteTarget?=nil
    @LabState private var saveError=""
    @LabState private var bridge=GridBridge()
    @LabState private var address="A1"
    @LabState private var span="A1"
    @LabState private var selectionStats=""
    @LabState private var looking=false
    @LabState private var filterOpen=false
    @LabState private var filterQuery=""
    @LabState private var filterColumn=0
    @LabState private var filtered:[Int]?=nil
    @LabState private var sortPrompt=false
    @LabState private var descending=false
    @LabState private var query=""
    @LabState private var lastSearch=""
    @LabState private var styles:[String:[String:SheetStyleChange]]=[:]
    @LabState private var undoStack:[GridVersion]=[]
    @LabState private var redoStack:[GridVersion]=[]
    @FocusState private var nameFocus:Bool
    @FocusState private var searchFocus:Bool

    struct GridVersion {
        let sheet:String
        let edits:[String:String]
        let styles:[String:SheetStyleChange]
    }
    var styleEditing:Bool {if case .sheet(let b)=doc{return canWrite && filtered==nil && b.hasStyleEditing};return false}
    var xlsx:Bool {if case .sheet=doc{return true};return false}
    var prism:Bool {if case .prism=doc{return true};return false}
    var tabList:[(String,String)] {
        if case .sheet(let b)=doc{return b.sheets.map{($0.id,$0.name)}}
        if case .prism(let b)=doc{return b.sheets.map{($0.id,$0.name)}}
        return []
    }
    var canWrite:Bool {
        switch doc {
        case .sheet(let book):return book.sheets.first{$0.id==sheet}?.readOnly != true
        case .prism(let book):return book.sheets.first{$0.id==sheet}?.readOnly == false
        case .delimited,.text:return true
        default:return false
        }
    }
    var editingText:Bool {if case .text=doc{return true};return false}
    var baseCells:[String:String] {
        switch doc {
        case .sheet(let book):return book.sheets.first{$0.id==sheet}?.cells ?? [:]
        case .prism(let book):return book.sheets.first{$0.id==sheet}?.cells ?? [:]
        case .delimited(let file):return file.cells
        default:return [:]
        }
    }
    var cells:[String:String]{baseCells.merging(localChanges[sheet] ?? [:]){_,val in val}}
    var sheetName:String {if case .sheet(let b)=doc{return b.sheets.first{$0.id==sheet}?.name ?? ""};return ""}
    var referencedTables:[String:[String:String]] {
        guard case .sheet(let b)=doc else{return [:]}
        return b.sheets.reduce(into:[:]){tables,s in
            if s.id != sheet {tables[s.name.uppercased()]=s.cells.merging(localChanges[s.id] ?? [:]){_,value in value}}
        }
    }
    var edited:Bool {
        if case .text(let t)=doc{return textValue != t.value}
        return localChanges.values.contains{!$0.isEmpty} || styles.values.contains{!$0.isEmpty} || draft != (cells[selection] ?? "")
    }
    var body:some View {
        VStack(alignment:.leading,spacing:0){
            HStack(spacing:10){
                Button{requestClose()}label:{Label("返回预览",systemImage:"chevron.left")}.disabled(saving)
                Divider().frame(height:18)
                Image(systemName:editingText ? "doc.text":"tablecells").font(.system(size:15,weight:.medium)).foregroundStyle(accent)
                    .frame(width:28,height:28)
                    .background(accent.opacity(0.14),in:RoundedRectangle(cornerRadius:7))
                Text(entry.title).font(.headline).lineLimit(1)
                if edited{Circle().fill(accent).frame(width:6,height:6).accessibilityLabel("有未保存的修改")}
                Spacer(minLength:10)
                if prism,let app=SpecialistApp.prism.url {
                    Button("在 Prism 中打开"){NSWorkspace.shared.open([entry.url],withApplicationAt:app,configuration:.init())}
                        .help("打开磁盘已保存的版本；未保存的修改不会传过去")
                }else{
                    Button("用默认应用编辑"){NSWorkspace.shared.open(entry.url)}.help("打开原始文件")
                }
                if lastBackup != nil || backupLocation != nil {
                    Button("查看备份"){
                        if let lastBackup,FolderArchive.exists(lastBackup){NSWorkspace.shared.activateFileViewerSelecting([lastBackup])}
                        else if let backupLocation {NSWorkspace.shared.open(backupLocation)}
                    }.help("在访达查看原文件的保存前版本")
                }
                Button("另存副本"){finishAndSave()}.keyboardShortcut("s",modifiers:[.command,.shift])
                    .disabled(loading||saving||doc==nil || (!edited && editingText))
                Button(saving ? "正在保存…":"保存到原文件"){beginOriginalSave()}.buttonStyle(.borderedProminent).tint(accent)
                    .keyboardShortcut("s",modifiers:.command)
                    .disabled(loading||saving||doc==nil||stamp==nil||(!edited && editingText))
                    .help("先备份当前原文件，再替换；⌘S")
            }.buttonStyle(.bordered)
             .padding(.horizontal,14).padding(.vertical,9)
             .background(accent.opacity(0.07))
             .overlay(alignment:.bottom){Rectangle().fill(accent).frame(height:2)}
            if loading{ProgressView("正在载入编辑视图…").frame(maxWidth:.infinity,maxHeight:.infinity)}
            else if doc==nil{
                EmptyPanel(icon:"exclamationmark.triangle",title:"无法安全编辑这个文件",detail:failure)
            }
            else if editingText{
                TextEditor(text:$textValue)
                    .font(.system(.body,design:.monospaced)).padding(10).accessibilityLabel("文件正文")
                    .background(Color(nsColor:.textBackgroundColor))
            } else {
                ribbon
                if looking { findBar }
                if filterOpen { filterBar }
                if case .sheet(let book)=doc,let selected=book.sheets.first(where:{$0.id==sheet}),!selected.warnings.isEmpty{
                    Label(selected.warnings.joined(separator:"；"),systemImage:"exclamationmark.triangle")
                        .font(.caption).foregroundStyle(.orange)
                        .padding(.horizontal,12).padding(.vertical,5).frame(maxWidth:.infinity,alignment:.leading)
                        .background(Color.orange.opacity(0.08))
                }
                if prism {
                    Label(canWrite ? "只改现有数据格；原图和分析设置保留，在 Prism 打开后更新。":"这张 Prism 表只读；可在原应用打开。",systemImage:"info.circle")
                        .font(.caption).foregroundStyle(.secondary)
                        .padding(.horizontal,12).padding(.vertical,5).frame(maxWidth:.infinity,alignment:.leading)
                }
                formulaBar
                NativeSheetGrid(bridge:bridge,id:sheet,values:cells,workbook:xlsx,sheetName:sheetName,tables:referencedTables,writable:canWrite,filteredRows:filtered,
                    readFormat:{key in CellLook(look: lookFor(key),overlay: styles[sheet]?[key])},
                    selected:{key,newSpan,stats in
                        selection=key;span=newSpan;address=newSpan;draft=cells[key] ?? "";selectionStats=stats
                    },
                    flush:{applyDraft()},validate:{validateEdits($0)},cellWritable:{key in
                        if case .prism(let b)=doc {return b.sheets.first{$0.id==sheet}?.editRanges[key] != nil};return true
                    },edit:{updateCells($0)},onCommand:{perform($0)},onMessage:{status=$0})
                sheetTabs
            }
            if !status.isEmpty {
                HStack(spacing:7){
                    Image(systemName:"info.circle").font(.caption).foregroundStyle(.secondary)
                    Text(status).font(.caption).foregroundStyle(.secondary).lineLimit(2)
                    Spacer(minLength:0)
                }.padding(.horizontal,12).padding(.vertical,7)
                 .background(LabPalette.chrome)
                 .overlay(alignment:.top){Rectangle().fill(LabPalette.hairline).frame(height:1)}
            }
        }
        .disabled(saving)
        .tint(accent)
        .task(id:entry.url){await load()}
        .alert("丢弃未保存的编辑？",isPresented:$confirmClose){
            Button("继续编辑",role:.cancel){}
            Button("丢弃草稿",role:.destructive,action:close)
        }message:{Text("原文件不会受影响。")}
        .alert(descending ? "按活动列降序排列？":"按活动列升序排列？",isPresented:$sortPrompt) {
            Button("取消",role:.cancel){}
            Button("排序"){sortSelection()}
        } message:{Text("只重排选区内每行的内容。请先选中需要一起移动的所有列，不要选标题行。单元格格式仍留在原位置。")}
        .sheet(isPresented:$confirmOverwrite){
            VStack(alignment:.leading,spacing:16){
                HStack(spacing:11){
                    Image(systemName:"arrow.down.doc.fill").font(.system(size:17,weight:.medium)).foregroundStyle(accent)
                        .frame(width:34,height:34)
                        .background(accent.opacity(0.12),in:RoundedRectangle(cornerRadius:9))
                    Text("保存到原文件？").font(.title3.bold())
                }
                Label(entry.title,systemImage:"doc.text").font(.callout).lineLimit(2)
                    .padding(10).frame(maxWidth:.infinity,alignment:.leading)
                    .background(LabPalette.accent.opacity(0.08),in:RoundedRectangle(cornerRadius:8))
                Text("会把这次修改写回原文件。保存前的版本会单独备份，可从「查看备份」在访达中找到。")
                    .foregroundStyle(.secondary).fixedSize(horizontal:false,vertical:true)
                HStack(spacing:10){
                    Spacer()
                    Button("取消"){confirmOverwrite=false}.keyboardShortcut(.cancelAction)
                    Button("确认保存"){confirmOverwrite=false;saveOriginal()}.buttonStyle(.borderedProminent).tint(accent)
                }
            }.padding(23).frame(width:420)
        }
        .alert("没有覆盖原文件",isPresented:Binding(get:{!originalError.isEmpty},set:{if !$0 {originalError=""}})){
            Button("继续编辑",role:.cancel){originalError=""}
            Button("另存副本"){originalError="";DispatchQueue.main.async{beginSave()}}
        }message:{Text(originalError)}
        .sheet(isPresented:$askSave){
            VStack(alignment:.leading,spacing:16){
                HStack(spacing:11){
                    Image(systemName:"doc.badge.plus").font(.system(size:17,weight:.medium)).foregroundStyle(accent)
                        .frame(width:34,height:34)
                        .background(accent.opacity(0.12),in:RoundedRectangle(cornerRadius:9))
                    VStack(alignment:.leading,spacing:2){
                        Text("另存编辑副本").font(.title3.bold())
                        Text(entry.url.deletingLastPathComponent().lastPathComponent).font(.caption).foregroundStyle(.secondary)
                    }
                }
                VStack(alignment:.leading,spacing:5){
                    Text("副本名称").font(.caption.weight(.semibold)).foregroundStyle(.secondary)
                    HStack(spacing:9){
                        TextField("副本名称",text:$copyName).textFieldStyle(.roundedBorder)
                        Text("."+entry.ext).font(.callout.monospaced()).foregroundStyle(.secondary)
                    }
                }
                if !saveError.isEmpty{
                    Label(saveError,systemImage:"exclamationmark.triangle").font(.callout).foregroundStyle(.red)
                        .fixedSize(horizontal:false,vertical:true)
                }
                HStack(spacing:10){
                    Spacer()
                    Button("取消"){askSave=false}.disabled(saving)
                    Button(saving ? "正在保存…":"保存副本"){saveCopy()}.keyboardShortcut(.defaultAction).buttonStyle(.borderedProminent).tint(accent).disabled(saving)
                }
            }.padding(21).frame(width:420)
        }
    }
    var accent:Color{LabPalette.accent}
    func lookFor(_ key:String)->SheetLook{
        if case .sheet(let b)=doc{return b.look(sheet,key)}
        return .init()
    }
    var ribbon:some View {
        HStack(spacing:10){
            Group{
                Button{tool(.undo)}label:{Image(systemName:"arrow.uturn.backward")}.help("撤销 ⌘Z").disabled(!canWrite || undoStack.isEmpty)
                Button{tool(.redo)}label:{Image(systemName:"arrow.uturn.forward")}.help("重做 ⇧⌘Z").disabled(!canWrite || redoStack.isEmpty)
            }
            Divider().frame(height:23)
            Group {
                Button{tool(.cut)}label:{Image(systemName:"scissors")}.help("剪切 ⌘X").disabled(!canWrite)
                Button{tool(.copy)}label:{Image(systemName:"doc.on.doc")}.help("复制 ⌘C")
                Button{tool(.paste)}label:{Image(systemName:"clipboard")}.help("粘贴 ⌘V").disabled(!canWrite)
            }
            Divider().frame(height:23)
            if xlsx {
                Button{tool(.bold)}label:{Image(systemName:"bold")}.help("加粗 ⌘B").disabled(!styleEditing)
                    .foregroundStyle(CellLook(look:lookFor(selection),overlay:styles[sheet]?[selection]).bold ? accent:Color.primary)
                Menu {
                    ForEach([("浅黄","FFFFF2CC"),("浅绿","FFE2F0D9"),("浅蓝","FFDDEBF7"),("浅粉","FFFCE4D6"),("白色","FFFFFFFF")],id:\.0){choice in
                        Button(choice.0){format(SheetStyleChange(fill:choice.1))}
                    }
                }label:{Label("底色",systemImage:"paintbrush.pointed")}.fixedSize().disabled(!styleEditing)
                Menu {
                    ForEach(SheetNumber.allCases,id:\.self){n in Button(n.title){format(SheetStyleChange(number:n))}}
                }label:{Label("数字格式",systemImage:"number")}.fixedSize().disabled(!styleEditing)
                Divider().frame(height:23)
            }
            Menu {
                Button("向下填充 ⌘D"){tool(.fillDown)}
                Button("向右填充 ⌘R"){tool(.fillRight)}
                Divider()
                Button("按活动列升序…"){descending=false;sortPrompt=true}.disabled(prism)
                Button("按活动列降序…"){descending=true;sortPrompt=true}.disabled(prism)
                Divider()
                Button("筛选活动列…"){openFilter()}
                Button("清除内容"){tool(.clear)}
            }label:{Label("数据",systemImage:"arrow.up.arrow.down")}.fixedSize().disabled(!canWrite || filtered != nil)
            Button{tool(.find)}label:{Label("查找",systemImage:"magnifyingglass")}.help("查找 ⌘F")
            Spacer(minLength:4)
            Text(xlsx ? (canWrite ? "XLSX 工作簿":"只读工作表"):prism ? "Prism 数据表":"纯文本表格")
                .font(.caption.weight(.medium)).foregroundStyle(.secondary)
                .padding(.horizontal,9).padding(.vertical,3)
                .background(LabPalette.accent.opacity(0.10),in:Capsule())
        }.buttonStyle(.bordered).controlSize(.small).padding(.horizontal,12).frame(height:40)
            .background(LabPalette.chrome)
            .overlay(alignment:.bottom){Rectangle().fill(LabPalette.hairline).frame(height:1)}
    }
    var formulaBar:some View {
        HStack(spacing:10){
            TextField("名称框",text:$address).textFieldStyle(.roundedBorder).frame(width:100)
                .accessibilityLabel("名称框").focused($nameFocus)
                .onSubmit{navigate(address)}
                .help("输入 A1 或 A1:D20 并按回车")
            Divider().frame(height:20)
            Text("ƒx").font(.system(size:13,weight:.semibold)).foregroundStyle(accent)
                .frame(width:26,height:20)
                .background(accent.opacity(0.12),in:RoundedRectangle(cornerRadius:5))
                .accessibilityLabel("公式")
            FormulaBarField(bridge:bridge,text:$draft,active:canWrite && filtered==nil && selectionCanWrite){r,c in
                guard applyDraft() else{return}
                bridge.grid?.resetPointPick()
                bridge.refreshFocus()
                bridge.grid?.move(r,c,false)
            }.frame(height:23)
        }.padding(.horizontal,12).padding(.vertical,6)
         .background(LabPalette.chrome)
         .overlay(alignment:.bottom){Rectangle().fill(LabPalette.hairline).frame(height:1)}
    }
    var sheetTabs:some View {
        HStack(spacing:8){
            if !tabList.isEmpty {
                Image(systemName:"rectangle.split.3x1").font(.caption).foregroundStyle(.secondary)
                ScrollView(.horizontal,showsIndicators:false) {
                    HStack(spacing:3){
                        ForEach(tabList,id:\.0){s in
                            Button{chooseSheet(s.0)}label:{
                                Text(s.1).lineLimit(1).fontWeight(sheet==s.0 ? .semibold:.regular)
                                    .padding(.horizontal,11).padding(.vertical,5)
                                    .background(sheet==s.0 ? accent.opacity(0.14):Color.clear,in:RoundedRectangle(cornerRadius:6))
                                    .foregroundStyle(sheet==s.0 ? accent:Color.primary)
                            }.buttonStyle(.plain).accessibilityAddTraits(sheet==s.0 ? .isSelected:[])
                        }
                    }
                }
            } else {Text(entry.ext.uppercased()).font(.caption.weight(.medium))}
            Spacer(minLength:3)
            Text(selectionStats).monospacedDigit().font(.caption).foregroundStyle(.secondary).lineLimit(1)
        }.padding(.horizontal,12).frame(height:32).background(LabPalette.chrome)
         .overlay(alignment:.top){Rectangle().fill(LabPalette.hairline).frame(height:1)}
    }
    var findBar:some View {
        HStack(spacing:8){
            Image(systemName:"magnifyingglass").font(.caption).foregroundStyle(accent)
            TextField("查找当前表中的文字、数字或公式",text:$query).textFieldStyle(.roundedBorder).focused($searchFocus)
                .onSubmit{findNext(NSEvent.modifierFlags.contains(.shift) ? -1:1)}
            Button("上一个"){findNext(-1)}
            Button("下一个"){findNext(1)}
            Button{looking=false;bridge.refreshFocus()}label:{Image(systemName:"xmark")}.accessibilityLabel("关闭查找")
        }.buttonStyle(.bordered).controlSize(.small)
         .padding(.horizontal,12).padding(.vertical,6).background(LabPalette.chrome)
         .overlay(alignment:.bottom){Rectangle().fill(LabPalette.hairline).frame(height:1)}
    }
    var filterBar:some View {
        HStack(spacing:9) {
            Label("筛选 "+ArchiveGridAddress.column(filterColumn)+" 列",systemImage:"line.3.horizontal.decrease.circle").font(.callout).foregroundStyle(accent)
            TextField("包含的文字或数字（第 1 行作为表头）",text:$filterQuery)
                .textFieldStyle(.roundedBorder).onSubmit{applyFilter()}
            Button("应用"){applyFilter()}
            if let filtered {Text("\(max(0,filtered.count-1)) 条结果 · 筛选时只读").font(.caption).foregroundStyle(.secondary)}
            Button("清除筛选"){filterOpen=false;filtered=nil;selection="A1";span="A1";address="A1";draft=cells["A1"] ?? "";selectionStats="";bridge.refreshFocus()}
        }.buttonStyle(.bordered).controlSize(.small)
         .padding(.horizontal,12).padding(.vertical,6).background(LabPalette.chrome)
         .overlay(alignment:.bottom){Rectangle().fill(LabPalette.hairline).frame(height:1)}
    }
    func openFilter(){
        guard bridge.grid?.commitInput() != false,applyDraft() else{return}
        filterColumn=GridPoint(selection)?.c ?? 0;filterQuery="";filterOpen=true
    }
    func applyFilter(){
        let q=filterQuery.trimmingCharacters(in:.whitespacesAndNewlines)
        guard !q.isEmpty else {filtered=nil;selection="A1";span="A1";address="A1";draft=cells["A1"] ?? "";selectionStats="";return}
        let current=cells,grid=bridge.grid
        filtered=[0]+current.keys.compactMap{key -> Int? in
            guard let p=GridPoint(key),p.r>0,p.c==filterColumn else{return nil}
            let v=grid?.display(key) ?? current[key] ?? ""
            return v.localizedCaseInsensitiveContains(q) ? p.r:nil
        }.sorted()
        let pos=GridPoint(r:0,c:filterColumn).key
        selection=pos;span=pos;address=pos;draft=current[pos] ?? "";selectionStats=""
    }
    func navigate(_ target:String) {
        if bridge.jump(target){nameFocus=false;status="";DispatchQueue.main.async{bridge.refreshFocus()}}else{status=filtered==nil ? "请输入有效地址，例如 B12 或 A1:D20。":"该地址不在筛选结果中。"}
    }
    func chooseSheet(_ id:String){
        guard id != sheet, bridge.grid?.commitInput() != false,applyDraft() else{return}
        filtered=nil;filterOpen=false;sheet=id;selection="A1";span="A1";address="A1";lastSearch="";selectionStats=""
        draft=cells["A1"] ?? "";status="";bridge.refreshFocus()
    }
    func tool(_ op:GridCommand){
        nameFocus=false;searchFocus=false
        bridge.run(op)
        if op != .find && op != .goto && op != .save {bridge.refreshFocus()}
    }
    func perform(_ op:GridCommand){
        switch op{
        case .save:beginOriginalSave()
        case .saveCopy:beginSave()
        case .find:looking=true;DispatchQueue.main.async{searchFocus=true}
        case .goto:nameFocus=true
        case .undo:history(false)
        case .redo:history(true)
        case .bold:
            let key=selection
            format(SheetStyleChange(bold: !CellLook(look:lookFor(key),overlay:styles[sheet]?[key]).bold))
        default:break
        }
    }
    func findNext(_ direction:Int) {
        let q=query.trimmingCharacters(in:.whitespacesAndNewlines)
        guard !q.isEmpty else{return}
        let allowed=filtered.map{Set($0)}
        let matches=cells.compactMap{key,value -> GridPoint? in
            if let allowed, let p=GridPoint(key), !allowed.contains(p.r){return nil}
            if value.localizedCaseInsensitiveContains(q){return GridPoint(key)}
            if value.hasPrefix("="),let shown=bridge.grid?.display(key),shown.localizedCaseInsensitiveContains(q){return GridPoint(key)}
            return nil
        }.sorted{($0.r,$0.c)<($1.r,$1.c)}
        guard !matches.isEmpty else{status="没有找到「"+q+"」。";return}
        let prior=(q==lastSearch ? matches.firstIndex{$0.key==selection}:nil)
        let i=prior.map{($0+direction+matches.count)%matches.count} ?? (direction>0 ? 0:matches.count-1)
        lastSearch=q
        if bridge.jump(matches[i].key){status="查找结果 \(i+1) / \(matches.count)"}
        searchFocus=true
    }
    func remember(){
        undoStack.append(.init(sheet:sheet,edits:localChanges[sheet] ?? [:],styles:styles[sheet] ?? [:]))
        if undoStack.count>30{undoStack.removeFirst()}
        redoStack=[]
    }
    func history(_ redo:Bool){
        guard canWrite,filtered==nil else{return}
        if let previous=redo ? redoStack.popLast():undoStack.popLast(){
            let now=GridVersion(sheet:previous.sheet,edits:localChanges[previous.sheet] ?? [:],styles:styles[previous.sheet] ?? [:])
            if redo{undoStack.append(now)}else{redoStack.append(now)}
            if sheet != previous.sheet{chooseSheet(previous.sheet)}
            localChanges[previous.sheet]=previous.edits;styles[previous.sheet]=previous.styles
            draft=cells[selection] ?? "";status=redo ? "已重做":"已撤销"
            DispatchQueue.main.async{selectionStats=bridge.grid?.stats ?? ""}
        }
    }
    func updateCells(_ changes:[String:String]) {
        guard canWrite,filtered==nil,!changes.isEmpty else{return}
        let effective=cells
        guard changes.contains(where:{($0.value != (effective[$0.key] ?? ""))}) else{return}
        remember()
        let base=baseCells
        var next=localChanges[sheet] ?? [:]
        for (key,val) in changes {
            if val==(base[key] ?? ""){next.removeValue(forKey:key)}else{next[key]=val}
        }
        localChanges[sheet]=next
        if let new=changes[selection]{draft=new}
        status=""
    }
    func format(_ f:SheetStyleChange){
        guard styleEditing,let grid=bridge.grid,grid.commitInput(),applyDraft() else{return}
        let b=grid.rect
        guard (b.1-b.0+1)*(b.3-b.2+1)<=5000 else{status="一次最多设置 5,000 格的格式。";return}
        remember()
        var style=styles[sheet] ?? [:]
        for r in b.0...b.1 {for c in b.2...b.3 {
            let key=GridPoint(r:r,c:c).key
            var old=style[key] ?? .init()
            if let bold=f.bold{old.bold=bold}
            if let number=f.number{old.number=number}
            if let fill=f.fill{old.fill=fill}
            style[key]=old
        }}
        styles[sheet]=style;bridge.refreshFocus()
    }
    func sortSelection(){
        guard canWrite,let grid=bridge.grid,grid.commitInput(),applyDraft() else{return}
        let b=grid.rect, key=grid.point.c-b.2
        guard b.0<b.1,(b.1-b.0+1)*(b.3-b.2+1)<=10000 else{status="请先选中至少两行数据（最多 10,000 格）。";return}
        let data=cells
        let rows=(b.0...b.1).map {r in (b.2...b.3).map{c in data[GridPoint(r:r,c:c).key] ?? ""}}
        let dependent=referencedTables.values.contains{$0.values.contains(where:{$0.hasPrefix("=")})}
        guard !xlsx || (!dependent && !data.values.contains(where:{$0.hasPrefix("=")})) else{
            status="本表含公式。为避免改变计算引用，请用默认应用排序。";return
        }
        let new=rows.enumerated().sorted {a,b in
            let x=a.element[key],y=b.element[key]
            if x.isEmpty != y.isEmpty{return !x.isEmpty}
            let cmp:ComparisonResult
            let nx=Double(x).flatMap{$0.isFinite ? $0:nil},ny=Double(y).flatMap{$0.isFinite ? $0:nil}
            if let xn=nx,let yn=ny{cmp=xn<yn ? .orderedAscending:xn>yn ? .orderedDescending:.orderedSame}
            else if (nx != nil) != (ny != nil){cmp=nx != nil ? .orderedAscending:.orderedDescending}
            else{cmp=x.localizedStandardCompare(y)}
            return cmp == .orderedSame ? a.offset<b.offset:cmp == (descending ? .orderedDescending:.orderedAscending)
        }.map{$0.element}
        var updated:[String:String]=[:]
        for (i,row) in new.enumerated(){for (j,v) in row.enumerated(){updated[GridPoint(r:b.0+i,c:b.2+j).key]=v}}
        updateCells(updated);status="已排序，可用 ⌘Z 撤销。";bridge.refreshFocus()
    }
    var selectionCanWrite:Bool {
        if case .prism(let b)=doc {return b.sheets.first{$0.id==sheet}?.editRanges[selection] != nil}
        return true
    }
    func validateEdits(_ changes:[String:String])->Bool {
        guard case .prism(let b)=doc else{return true}
        do{try b.validate(sheet:sheet,edits:changes);return true}
        catch{status=error.localizedDescription;return false}
    }
    @discardableResult func applyDraft()->Bool{
        guard !editingText,canWrite else{return true}
        if draft == (cells[selection] ?? ""){return true}
        guard draft.utf16.count<=32767 else{status="单元格超过 32,767 字符，未应用。";return false}
        guard validateEdits([selection:draft]) else{return false}
        updateCells([selection:draft]);return true
    }
    func requestClose(){
        if bridge.grid?.commitInput()==false{return}
        if edited{confirmClose=true}else{close()}
    }
    func finishAndSave(){if bridge.grid?.commitInput() != false{beginSave()}}
    func beginSave(){
        guard applyDraft(),edited else{return}
        copyName=entry.url.deletingPathExtension().lastPathComponent+"-编辑版"
        saveError="";askSave=true
    }
    @MainActor func load() async {
        let file=entry.url,target=initialTarget
        let result=await Task.detached(priority:.userInitiated){Result{
            let value=try ArchiveOriginalSave.openSnapshot(file,within:target)
            return (value.0,value.1,target)
        }}.value
        guard !Task.isCancelled else{return}
        loading=false
        switch result {
        case .success(let value):
            stamp=value.0;doc=value.1;copyTarget=value.2
            backupLocation=ArchiveOriginalSave.availableBackupDirectory(experiment:entry.url.deletingLastPathComponent(),root:root)
            if case .sheet(let b)=value.1{sheet=b.sheets.first?.id ?? ""}
            if case .prism(let b)=value.1{sheet=b.sheets.first?.id ?? ""}
            if case .text(let t)=value.1{textValue=t.value}
            draft=cells[selection] ?? ""
        case .failure(let error):failure=error.localizedDescription
        }
    }
    func beginOriginalSave(){
        guard !loading,!saving,stamp != nil,bridge.grid?.commitInput() != false,applyDraft(),edited else{return}
        confirmOverwrite=true
    }
    func saveOriginal(){
        guard !saving,let doc,let stamp else{return}
        let file=entry.url,scope=root,pending=localChanges,text=textValue,formatting=styles
        saving=true;status="正在备份并保存…";originalError=""
        Task{
            let outcome=await Task.detached(priority:.userInitiated){Result{
                try ArchiveOriginalSave.run(source:file,root:scope,expected:stamp){staged in
                    try doc.writeEdited(to:staged,edits:pending,formats:formatting,text:text)
                }
            }}.value
            saving=false
            switch outcome{
            case .failure(let error):
                originalError=error.localizedDescription;status="原件未覆盖，草稿仍在。"
            case .success(let result):
                self.stamp=result.stamp;self.doc=result.document
                localChanges=[:];styles=[:];undoStack=[];redoStack=[]
                if case .text(let t)=result.document{textValue=t.value}
                draft=cells[selection] ?? "";lastBackup=result.backup;backupLocation=result.backup.deletingLastPathComponent()
                status=result.stamp==nil ? "已保存；文件随后又发生变化，继续之前请重新打开。" : "已保存到原文件。保存前的版本已备份。"
                originalSaved()
                DispatchQueue.main.async{selectionStats=bridge.grid?.stats ?? ""}
            }
        }
    }
    func saveCopy(){
        guard !saving,let doc,let copyTarget else{return}
        let typed=copyName,ext=entry.ext
        let pending=localChanges,text=textValue,formatting=styles
        saving=true;saveError=""
        Task{
            let result=await Task.detached(priority:.userInitiated){Result{
                try ArchiveOriginalSave.publishEditedCopy(named:typed,ext:ext,to:copyTarget){proposal in
                    try doc.writeEdited(to:proposal,edits:pending,formats:formatting,text:text)
                }
            }}.value
            saving=false
            switch result {
            case .failure(let error):saveError=error.localizedDescription
            case .success(let url):askSave=false;saved(url)
            }
        }
    }
}
