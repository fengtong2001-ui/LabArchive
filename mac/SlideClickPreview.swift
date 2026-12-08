import AppKit
import SwiftUI
import ImageIO
import UniformTypeIdentifiers

enum OfficeImageClipboard{
    @MainActor static func write(_ bytes:Data,to board:NSPasteboard)->Bool{
        guard let source=CGImageSourceCreateWithData(bytes as CFData,nil),
              let sourceType=CGImageSourceGetType(source),UTType(sourceType as String)?.conforms(to:.image)==true else{return false}
        let type=sourceType as String
        let item=NSPasteboardItem()
        item.setData(bytes,forType:.init(type))
        if type != UTType.png.identifier,
           let props=CGImageSourceCopyPropertiesAtIndex(source,0,nil) as? [CFString:Any],
           let w=props[kCGImagePropertyPixelWidth] as? Int,let h=props[kCGImagePropertyPixelHeight] as? Int,
           w>0,h>0,w<=12000,h<=12000,w*h<=20_000_000,
           let image=CGImageSourceCreateImageAtIndex(source,0,nil),
           let png=NSBitmapImageRep(cgImage:image).representation(using:.png,properties:[:]) {
            item.setData(png,forType:.png)
        }
        board.clearContents()
        return board.writeObjects([item])
    }
}

