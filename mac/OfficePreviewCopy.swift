import Foundation

struct PreviewCopyRange {
    let rows:ClosedRange<Int>
    let columns:ClosedRange<Int>
    init(_ r:Int,_ c:Int,_ endRow:Int,_ endColumn:Int){
        rows=min(r,endRow)...max(r,endRow);columns=min(c,endColumn)...max(c,endColumn)
    }
    func contains(_ row:Int,_ column:Int)->Bool{rows.contains(row) && columns.contains(column)}
    func text(_ values:[[String]])->String {
        let r=rows.clamped(to:0...max(0,min(rowLimit,values.count)-1))
        let c=columns.clamped(to:0...(colLimit-1))
        return r.map{i in c.map{j in
            let value=values.indices.contains(i) && values[i].indices.contains(j) ? values[i][j] : ""
            guard value.contains(where:{"\t\r\n\"".contains($0)}) || value.contains("\r\n") else{return value}
            return "\""+value.replacingOccurrences(of:"\"",with:"\"\"")+"\""
        }.joined(separator:"\t")}.joined(separator:"\n")
    }
}

struct OfficeCopyPage:Identifiable,Hashable{
    let title:String
    let part:String
    var id:String{part}
}
struct OfficeCopyImage:Identifiable,Hashable{
    let path:String
    var id:String{path}
    var name:String{String(path.split(separator:"/").last ?? "")}
}
struct OfficeCopyContent {
    var text:String=""
    var images:[OfficeCopyImage]=[]
    var limited=false
}
enum OfficePreviewCopy {
    static let imageCap=12_000_000
    private static let drawNS:Set<String>=["http://schemas.openxmlformats.org/drawingml/2006/main","http://purl.oclc.org/ooxml/drawingml/main"]
    private static let pptNS:Set<String>=["http://schemas.openxmlformats.org/presentationml/2006/main","http://purl.oclc.org/ooxml/presentationml/main"]
    private static let relNS:Set<String>=["http://schemas.openxmlformats.org/package/2006/relationships","http://purl.oclc.org/ooxml/package/relationships"]
    private static let docNS:Set<String>=["http://schemas.openxmlformats.org/wordprocessingml/2006/main","http://purl.oclc.org/ooxml/wordprocessingml/main"]
    static func path(_ target:String,from source:String,under folder:String)->String?{
        var segments=target.hasPrefix("/") ? [] : source.split(separator:"/").dropLast().map(String.init)
        guard let name=target.removingPercentEncoding,!name.isEmpty else{return nil}
        for part in name.split(separator:"/"){
            if part=="."{continue}
            if part==".."{guard !segments.isEmpty else{return nil};segments.removeLast();continue}
            guard part.range(of:"^[A-Za-z0-9_.-]+$",options:.regularExpression) != nil,
                  !part.hasPrefix("-") else{return nil}
            segments.append(String(part))
        }
        let resolved=segments.joined(separator:"/")
        return resolved.hasPrefix(folder) && resolved.count <= 220 ? resolved:nil
    }
    private static func elements(_ url:URL,_ member:String)->XMLElement?{
        guard let bytes=zipPart(url,member,max:4_000_000) else{return nil}
        let bom=Array(bytes.prefix(2))
        let encoding:String.Encoding=(bom==[0xff,0xfe] || bom==[0xfe,0xff]) ? .utf16:.utf8
        guard let content=String(data:bytes,encoding:encoding),!content.contains("\0"),!content.contains("<!DOCTYPE"),
              let xml=try? XMLDocument(data:bytes,options:[.nodeLoadExternalEntitiesNever]) else{return nil}
        return xml.rootElement()
    }
    private static func descendants(_ node:XMLElement,_ level:Int=0)->[XMLElement]{
        guard level<60 else{return []}
        return [node]+(node.children ?? []).compactMap{$0 as? XMLElement}.flatMap{descendants($0,level+1)}
    }
    private static func attr(_ node:XMLElement,_ name:String)->String?{
        node.attribute(forName:name)?.stringValue ?? node.attributes?.first{$0.name==name}?.stringValue
    }
    private static func officeRelAttr(_ node:XMLElement,_ name:String)->String?{
        node.attributes?.first{ attribute in
            guard attribute.localName==name || attribute.name?.split(separator:":").last==Substring(name),
                  let prefix=attribute.name?.split(separator:":").dropLast().first,
                  let uri=node.resolveNamespace(forName:String(prefix)+":"+name)?.stringValue else{return false}
            return ["http://schemas.openxmlformats.org/officeDocument/2006/relationships",
                    "http://purl.oclc.org/ooxml/officeDocument/relationships"].contains(uri)
        }?.stringValue
    }
    private static func relationships(_ url:URL,_ member:String,type:String,under folder:String)->[String:String] {
        guard let slash=member.lastIndex(of:"/") else{return [:]}
        let rel=member[...slash]+"_rels/"+member[member.index(after:slash)...]+".rels"
        guard let root=elements(url,String(rel)),root.localName=="Relationships",relNS.contains(root.uri ?? "") else{return [:]}
        var result:[String:String]=[:],seen=Set<String>()
        for item in (root.children ?? []).compactMap({$0 as? XMLElement}) {
            guard item.localName=="Relationship", relNS.contains(item.uri ?? ""),
                  let id=attr(item,"Id") else{continue}
            guard seen.insert(id).inserted else{result[id]=nil;continue}
            guard attr(item,"TargetMode").map({$0=="Internal"}) ?? true,
                  attr(item,"Type")?.hasSuffix("/"+type)==true,
                  let raw=attr(item,"Target"),let safe=path(raw,from:member,under:folder) else{continue}
            result[id]=safe
        }
        return result
    }
    static func slides(_ url:URL)->[OfficeCopyPage]{
        let member="ppt/presentation.xml"
        guard let root=elements(url,member),root.localName=="presentation",pptNS.contains(root.uri ?? "") else{return []}
        let map=relationships(url,member,type:"slide",under:"ppt/slides/")
        guard let list=root.children?.compactMap({$0 as? XMLElement}).first(where:{$0.localName=="sldIdLst" && pptNS.contains($0.uri ?? "")}) else{return []}
        return (list.children ?? []).compactMap{$0 as? XMLElement}.filter{$0.localName=="sldId" && pptNS.contains($0.uri ?? "")}.prefix(300).enumerated().compactMap{i,node in
            guard let id=officeRelAttr(node,"id"),let part=map[id],part.hasSuffix(".xml") else{return nil}
            return OfficeCopyPage(title:"第 \(i+1) 页",part:part)
        }
    }
    static func content(_ url:URL,page:OfficeCopyPage)->OfficeCopyContent?{
        let word=page.part=="word/document.xml"
        let ns=word ? docNS:drawNS
        guard let root=elements(url,page.part),
              word ? root.localName=="document" && docNS.contains(root.uri ?? "") : root.localName=="sld" && pptNS.contains(root.uri ?? "") else{return nil}
        let items=descendants(root)
        var text="",limited=false
        for paragraph in items where paragraph.localName=="p" && ns.contains(paragraph.uri ?? "") {
            let line=descendants(paragraph).dropFirst().compactMap{e -> String? in
                guard ns.contains(e.uri ?? "") else{return nil}
                switch e.localName{case "t":return e.stringValue;case "br","cr":return "\n";case "tab":return "\t";default:return nil}
            }.joined()
            if line.isEmpty{continue}
            if text.utf8.count+line.utf8.count+1>250_000 {limited=true;break}
            if !text.isEmpty{text+="\n"}
            text+=line
        }
        let map=relationships(url,page.part,type:"image",under:word ? "word/media/":"ppt/media/")
        var seen=Set<String>(),images:[OfficeCopyImage]=[]
        for item in items where item.localName=="blip" && drawNS.contains(item.uri ?? "") {
            guard let id=officeRelAttr(item,"embed"),let part=map[id],image(part),seen.insert(part).inserted else{continue}
            if images.count==60{limited=true;break}
            images.append(.init(path:part))
        }
        return .init(text:text,images:images,limited:limited)
    }
    private static func image(_ member:String)->Bool{
        ["png","jpeg","jpg","gif","tif","tiff","webp","bmp","heic"].contains((member as NSString).pathExtension.lowercased())
    }
    static func workbookImages(_ url:URL)->OfficeCopyContent?{
        guard let entries=zipPreviewOutput(["-Z1",url.path],max:1_500_000)
            .flatMap({String(data:$0,encoding:.utf8)}) else{return nil}
        let media=entries.split(whereSeparator:\.isNewline).compactMap{ member -> OfficeCopyImage? in
            let p=String(member)
            guard path("/"+p,from:"xl/workbook.xml",under:"xl/media/")==p,image(p) else{return nil}
            return .init(path:p)
        }
        var seen=Set<String>()
        let unique=media.filter{seen.insert($0.path).inserted}
        return .init(images:Array(unique.prefix(60)),limited:unique.count>60)
    }
}

