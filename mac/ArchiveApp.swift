import AppKit
import SwiftUI
import UniformTypeIdentifiers
import Foundation

struct ArchiveGroup: Identifiable {
    let id: URL
    let name: String
    let files: [Entry]
}
private struct ArchiveBrowseRequest: Equatable {
    let snapshotID: UUID
    let folder: URL
    let descendants: Bool
    let query: String
    let kind: String?
    let order: ArchiveFileOrder
}
private struct ArchiveBrowseResult {
    let request: ArchiveBrowseRequest
    let groups: [ArchiveGroup]
    let count: Int

    init(snapshot: FolderSnapshot, request: ArchiveBrowseRequest) {
        self.request = request
        let sections = snapshot.matchingSections(in: request.folder, descendants: request.descendants,
                                                query: request.query, kind: request.kind)
        var groups: [ArchiveGroup] = []
        var count = 0
        for (folder, files) in sections {
            if Task.isCancelled { break }
            let name = folder == request.folder ? folder.lastPathComponent : FolderArchive.relative(folder, request.folder)
            groups.append(ArchiveGroup(id: folder, name: name, files: request.order.sort(files)))
            count += files.count
        }
        self.groups = groups
        self.count = count
    }
}
struct ArchiveFolderRow: Identifiable {
    let folder: Folder
    let depth: Int
    var id: URL { folder.url }
}
struct ArchiveWindow: View {
    @AppStorage("folderArchiveRootV3") private var savedRoot = ""
    @AppStorage("folderArchiveLastFolderV1") private var lastFolder = ""
    @AppStorage("releaseNotesSeenVersionV1") private var seenNotes = ""
    @AppStorage("autoCheckUpdatesV1") private var autoCheckUpdates = true
    @AppStorage("updateLastCheckedAtV1") private var lastUpdateCheck = 0.0
    @LabState private var releaseNotes: ReleaseNotesPayload? = nil
    @LabState private var availableUpdate: AvailableUpdate? = nil
    @LabState private var snapshot: FolderSnapshot? = nil
    @LabState private var current: URL? = nil
    @LabState private var selected: URL? = nil
    @LabState private var hidden: Set<URL> = []
    @LabState private var search = ""
    @FocusState private var searchFocused:Bool
    @LabState private var type = "全部"
    @LabState private var fileOrder:ArchiveFileOrder = .name
    @LabState private var browseResult: ArchiveBrowseResult? = nil
    @LabState private var includeSubfolders = true
    @LabState private var loading = false
    @LabState private var started = false
    @LabState private var importing = false
    @LabState private var creation: ArchiveCreation? = nil
    @LabState private var editing: Entry? = nil
    @LabState private var editingTarget:FolderWriteTarget?=nil
    @LabState private var nativeSession: NativeRoundTrip? = nil
    @LabState private var nativeBusy=false
    @LabState private var draftSessions:[URL:NativeRoundTrip]=[:]
    @LabState private var note = ""
    @LabState private var recentMeasurements:[ArchiveRevealReceipt]=[]
    @LabState private var failure = ""
    @LabState private var scanID = UUID()
    @LabState private var indexWorker:Task<Result<FolderSnapshot,Error>,Never>?=nil
    private var root: URL? { snapshot?.tree.url }
    private var versionTag:String { ReleaseNotes.currentVersion.isEmpty ? "" : "v"+ReleaseNotes.currentVersion }
    private var target: URL? {
        entry?.url.deletingLastPathComponent().standardizedFileURL ?? current
    }
    private var entry: Entry? {
        guard let current else{return nil}
        return snapshot?.visibleEntry(selected,in:current,descendants:includeSubfolders,query:search,kind:type=="全部" ? nil : type)
    }
    private func clearHiddenSelection() {
        if selected != nil && entry == nil{selected=nil}
    }
    private var browseRequest: ArchiveBrowseRequest? {
        guard let snapshot, let current else { return nil }
        return ArchiveBrowseRequest(snapshotID: snapshot.id, folder: current, descendants: includeSubfolders,
                                    query: search, kind: type == "全部" ? nil : type, order: fileOrder)
    }
    private func rows(_ node: Folder, _ depth: Int = 0) -> [ArchiveFolderRow] {
        [ArchiveFolderRow(folder:node,depth:depth)] + (hidden.contains(node.url) ? [] : (node.children ?? []).flatMap { rows($0,depth+1) })
    }
    var body: some View {
        let request = browseRequest
        let visible = browseResult?.request == request ? browseResult : nil
        VStack(spacing:0){
            if editing==nil {header;Divider()}
            if snapshot == nil && !loading {
                VStack(spacing:17){
                    Image(systemName:"folder.badge.plus").font(.system(size:40,weight:.light)).foregroundStyle(LabPalette.accent)
                        .frame(width:86,height:86)
                        .background(LabPalette.accent.opacity(0.10),in:Circle())
                    Text("打开你的实验档案目录").font(.title2.bold())
                    Text("按电脑上已有的文件夹自动分组。扫描不搬动原件。").foregroundStyle(.secondary)
                        .multilineTextAlignment(.center).frame(maxWidth:420)
                    Button("选择文件夹",action:chooseRoot).buttonStyle(.borderedProminent).tint(LabPalette.accent)
                        .controlSize(.large)
                }.frame(maxWidth:.infinity,maxHeight:.infinity)
            } else if let editing,let target=editingTarget {
                ArchiveInlineEditor(entry:editing,root:target.root,initialTarget:target,close:{self.editing=nil;editingTarget=nil;refresh()},saved:{url in
                    self.editing=nil;editingTarget=nil;load(target.root,keep:current,select:url,clear:false)
                    note="已另存 "+url.lastPathComponent
                },originalSaved:{refresh()}).id(editing.id).frame(maxWidth:.infinity,maxHeight:.infinity)
            } else {
                HSplitView {
                    sidebar.frame(minWidth:190,idealWidth:225,maxWidth:300,maxHeight:.infinity)
                    contents(visible).frame(minWidth:290,idealWidth:335,maxWidth:470,maxHeight:.infinity)
                    Group{
                        if let entry {
                            PreviewPane(file:entry,onEdit:ArchiveEditable.extensions.contains(entry.ext) ? {beginInline(entry)}:nil,archiveRoot:root,makeArchiveTarget:snapshot.map{index in {try index.writeTarget(entry.url.deletingLastPathComponent())}},onNative:ArchiveNativeEditor.supported(entry.ext) == nil ? nil:{beginNative(entry)},onResults:{archiveResults(for:entry)},onMeasured:{count,problems,spool in measurementUpdate(count,problems,spool)}).id(entry)
                        } else {EmptyPanel(icon:"doc.viewfinder",title:"选择文件查看详情",detail:"支持图片、PDF、表格及文本；其它格式可用默认应用打开。")}
                    }.frame(minWidth:365,maxWidth:.infinity,maxHeight:.infinity)
                }
            }
            if editing==nil {footer(visible?.count)}
        }
        // 整个窗口只用这一套强调色：列表选区、复选框、下拉框和主按钮都不会再回到系统蓝。
        .tint(LabPalette.accent)
        .frame(minWidth:920,minHeight:550)
        .task {await startup();presentReleaseNotes();checkForUpdates(manual:false)}
        .task(id: request) {
            guard let request, let snapshot else { return }
            // A structured child runs filtering off the UI actor and follows cancellation as the query changes.
            async let filtered = ArchiveBrowseResult(snapshot: snapshot, request: request)
            let result = await filtered
            guard !Task.isCancelled, browseRequest == request else { return }
            browseResult = result
        }
        .onChange(of:includeSubfolders){_ in clearHiddenSelection()}
        .onChange(of:search){_ in clearHiddenSelection()}
        .onChange(of:type){_ in clearHiddenSelection()}
        .onReceive(NotificationCenter.default.publisher(for:NSApplication.didBecomeActiveNotification)) { _ in
            if root != nil && !loading && !importing {refresh()}
        }
        .onReceive(NotificationCenter.default.publisher(for:.checkForUpdates)) { _ in checkForUpdates(manual:true) }
        .sheet(item:$nativeSession){session in
            NativeRoundTripSheet(session:session,close:{nativeSession=nil},saved:{newURL,backup in
                nativeSession=nil
                draftSessions.removeValue(forKey:session.source)
                guard !loading,root==session.root else{return}
                note=backup == nil ? "已另存 "+newURL.lastPathComponent : "已回写原文件，旧版已备份"
                load(session.root,keep:current,select:FolderArchive.inside(newURL,session.root) ? newURL:session.source,clear:false)
            })
        }
        .sheet(item:$creation){req in
            ArchiveCreateSheet(req,dismiss:{creation=nil}){kind,name in
                let made=try req.create(kind,name:name)
                creation=nil
                if self.root==req.root {load(req.root,keep:kind == .folder ? made:req.target,select:kind == .folder ? nil:made,clear:false)}
                note="已新建 "+made.lastPathComponent
            }
        }
        .sheet(item:$releaseNotes){notes in
            ReleaseNotesSheet(notes:notes){seenNotes=notes.version;releaseNotes=nil}
        }
        .sheet(item:$availableUpdate){update in
            UpdateAvailableSheet(update:update){availableUpdate=nil}
        }
        .alert("操作未完成",isPresented:Binding(get:{!failure.isEmpty},set:{if !$0{failure=""}})) {
            Button("好",role:.cancel){failure=""}
        } message:{Text(failure)}
    }
    var header: some View {
        HStack(spacing:10){
            Image(systemName:"flask.fill").font(.system(size:17,weight:.semibold)).foregroundStyle(LabPalette.accent)
                .frame(width:34,height:34)
                .background(LabPalette.accent.opacity(0.12),in:RoundedRectangle(cornerRadius:9))
            HStack(alignment:.firstTextBaseline,spacing:8){
                Text("实验档案").font(.headline)
                if !versionTag.isEmpty {
                    Text(versionTag).font(.caption.monospacedDigit()).foregroundStyle(.secondary)
                }
            }
            Spacer(minLength:12)
            Button{searchFocused=true}label:{Image(systemName:"magnifyingglass")}
                .keyboardShortcut("f",modifiers:.command).accessibilityLabel("搜索档案").disabled(root==nil)
                .help("搜索档案（⌘F）")
            Button{refresh()}label:{Label("刷新",systemImage:"arrow.clockwise")}.disabled(root==nil || loading || importing).help("重新读取文件夹")
            Menu {
                if let target { createActions(target) }
            }label:{Label("新建",systemImage:"plus.square")}
                .disabled(target==nil || loading || importing)
                .help(target.map{"在 "+$0.path+" 新建文件或文件夹"} ?? "先选择文件夹")
            Button{if let target { chooseFiles(target) }}label:{Label("添加文件",systemImage:"plus")}
                .buttonStyle(.borderedProminent).tint(LabPalette.accent).disabled(target==nil || loading || importing)
                .help(target.map{"复制到 "+$0.path} ?? "先选择文件夹")
            Menu {
                Button("原版工作副本"){
                    if FileManager.default.fileExists(atPath:NativeRoundTrip.drafts.path){NSWorkspace.shared.open(NativeRoundTrip.drafts)}
                    else{note="还没有原版工作副本。"}
                }
                Button("ImageJ 测量暂存"){
                    do {note=try ImageJHandoff.revealPendingResults()}
                    catch {failure=error.localizedDescription}
                }
            }label:{Image(systemName:"tray.full")}
                .accessibilityLabel("本机暂存").help("查看原版工作副本或 ImageJ 暂存")
            Button{chooseRoot()}label:{Label("换目录",systemImage:"folder")}.keyboardShortcut("o",modifiers:.command).disabled(importing || editing != nil)
        }.buttonStyle(.bordered)
         .padding(.horizontal,16).padding(.vertical,11).background(.regularMaterial)
    }
    var sidebar: some View {
        VStack(alignment:.leading,spacing:0){
            Text("文件夹").font(.caption.weight(.semibold)).foregroundStyle(.secondary)
                .padding(.horizontal,14).padding(.vertical,10)
            Rectangle().fill(LabPalette.hairline).frame(height:1)
            if let tree=snapshot?.tree{
                ScrollView{
                    LazyVStack(alignment:.leading,spacing:2){
                        ForEach(rows(tree)){r in folderRow(r)}
                    }.padding(6)
                }
            }
        }.background(Color.primary.opacity(0.03))
    }
    func folderRow(_ r:ArchiveFolderRow) -> some View {
        let f=r.folder, active=current == f.url
        return HStack(spacing:3){
            if f.children != nil {
                Button{if hidden.contains(f.url){hidden.remove(f.url)} else {hidden.insert(f.url)}}label:{
                    Image(systemName:hidden.contains(f.url) ? "chevron.right":"chevron.down")
                        .font(.system(size:10,weight:.semibold)).foregroundStyle(.secondary)
                        .frame(width:19,height:27)
                }.buttonStyle(.plain).accessibilityLabel(hidden.contains(f.url) ? "展开文件夹":"收起文件夹")
            }else{Color.clear.frame(width:19,height:27)}
            Button{go(f.url)} label:{
                HStack(spacing:7){
                    Image(systemName:active ? "folder.fill":"folder").foregroundStyle(LabPalette.accent)
                    Text(f.name).lineLimit(1).fontWeight(active ? .medium:.regular)
                    Spacer(minLength:0)
                }.frame(height:29).contentShape(Rectangle())
            }.buttonStyle(.plain).help(f.url.path)
        }.padding(.leading,CGFloat(min(r.depth,8))*11)
         .padding(.trailing,6)
         .background(active ? LabPalette.accent.opacity(0.14):Color.clear,in:RoundedRectangle(cornerRadius:7))
         .contextMenu{
             Menu("在此新建"){createActions(f.url)}.disabled(importing || loading)
             Button("添加文件到这里"){chooseFiles(f.url)}.disabled(importing || loading)
             Button("在访达中显示"){NSWorkspace.shared.activateFileViewerSelecting([f.url])}
            Button("查看此文件夹的保存前备份"){showBackups(in:f.url)}
         }
    }
    private func contents(_ result: ArchiveBrowseResult?) -> some View {
        VStack(alignment:.leading,spacing:0){
            VStack(alignment:.leading,spacing:9){
                HStack(spacing:8) {
                    Text(current?.lastPathComponent ?? "文件").font(.headline).lineLimit(1)
                    if let current, let snapshot {
                        let ancestors=snapshot.ancestors(of:current)
                        Menu {
                            ForEach(ancestors,id:\.self){ folder in
                                Button(FolderArchive.relative(folder,snapshot.tree.url).isEmpty
                                       ? (snapshot.tree.url.lastPathComponent.isEmpty ? "档案根目录" : snapshot.tree.url.lastPathComponent)
                                       : FolderArchive.relative(folder,snapshot.tree.url)) {go(folder)}
                            }
                        } label:{Image(systemName:"arrow.up")}
                            .accessibilityLabel("上级文件夹")
                            .help("跳到上级文件夹")
                            .disabled(ancestors.isEmpty || loading || importing)
                        Button {
                            NSWorkspace.shared.activateFileViewerSelecting([current])
                        } label:{Image(systemName:"folder")}
                            .accessibilityLabel("在访达中显示当前文件夹")
                            .help("在访达中显示当前文件夹")
                    }
                    Spacer(minLength:6)
                    Picker("排序",selection:$fileOrder){
                        ForEach(ArchiveFileOrder.allCases,id:\.self){Text($0.rawValue).tag($0)}
                    }.labelsHidden().fixedSize()
                    Toggle("含子文件夹",isOn:$includeSubfolders)
                        .toggleStyle(.checkbox).controlSize(.small).fixedSize()
                        .help("关闭后只显示这一层的文件")
                        .disabled(current==nil)
                }.buttonStyle(.bordered).controlSize(.small)
                HStack(spacing:8){
                    TextField("搜索文件或文件夹",text:$search).textFieldStyle(.roundedBorder).focused($searchFocused)
                    Picker("类型",selection:$type){ForEach(["全部","图片","数据表","文档","Prism","矢量设计","流式数据","仪器原件","其他"],id:\.self){Text($0).tag($0)}}.labelsHidden().frame(width:88)
                }
            }.padding(.horizontal,12).padding(.vertical,11).background(LabPalette.chrome)
            Divider()
            if loading {ProgressView("正在扫描文件夹…").frame(maxWidth:.infinity,maxHeight:.infinity)}
            else if let result, !result.groups.isEmpty {
                List(selection:$selected){
                    ForEach(result.groups){g in
                        Section {ForEach(g.files){f in fileRow(f)}} header:{
                            Button{go(g.id)}label:{
                                Label(g.name,systemImage:"folder").lineLimit(1).font(.caption.weight(.semibold))
                            }.buttonStyle(.plain).help("打开 "+g.id.path)
                            .contextMenu{
                                Menu("在此新建"){createActions(g.id)}.disabled(importing || loading)
                                Button("添加文件到此文件夹"){chooseFiles(g.id)}.disabled(importing || loading)
                            }
                        }
                    }
                }.listStyle(.inset).tint(LabPalette.accent)
            } else if result == nil {
                ProgressView("正在整理文件列表…").frame(maxWidth:.infinity,maxHeight:.infinity)
            } else if !search.isEmpty || type != "全部" {
                EmptyPanel(icon:"magnifyingglass",title:"没有匹配的文件",detail:"试试其他关键词，或将类型切换为「全部」。")
            } else {
                EmptyPanel(icon:"tray",title:"这里还没有文件",detail:"可以在这里新建文件，也可以添加现有文件。")
            }
        }
    }
    func fileRow(_ f:Entry)->some View {
        // List 的选区高亮跟随系统强调色，不吃 .tint；这里自己铺一层，保证和窗口其余部分同色。
        let on = selected == f.url
        return HStack(spacing:9){
            Image(systemName:f.icon).font(.system(size:14)).foregroundStyle(on ? Color.white:LabPalette.accent).frame(width:19)
            Text(f.title).lineLimit(1).foregroundStyle(on ? Color.white:Color.primary)
            Spacer()
        }.padding(.vertical,4).contentShape(Rectangle()).tag(f.url)
        .listRowBackground(RoundedRectangle(cornerRadius:6).fill(on ? LabPalette.accent:Color.clear).padding(.horizontal,8))
        .simultaneousGesture(TapGesture(count:2).onEnded{openRowOriginal(f)})
        .contextMenu{
            Button("打开原件"){openRowOriginal(f)}
            Button("归档结果到此文件夹…"){archiveResults(for:f)}
            Button("查看所在文件夹的保存前备份"){showBackups(in:f.url.deletingLastPathComponent())}
            Button("在访达中显示"){NSWorkspace.shared.activateFileViewerSelecting([f.url])}
        }
    }
    private func showBackups(in experiment:URL) {
        guard let root,let folder=ArchiveOriginalSave.availableBackupDirectory(experiment:experiment,root:root) else{
            note="这次实验还没有可打开的保存前备份。";return
        }
        if !NSWorkspace.shared.open(folder){failure="访达未能打开备份目录。"}
    }
    private func openRowOriginal(_ f:Entry){
        if let specialist=SpecialistApp.forExtension(f.ext),specialist.url==nil {
            failure="未找到 "+specialist.rawValue+"。";return
        }
        if let app=SpecialistApp.forExtension(f.ext)?.url ?? ArchiveNativeEditor.supported(f.ext)?.url{
            NSWorkspace.shared.open([f.url],withApplicationAt:app,configuration:.init()){_,error in
                if let error {DispatchQueue.main.async{failure=error.localizedDescription}}
            }
        }else if !NSWorkspace.shared.open(f.url){failure="没有应用能打开这类文件。"}
    }
    private func footer(_ count: Int?) -> some View {
        HStack(spacing:9){
            if importing{ProgressView().controlSize(.small)}
            if let target,let root{
                Label("保存到："+(target.path == root.path ? root.lastPathComponent : FolderArchive.relative(target,root)),systemImage:"folder")
                    .lineLimit(1).help(target.path)
            }
            Spacer(minLength:8)
            if !recentMeasurements.isEmpty {
                Button("显示测量结果"){
                    let current=root.map{scope in recentMeasurements.compactMap{$0.current(in:scope)}} ?? []
                    if current.isEmpty{recentMeasurements=[];note="最近结果已移动或修改，未打开替代文件。"}
                    else{NSWorkspace.shared.activateFileViewerSelecting(current)}
                }.buttonStyle(.plain).foregroundStyle(LabPalette.accent)
            }
            Text(note.isEmpty ? (count.map { "\($0) 个文件" } ?? "") : note).lineLimit(1).help(note)
        }.font(.caption).foregroundStyle(.secondary).padding(.horizontal,14).padding(.vertical,7)
         .background(LabPalette.chrome)
         .overlay(alignment:.top){Rectangle().fill(LabPalette.hairline).frame(height:1)}
    }
    @MainActor func startup() async {
        guard !started else{return};started=true
        if let test = LaunchOptions.fixture {
            load(test);return
        }
        if !savedRoot.isEmpty {
            let url=URL(fileURLWithPath:savedRoot,isDirectory:true)
            var isDir:ObjCBool=false
            if FileManager.default.fileExists(atPath:url.path,isDirectory:&isDir),isDir.boolValue{load(url,reopen:true);return}
        }
        try? await Task.sleep(nanoseconds:160_000_000)
        if root==nil && !loading {chooseRoot()}
    }
    func chooseRoot(){
        let panel=NSOpenPanel()
        panel.title="选择实验档案根目录";panel.message="将按现有文件夹结构浏览；不会移动、上传或重命名原文件。"
        panel.prompt="打开文件夹";panel.canChooseDirectories=true;panel.canChooseFiles=false;panel.allowsMultipleSelection=false
        if panel.runModal() == .OK,let url=panel.url{load(url)}
    }
    // 版本号变了就弹一次更新公告；测试夹具和冒烟模式不弹，免得挡住自动化驱动。
    func presentReleaseNotes(){
        guard LaunchOptions.fixture == nil, !isUISmoke else {return}
        let version=ReleaseNotes.currentVersion
        guard !version.isEmpty, version != seenNotes, let lines=ReleaseNotes.section(for:version) else {return}
        releaseNotes=ReleaseNotesPayload(version:version,lines:lines)
    }
    // 启动时最多每天查一次，且让位于更新公告；手动检查不受这两条限制。
    func checkForUpdates(manual:Bool){
        guard LaunchOptions.fixture == nil, !isUISmoke else {return}
        if !manual {
            guard autoCheckUpdates, releaseNotes == nil else {return}
            guard Date().timeIntervalSince1970 - lastUpdateCheck >= UpdateChecker.interval else {return}
        }
        Task {
            do {
                let release = try await UpdateChecker.fetchLatest()
                lastUpdateCheck = Date().timeIntervalSince1970
                if let update = UpdateChecker.available(release) {
                    availableUpdate = update
                } else if manual {
                    notify("已是最新版本","当前运行的是 v\(ReleaseNotes.currentVersion)。")
                }
            } catch {
                if manual {notify("无法检查更新",error.localizedDescription)}
            }
        }
    }
    private func notify(_ title:String,_ text:String){
        let alert=NSAlert();alert.messageText=title;alert.informativeText=text;alert.runModal()
    }
    func go(_ folder:URL) {
        guard !loading,snapshot?.sections[folder] != nil else{return}
        if current != folder {current=folder}
        if LaunchOptions.fixture==nil,root?.path==savedRoot{lastFolder=folder.path}
        search="";type="全部";selected=nil;note=""
    }
    func refresh(){if let root{load(root,keep:current,select:selected,clear:false)}}
    func load(_ path:URL,keep:URL?=nil,select:URL?=nil,clear:Bool=true,reopen:Bool=false){
        let ticket=UUID();scanID=ticket;loading=true
        indexWorker?.cancel()
        let worker=Task.detached(priority:.userInitiated){Result{try FolderArchive.index(path)}}
        indexWorker=worker
        Task {
            let result=await worker.value
            guard scanID==ticket else{return}
            indexWorker=nil;loading=false
            switch result {
            case .success(let indexed):
                if clear {search="";type="全部";includeSubfolders=true;hidden=[];note="";recentMeasurements=[]}
                snapshot=indexed
                let chosen=keep.flatMap{indexed.sections[$0] == nil ? nil:$0}
                    ?? (reopen ? indexed.restoredFolder(root:savedRoot,folder:lastFolder):indexed.tree.url)
                current=chosen
                if LaunchOptions.fixture == nil{savedRoot=indexed.tree.url.path;lastFolder=chosen.path}
                selected=indexed.selectionAfterReload(select,in:chosen,descendants:includeSubfolders,query:search,kind:type=="全部" ? nil : type)
                if indexed.capped{note="目录较大，已达到扫描上限；可改选更窄的根目录。"}
                else if indexed.blocked>0{note="有 \(indexed.blocked) 项无法读取，已跳过。"}
                if LaunchOptions.fixture != nil { print("UI_READY files=\(indexed.sections.values.reduce(0){$0+$1.count}) groups=\(indexed.sections.values.filter{!$0.isEmpty}.count)"); fflush(stdout) }
            case .failure(let error):
                if !(error is CancellationError){failure=error.localizedDescription}
            }
        }
    }
    @MainActor func measurementUpdate(_ files:[URL],_ problems:[String],_ spool:URL){
        if let first=files.first {
            recentMeasurements=files.compactMap{try? ArchiveRevealReceipt($0)}
            let experiment=first.deletingLastPathComponent()
            let relative=root.flatMap{FolderArchive.inside(experiment,$0) ? FolderArchive.relative(experiment,$0):nil}
            if let root,FolderArchive.inside(experiment,root),!loading,!importing{refresh()}
            note="已归档 \(files.count) 份 ImageJ 测量到 "+(relative.flatMap{$0.isEmpty ? nil:$0} ?? experiment.lastPathComponent)
        }
        if !problems.isEmpty {
            let details=problems.prefix(4).joined(separator:"\n")
            failure=FileManager.default.fileExists(atPath:spool.path)
                ? details+"\n如有待处理文件，可查看「本机暂存 → ImageJ 测量暂存」。"
                : details
        }
    }
    func archiveResults(for entry:Entry){
        guard let root,let snapshot,!importing,!loading else{return}
        do{
            let dest=try ExperimentDestination(file:entry.url,target:snapshot.writeTarget(entry.url.deletingLastPathComponent()))
            let panel=NSOpenPanel()
            panel.title="归档测量或分析结果";panel.prompt="复制到实验文件夹"
            let reldir=FolderArchive.relative(dest.url,root)
            panel.message="保存到："+(reldir.isEmpty ? dest.url.lastPathComponent:reldir)+"（与 "+entry.title+" 同目录）"
            panel.directoryURL=dest.url
            panel.canChooseFiles=true;panel.canChooseDirectories=false;panel.allowsMultipleSelection=true
            guard panel.runModal() == .OK,!panel.urls.isEmpty else{return}
            let sources=panel.urls
            importing=true
            Task{
                let result=await Task.detached(priority:.userInitiated){dest.put(sources)}.value
                importing=false
                note=ExperimentCopySummary(placed:result.files.count,skipped:result.skipped,failed:result.failed.count).text(destination:dest.url.lastPathComponent)
                if !result.failed.isEmpty{failure=result.failed.prefix(8).joined(separator:"\n")}
                if self.root==root{load(root,keep:dest.url,select:result.files.first ?? entry.url,clear:false)}
            }
        }catch{failure=error.localizedDescription}
    }
    func beginInline(_ entry:Entry) {
        guard !loading,let snapshot else{return}
        do {
            editingTarget=try snapshot.writeTarget(entry.url.deletingLastPathComponent())
            editing=entry
        }catch{failure=error.localizedDescription}
    }
    func beginNative(_ entry:Entry){
        guard let root,let snapshot,!loading,!nativeBusy,nativeSession==nil,let editor=ArchiveNativeEditor.supported(entry.ext) else{return}
        guard editor.url != nil else{failure="这台 Mac 没找到 "+editor.rawValue;return}
        let origin:FolderWriteTarget
        do {origin=try snapshot.writeTarget(entry.url.deletingLastPathComponent())}
        catch{failure=error.localizedDescription;return}
        if let existing=draftSessions[entry.url],existing.sourceDirectoryID==origin.directoryIdentity {
            nativeSession=existing;return
        }
        let scope=ArchiveViewScope(root:root,folder:current,file:selected)
        nativeBusy=true
        Task{
            let result=await Task.detached(priority:.userInitiated){Result{try NativeRoundTrip.begin(entry.url,origin:origin)}}.value
            nativeBusy=false
            switch result{
            case .success(let value):
                draftSessions[entry.url]=value
                if scope.admits(root:self.root,folder:current,file:selected,loading:loading){nativeSession=value}
            case .failure(let error):
                if scope.admits(root:self.root,folder:current,file:selected,loading:loading){failure=error.localizedDescription}
            }
        }
    }
    func chooseFiles(_ destination:URL){
        guard let root,let snapshot,!importing,!loading else{return}
        let target:FolderWriteTarget
        do { target=try snapshot.writeTarget(destination) }
        catch { failure=error.localizedDescription;return }
        let panel=NSOpenPanel()
        panel.title="添加文件";panel.prompt="复制到此处";panel.message="保存到：\(FolderArchive.relative(destination,root).isEmpty ? root.lastPathComponent : FolderArchive.relative(destination,root))。原文件会保留。"
        panel.canChooseFiles=true;panel.canChooseDirectories=false;panel.allowsMultipleSelection=true
        guard panel.runModal() == .OK,!panel.urls.isEmpty else{return}
        importing=true;note="正在复制到 \(destination.lastPathComponent)…"
        let source=panel.urls
        Task{
            let result=await Task.detached(priority:.userInitiated){target.put(source,copyAttributes:true)}.value
            importing=false
            note=ExperimentCopySummary(placed:result.files.count,skipped:result.skipped,failed:result.failed.count).text(destination:destination.lastPathComponent)
            if !result.failed.isEmpty{failure=result.failed.prefix(8).joined(separator:"\n")+(result.failed.count>8 ? "\n另有 \(result.failed.count-8) 项未完成。":"")}
            if self.root==root {load(root,keep:destination,select:result.files.first,clear:false)}
        }
    }
    @ViewBuilder func createActions(_ destination:URL) -> some View {
        ForEach(ArchiveNewType.allCases){kind in
            Button{
                guard !loading,let snapshot else{return}
                do {creation=ArchiveCreation(target:try snapshot.writeTarget(destination),type:kind)}
                catch {failure=error.localizedDescription}
            } label:{Label(kind.label,systemImage:kind.symbol)}
        }
    }
}
enum LaunchOptions {
    static var fixture:URL? {
        let args=CommandLine.arguments
        guard let i=args.firstIndex(of:"--folder-ui-smoke"),args.indices.contains(i+1) else{return nil}
        return URL(fileURLWithPath:args[i+1],isDirectory:true)
    }
}
@main struct NewArchiveApp:App {
    @AppStorage("autoCheckUpdatesV1") private var autoCheckUpdates = true
    init(){
        let args=CommandLine.arguments
        if args.count==3 && args[1]=="--preview-copy-self-test" {
            do {
                let dir=URL(fileURLWithPath:args[2],isDirectory:true)
                try verifyOfficePreviewCopyFixture(dir)
                try SlideOutlineGeometry.verify()
                print("PASS slide selection outline stays outside text at small and normal scales")
                let url=dir.appendingPathComponent("复制预览.pptx")
                guard let bytes=zipPart(url,"ppt/media/image1.png") else{throw ReadIssue("缺少测试图片")}
                let board=NSPasteboard(name:.init("labarchive.previewcopy."+UUID().uuidString))
                defer{board.releaseGlobally()}
                guard OfficeImageClipboard.write(bytes,to:board),board.data(forType:.png)==bytes else{
                    throw ReadIssue("剪贴板未保留原始 PNG 字节")
                }
                print("PASS named macOS clipboard holds exact PNG; user clipboard untouched")
                exit(0)
            }catch{fputs("FAIL: "+error.localizedDescription+"\n",stderr);exit(2)}
        }
        if CommandLine.arguments.contains("--folder-self-test"){
            do {try runArchiveTests();exit(0)}
            catch {fputs("FAIL: \(error.localizedDescription)\n",stderr);exit(2)}
        }
    }
    var body:some Scene{
        WindowGroup("实验档案"){ArchiveWindow()}.defaultSize(width:1080,height:720)
            .commands{
                CommandGroup(after:.appInfo){
                    Button("检查更新…"){NotificationCenter.default.post(name:.checkForUpdates,object:nil)}
                    Toggle("启动时自动检查更新",isOn:$autoCheckUpdates)
                }
            }
    }
}