@MainActor enum PreviewClipboard {
    static var board:NSPasteboard {
        if LaunchOptions.fixture != nil && CommandLine.arguments.contains("--preview-copy-probe") {
            return NSPasteboard(name:.init("labarchive.preview.v104.ui-probe"))
        }
        return .general
    }
    static func text(_ text:String,to board:NSPasteboard?=nil)->Bool{
        let b=board ?? self.board
        b.clearContents()
        return b.setString(text,forType:.string)
    }
}
struct SlideClickPreview:View {
    let file:URL
    @LabState private var pages:[OfficeCopyPage]=[]
    @LabState private var page:OfficeCopyPage?=nil
    @LabState private var current:OfficeSlideScene?=nil
    @LabState private var loading=true
    @LabState private var showPrint=false
    @LabState private var feedback=""
    @LabState private var zoom=1.0
    @LabState private var selected:Int?=nil
    @LabState private var request:OfficeCopyImage?=nil
    @LabState private var keys=PreviewCopyFocus()
    init(file:URL){self.file=file}
    var body:some View{
        VStack(alignment:.leading,spacing:0){
            HStack(spacing:8){
                if !pages.isEmpty {
                    Image(systemName:"rectangle.on.rectangle.angled").font(.caption).foregroundStyle(LabPalette.accent)
                    Picker("幻灯片",selection:$page){ForEach(pages){Text($0.title).tag(Optional($0))}}.frame(maxWidth:170)
                    if !showPrint{
                        Button{zoom=max(1,zoom-0.35)}label:{Image(systemName:"minus.magnifyingglass")}.help("缩小")
                        Button{zoom=min(3,zoom+0.35)}label:{Image(systemName:"plus.magnifyingglass")}.help("放大")
                    }
                }
                Spacer(minLength:8)
                Button(showPrint ? "返回点选预览":"原版预览"){showPrint.toggle();clearSelection()}
                    .help("查看复杂版式或原始布局")
            }.buttonStyle(.bordered).controlSize(.small)
             .padding(.horizontal,12).padding(.vertical,7).background(LabPalette.chrome)
            Divider()
            if showPrint {QuickPane(url:file)}
            else if loading {ProgressView("正在打开幻灯片…").frame(maxWidth:.infinity,maxHeight:.infinity)}
            else if let current,!current.elements.isEmpty {
                GeometryReader{ proxy in
                    let w=max(1,proxy.size.width-24),h=max(1,proxy.size.height-24)
                    let scale=min(w/current.size.width,h/current.size.height)*zoom
                    ScrollView([.horizontal,.vertical]){
                        slide(current,scale:scale).padding(10)
                            .frame(minWidth:proxy.size.width,minHeight:proxy.size.height)
                    }
                }.background(Color.primary.opacity(0.06))
            }else{
                QuickPane(url:file)
            }
            Divider()
            HStack(spacing:8){
                Image(systemName:"cursorarrow.rays").font(.caption).foregroundStyle(LabPalette.accent)
                Text(footer).font(.caption).foregroundStyle(.secondary)
                    .accessibilityIdentifier("preview-copy-slide-status")
                Spacer(minLength:0)
            }.padding(.horizontal,12).padding(.vertical,7).background(LabPalette.chrome)
        }
        .overlay(alignment:.topLeading){
            PreviewKeyTarget(focus:keys,onCopy:selected != nil && !showPrint ? copySelected:nil,onClear:clearSelection)
                .frame(width:1,height:1).allowsHitTesting(false).accessibilityHidden(true)
        }
        .task(id:request){
            guard let request else{return}
            let u=file
            let bytes=await Task.detached{zipPart(u,request.path,max:OfficePreviewCopy.imageCap)}.value
            guard !Task.isCancelled else{return}
            if let bytes,OfficeImageClipboard.write(bytes,to:PreviewClipboard.board){feedback="已复制图片"}
            else{feedback="无法复制这张图片。"}
            self.request=nil
        }
        .task {
            let u=file
            let items=await Task.detached{OfficePreviewCopy.slides(u)}.value
            guard !Task.isCancelled else{return}
            pages=items;page=items.first
            if items.isEmpty {loading=false}
        }
        .task(id:page){
            guard let page else{return}
            current=nil;loading=true;clearSelection()
            let u=file
            let scene=await Task.detached{OfficePreviewCopy.slideScene(u,page:page)}.value
            guard !Task.isCancelled else{return}
            current=scene;loading=false
        }
    }
    var footer:String{
        if !feedback.isEmpty{return feedback}
        if showPrint{return "原版页面预览"}
        if loading{return "正在读取页面"}
        if current?.elements.isEmpty != false{return "此页没有支持点选复制的文字框或图片。"}
        return selected != nil ? "已选中 · ⌘C 复制" : "单击选中 · ⌘C 或右键复制"
    }
    private func slide(_ scene:OfficeSlideScene,scale:Double)->some View{
        let width=scene.size.width*scale,height=scene.size.height*scale
        return ZStack(alignment:.topLeading){
            (color(scene.background) ?? Color.white)
                .frame(width:width,height:height)
                .contentShape(Rectangle()).onTapGesture{clearSelection()}
            // The ring is outside the text box and behind every rendered element.
            // This also protects text from overlapping shapes or adjacent labels.
            if let selected,let item=scene.elements.first(where:{$0.id==selected}) {
                let box=SlideOutlineGeometry.outside(CGRect(x:0,y:0,width:max(1,item.box.width*scale),
                                                            height:max(1,item.box.height*scale)))
                RoundedRectangle(cornerRadius:3)
                    .strokeBorder(LabPalette.accent.opacity(0.92),lineWidth:SlideOutlineGeometry.lineWidth)
                    .frame(width:box.width,height:box.height)
                    .rotationEffect(.degrees(item.rotation))
                    .position(x:item.box.midX*scale,y:item.box.midY*scale)
                    .allowsHitTesting(false).accessibilityHidden(true)
            }
            ZStack(alignment:.topLeading){
                ForEach(scene.elements){item in
                    element(item,scale:scale).frame(width:max(1,item.box.width*scale),height:max(1,item.box.height*scale))
                        .rotationEffect(.degrees(item.rotation))
                        .position(x:item.box.midX*scale,y:item.box.midY*scale)
                }
            }.frame(width:width,height:height).clipped()
        }.frame(width:width,height:height)
            .overlay(Rectangle().strokeBorder(.black.opacity(0.16),lineWidth:1).allowsHitTesting(false))
            .shadow(color:.black.opacity(0.18),radius:9,y:3)
    }
    @ViewBuilder private func element(_ item:OfficeSlideElement,scale:Double)->some View{
        switch item.content {
        case .text(let text,let pt,let ink,let align):
            let horizontal:Alignment=align=="ctr" ? .top : (align=="r" ? .topTrailing : .topLeading)
            let font=max(4,min(140,pt*12700*scale))
            Button {
                select(item.id)
            } label:{
                Text(text).font(.system(size:font))
                    .multilineTextAlignment(align=="ctr" ? .center : (align=="r" ? .trailing : .leading))
                    .foregroundStyle(color(ink) ?? Color.black)
                    .padding(.horizontal,min(5,font/4))
                    .frame(maxWidth:.infinity,maxHeight:.infinity,alignment:horizontal)
                    .background(color(item.fill) ?? .clear)
                    .contentShape(Rectangle()).clipped()
            }.buttonStyle(.plain).accessibilityLabel("文字："+text)
                .accessibilityAddTraits(selected==item.id ? .isSelected : [])
                .help("单击选中，按 ⌘C 复制")
                .contextMenu{Button("复制"){select(item.id);copySelected()}}
        case .image(let source):
            ClickCopyBitmap(url:file,item:source,selected:selected==item.id,
                            onSelect:{select(item.id)},onCopy:{select(item.id);copySelected()})
        }
    }
    private func select(_ id:Int){
        if selected != id{request=nil}
        selected=id;feedback="";keys.focus()
    }
    private func clearSelection(){selected=nil;request=nil;feedback=""}
    private func copySelected(){
        guard let id=selected,let item=current?.elements.first(where:{$0.id==id}),!showPrint else{return}
        switch item.content {
        case .text(let text,_,_,_):
            feedback=PreviewClipboard.text(text) ? "已复制文字":"复制失败，请重试。"
        case .image(let image):
            request=image
        }
    }
    private func color(_ hex:String?)->Color?{
        guard let hex,let v=UInt32(hex,radix:16) else{return nil}
        return Color(red:Double((v>>16)&255)/255,green:Double((v>>8)&255)/255,blue:Double(v&255)/255)
    }
}
struct ClickCopyBitmap:View {
    let url:URL
    let item:OfficeCopyImage
    let selected:Bool
    let onSelect:()->Void
    let onCopy:()->Void
    @LabState private var thumbnail:CGImage?=nil
    init(url:URL,item:OfficeCopyImage,selected:Bool,onSelect:@escaping ()->Void,onCopy:@escaping ()->Void){
        self.url=url;self.item=item;self.selected=selected;self.onSelect=onSelect;self.onCopy=onCopy
    }
    var body:some View{
        Button(action:onSelect){
            Group{
                if let thumbnail{Image(decorative:thumbnail,scale:1).resizable().scaledToFit()}
                else{Image(systemName:"photo").foregroundStyle(.secondary)}
            }.frame(maxWidth:.infinity,maxHeight:.infinity)
                .contentShape(Rectangle())
        }.buttonStyle(.plain).accessibilityLabel("图片："+item.name)
            .accessibilityAddTraits(selected ? .isSelected : [])
            .help("单击选中，按 ⌘C 复制")
            .contextMenu{Button("复制",action:onCopy)}
            .task(id:item){
                let file=url,path=item.path
                let thumb=await Task.detached{()->CGImage? in
                    guard let bytes=zipPart(file,path,max:OfficePreviewCopy.imageCap),
                          let source=CGImageSourceCreateWithData(bytes as CFData,nil) else{return nil}
                    let options=[kCGImageSourceCreateThumbnailFromImageAlways:true,
                                 kCGImageSourceThumbnailMaxPixelSize:1100,
                                 kCGImageSourceCreateThumbnailWithTransform:true] as CFDictionary
                    return CGImageSourceCreateThumbnailAtIndex(source,0,options)
                }.value
                guard !Task.isCancelled else{return}
                thumbnail=thumb
            }
    }
}