func verifyOfficePreviewCopyFixture(_ dir:URL)throws {
    let ppt=dir.appendingPathComponent("复制预览.pptx")
    let pages=OfficePreviewCopy.slides(ppt)
    guard pages.map({$0.part})==["ppt/slides/slide2.xml","ppt/slides/slide1.xml"],
          let p=OfficePreviewCopy.content(ppt,page:pages[0]),
          p.text=="第乙页｜批次 0007\n第二段",
          p.images.map({$0.path})==["ppt/media/image1.png"],
          let png=zipPart(ppt,p.images[0].path),png.prefix(8)==Data([137,80,78,71,13,10,26,10]),
          let q=OfficePreviewCopy.content(ppt,page:pages[1]),q.text=="第甲页",q.images.isEmpty
    else{throw ReadIssue("PPT 顺序、文字或可复制图片不符："+String(describing:pages))}
    let folder=FileManager.default.temporaryDirectory.appendingPathComponent("labarchive-single-"+UUID().uuidString,isDirectory:true)
    defer{try? FileManager.default.removeItem(at:folder)}
    guard let one=OfficePreviewCopy.singleSlideCopy(ppt,index:0,folder:folder),
          OfficePreviewCopy.slides(one).map({$0.part})==["ppt/slides/slide2.xml"],
          OfficePreviewCopy.content(one,page:pages[0])?.text=="第乙页｜批次 0007\n第二段"
    else{throw ReadIssue("单页副本的页面或内容不符")}
    let x=dir.appendingPathComponent("复制预览.xlsx")
    guard let first=sheetList(x).first,let grid=xlsxPreview(x,first),
          grid.display[1][1]=="缓存：113",grid.display[1][2]=="=A1",
          PreviewCopyRange(2,2,0,0).text(grid.copy)=="编号\t数值\t公式\n0007\t113\t\n\t\"带\t分隔符\"\t尾",
          OfficePreviewCopy.workbookImages(x)?.images.map({$0.path})==["xl/media/image1.png"]
    else{throw ReadIssue("XLSX 复制矩形、编号、缓存公式或图片不符")}
    let doc=dir.appendingPathComponent("复制预览.docx")
    guard let word=OfficePreviewCopy.content(doc,page:.init(title:"正文",part:"word/document.xml")),
          word.text=="可选文字\n第二段",word.images.map({$0.path})==["word/media/image1.png"],
          OfficePreviewCopy.path("../../外部.png",from:"ppt/slides/slide2.xml",under:"ppt/media/")==nil,
          OfficePreviewCopy.path("../media/image%2a.png",from:"ppt/slides/slide2.xml",under:"ppt/media/")==nil
    else{throw ReadIssue("DOCX 文字、图片或包内边界不符")}
    print("PASS read-only PPTX slide order, text and embedded bitmap; XLSX rectangles, identifiers, cached values, empty cells and images; DOCX text and image; external links ignored")
}

struct OfficeSlideElement:Identifiable{
    enum Content{case text(String),table(String),image(OfficeCopyImage)}
    let id:Int
    let box:CGRect
    let rotation:Double
    let content:Content
}
struct OfficeSlideScene{
    let size:CGSize
    let elements:[OfficeSlideElement]
    let approximate:Bool
}
struct OfficeSheetPicture:Identifiable{
    let id:Int
    let file:OfficeCopyImage
    // Units are grid cells, allowing scale to follow the visible grid.
    let box:CGRect
}
extension OfficePreviewCopy {
    private static let sheetDrawingNS:Set<String>=["http://schemas.openxmlformats.org/drawingml/2006/spreadsheetDrawing",
                                                  "http://purl.oclc.org/ooxml/drawingml/spreadsheetDrawing"]
    private static func kids(_ n:XMLElement,_ local:String,ns:Set<String>)->[XMLElement]{
        (n.children ?? []).compactMap{$0 as? XMLElement}.filter{$0.localName==local && ns.contains($0.uri ?? "")}
    }
    private static func num(_ n:XMLElement?,_ key:String)->Double?{
        guard let n,let v=attr(n,key).flatMap(Double.init),v.isFinite,abs(v)<1_000_000_000 else{return nil}
        return v
    }
    private static func rect(_ t:XMLElement,offset:String="off",extent:String="ext")->CGRect?{
        let o=kids(t,offset,ns:drawNS).first,e=kids(t,extent,ns:drawNS).first
        guard let x=num(o,"x"),let y=num(o,"y"),let w=num(e,"cx"),let h=num(e,"cy"),w>0,h>0 else{return nil}
        return CGRect(x:x,y:y,width:w,height:h)
    }
    private static func transform(_ shape:XMLElement)->XMLElement? {
        if shape.localName=="graphicFrame" {return kids(shape,"xfrm",ns:pptNS).first}
        return kids(shape,"spPr",ns:pptNS).first.flatMap{kids($0,"xfrm",ns:drawNS).first}
    }
    private static func tableText(_ table:XMLElement)->String{
        kids(table,"tr",ns:drawNS).map{ row in
            kids(row,"tc",ns:drawNS).map{ cell in
                let text=descendants(cell).filter{$0.localName=="p" && drawNS.contains($0.uri ?? "")}.map{ p in
                    descendants(p).dropFirst().compactMap{ n -> String? in
                        guard drawNS.contains(n.uri ?? "") else{return nil}
                        if n.localName=="t"{return n.stringValue}
                        if n.localName=="br"{return "\n"}
                        return nil
                    }.joined()
                }.joined(separator:"\n")
                guard text.contains(where:{"\t\r\n\"".contains($0)}) else{return text}
                return "\""+text.replacingOccurrences(of:"\"",with:"\"\"")+"\""
            }.joined(separator:"\t")
        }.joined(separator:"\n")
    }
    private static func placeholder(_ shape:XMLElement)->(String?,String)?{
        guard let ph=descendants(shape).first(where:{$0.localName=="ph" && pptNS.contains($0.uri ?? "")}) else{return nil}
        return (attr(ph,"idx"),attr(ph,"type") ?? "body")
    }
    private static func slideTree(_ node:XMLElement)->XMLElement?{
        kids(node,"cSld",ns:pptNS).first.flatMap{kids($0,"spTree",ns:pptNS).first}
    }
    private static func inherited(_ ph:(String?,String),in root:XMLElement?)->XMLElement?{
        guard let root,let tree=slideTree(root) else{return nil}
        let shapes=kids(tree,"sp",ns:pptNS)
        let matches=shapes.filter { s in
            guard let other=placeholder(s) else{return false}
            if let index=ph.0{return index==other.0}
            return ph.1==other.1 || (ph.1=="ctrTitle" && other.1=="title")
        }
        if let t=matches.compactMap({transform($0)}).first{return t}
        return shapes.first(where:{placeholder($0)?.1==ph.1}).flatMap{transform($0)}
    }
    static func slideScene(_ file:URL,page:OfficeCopyPage)->OfficeSlideScene?{
        guard let deck=elements(file,"ppt/presentation.xml"),
              let s=kids(deck,"sldSz",ns:pptNS).first,
              let w=num(s,"cx"),let h=num(s,"cy"),w>0,h>0,
              let root=elements(file,page.part),root.localName=="sld",pptNS.contains(root.uri ?? ""),
              let tree=slideTree(root) else{return nil}
        let pictureRels=relationships(file,page.part,type:"image",under:"ppt/media/")
        let layoutPath=relationships(file,page.part,type:"slideLayout",under:"ppt/slideLayouts/").values.sorted().first
        let layout=layoutPath.flatMap{elements(file,$0)}
        let master=layoutPath.flatMap{relationships(file,$0,type:"slideMaster",under:"ppt/slideMasters/").values.sorted().first}.flatMap{elements(file,$0)}
        var result:[OfficeSlideElement]=[],approximate=false
        func walk(_ node:XMLElement, origin:CGPoint = .zero, scale:CGSize = .init(width:1,height:1),level:Int=0){
            guard level<12,result.count<100 else{approximate=true;return}
            for shape in (node.children ?? []).compactMap({$0 as? XMLElement}) where pptNS.contains(shape.uri ?? "") {
                if result.count>=100 {approximate=true;break}
                if shape.localName=="grpSp"{
                    if let t=kids(shape,"grpSpPr",ns:pptNS).first.flatMap({kids($0,"xfrm",ns:drawNS).first}),
                       let outer=rect(t),let inner=rect(t,offset:"chOff",extent:"chExt"){
                        let sx=min(1000,outer.width/inner.width)*scale.width,sy=min(1000,outer.height/inner.height)*scale.height
                        walk(shape,origin:.init(x:origin.x+outer.minX*scale.width-inner.minX*sx,
                                                y:origin.y+outer.minY*scale.height-inner.minY*sy),
                             scale:.init(width:sx,height:sy),level:level+1)
                    }else{approximate=true}
                    continue
                }
                guard ["sp","pic","graphicFrame","cxnSp"].contains(shape.localName ?? "") else{continue}
                guard let t=transform(shape) ?? placeholder(shape).flatMap({inherited($0,in:layout) ?? inherited($0,in:master)}),
                      let r=rect(t) else{approximate=true;continue}
                let b=CGRect(x:origin.x+r.minX*scale.width,y:origin.y+r.minY*scale.height,width:r.width*scale.width,height:r.height*scale.height)
                guard b.width.isFinite,b.height.isFinite,b.width<=w*3,b.height<=h*3,
                      b.intersects(CGRect(x:0,y:0,width:w,height:h)) else{approximate=true;continue}
                let rot=(num(t,"rot") ?? 0)/60_000
                let content:OfficeSlideElement.Content
                if shape.localName=="pic"{
                    let blip=descendants(shape).first{$0.localName=="blip" && drawNS.contains($0.uri ?? "")}
                    guard let blip,let id=officeRelAttr(blip,"embed"),let path=pictureRels[id],image(path) else{approximate=true;continue}
                    if descendants(shape).contains(where:{$0.localName=="srcRect" && !($0.attributes ?? []).isEmpty}){approximate=true}
                    content = .image(.init(path:path))
                }else if shape.localName=="sp",let body=kids(shape,"txBody",ns:pptNS).first{
                    let paragraphs=kids(body,"p",ns:drawNS)
                    let text=paragraphs.map{ p in
                        descendants(p).dropFirst().compactMap{ n -> String? in
                            guard drawNS.contains(n.uri ?? "") else{return nil}
                            if n.localName=="t"{return n.stringValue}
                            if n.localName=="br"{return "\n"}
                            return nil
                        }.joined()
                    }.joined(separator:"\n")
                    guard !text.trimmingCharacters(in:.whitespacesAndNewlines).isEmpty,text.utf8.count<=100_000 else{continue}
                    content = .text(text)
                }else if shape.localName=="graphicFrame",let table=descendants(shape).first(where:{$0.localName=="tbl" && drawNS.contains($0.uri ?? "")}){
                    let text=tableText(table)
                    guard !text.isEmpty,text.utf8.count<=100_000 else{continue}
                    content = .table(text)
                }else{approximate=true;continue}
                result.append(.init(id:result.count,box:b,rotation:rot,content:content))
            }
        }
        walk(tree)
        return .init(size:.init(width:w,height:h),elements:result,approximate:approximate)
    }

    // 只保留第 index 页的副本，交给系统渲染单页底图；原文件不改动。
    static func singleSlideCopy(_ file:URL,index:Int,folder:URL)->URL?{
        guard let bytes=zipPart(file,"ppt/presentation.xml",max:4_000_000),
              let document=try? XMLDocument(data:bytes,options:[.nodeLoadExternalEntitiesNever]),
              let root=document.rootElement(),
              root.localName=="presentation",pptNS.contains(root.uri ?? ""),
              let list=kids(root,"sldIdLst",ns:pptNS).first else{return nil}
        let slides=kids(list,"sldId",ns:pptNS)
        guard slides.indices.contains(index) else{return nil}
        for (i,node) in slides.enumerated() where i != index {node.detach()}
        let copy=folder.appendingPathComponent("slide.pptx")
        let parts=folder.appendingPathComponent("ppt",isDirectory:true)
        do {
            try FileManager.default.createDirectory(at:parts,withIntermediateDirectories:true)
            try document.xmlData.write(to:parts.appendingPathComponent("presentation.xml"))
            try FileManager.default.copyItem(at:file,to:copy)
        } catch {return nil}
        let zip=Process()
        zip.executableURL=URL(fileURLWithPath:"/usr/bin/zip")
        zip.arguments=["-q","-X",copy.path,"ppt/presentation.xml"]
        zip.currentDirectoryURL=folder
        zip.standardOutput=FileHandle.nullDevice;zip.standardError=FileHandle.nullDevice
        do { try zip.run() } catch {return nil}
        zip.waitUntilExit()
        return zip.terminationStatus==0 ? copy:nil
    }
    static func sheetPictures(_ url:URL,sheet:XSheet)->[OfficeSheetPicture] {
        let drawings=relationships(url,sheet.path,type:"drawing",under:"xl/drawings/")
        var result:[OfficeSheetPicture]=[]
        for part in Set(drawings.values).sorted().prefix(6){
            guard let root=elements(url,part),root.localName=="wsDr",sheetDrawingNS.contains(root.uri ?? "") else{continue}
            let media=relationships(url,part,type:"image",under:"xl/media/")
            func marker(_ anchor:XMLElement,_ key:String)->CGPoint?{
                guard let n=kids(anchor,key,ns:sheetDrawingNS).first else{return nil}
                func m(_ key:String)->Double?{
                    kids(n,key,ns:sheetDrawingNS).first?.stringValue.flatMap(Double.init).flatMap{$0.isFinite && abs($0)<=300_000_000 ? $0:nil}
                }
                guard let c=m("col"),let r=m("row") else{return nil}
                return CGPoint(x:c+(m("colOff") ?? 0)/(154*9525),y:r+(m("rowOff") ?? 0)/(29*9525))
            }
            for a in (root.children ?? []).compactMap({$0 as? XMLElement}) where sheetDrawingNS.contains(a.uri ?? "") {
                if result.count==30{return result}
                guard let from=marker(a,"from"),from.x>=0,from.y>=0,from.x<Double(colLimit),from.y<Double(rowLimit),
                      let pic=kids(a,"pic",ns:sheetDrawingNS).first,
                      let blip=descendants(pic).first(where:{$0.localName=="blip" && drawNS.contains($0.uri ?? "")}),
                      let id=officeRelAttr(blip,"embed"),let path=media[id],image(path) else{continue}
                let to=marker(a,"to")
                let e=kids(a,"ext",ns:sheetDrawingNS).first
                let width=to.map{$0.x-from.x} ?? ((num(e,"cx") ?? 1_466_850)/(154*9525))
                let height=to.map{$0.y-from.y} ?? ((num(e,"cy") ?? 552_450)/(29*9525))
                guard width>0,height>0 else{continue}
                let box=CGRect(x:from.x,y:from.y,width:min(width,Double(colLimit)-from.x),height:min(height,Double(rowLimit)-from.y))
                result.append(.init(id:result.count,file:.init(path:path),box:box))
            }
        }
        return result
    }
}


enum SlideOutlineGeometry {
    static let lineWidth:CGFloat=1.25
    static let gap:CGFloat=2
    static func outside(_ content:CGRect)->CGRect{
        content.insetBy(dx:-(gap+lineWidth),dy:-(gap+lineWidth))
    }
    static func verify()throws{
        for size in [CGSize(width:1,height:1),CGSize(width:86,height:17),CGSize(width:700,height:300)] {
            let content=CGRect(origin:CGPoint(x:17,y:9),size:size)
            let inner=outside(content).insetBy(dx:lineWidth,dy:lineWidth)
            guard content.minX-inner.minX==gap,content.minY-inner.minY==gap,
                  inner.maxX-content.maxX==gap,inner.maxY-content.maxY==gap else{
                throw ReadIssue("选框线未完全避开内容矩形")
            }
        }
    }
}
