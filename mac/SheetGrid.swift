import AppKit
import SwiftUI

struct GridPoint: Equatable {
    var r: Int
    var c: Int
    static let zero = Self(r: 0, c: 0)
    var key: String { ArchiveGridAddress.column(c) + String(r+1) }
    init(r: Int, c: Int) { self.r = min(4999,max(0,r)); self.c = min(127,max(0,c)) }
    init?(_ key: String) {
        guard let (r,c) = ArchiveGridAddress.parse(key.trimmingCharacters(in:.whitespaces).uppercased()),
              r < 5000, c < 128 else { return nil }
        self.init(r:r,c:c)
    }
}

enum SheetFill {
    static func translated(_ text: String, rows: Int, columns: Int) -> String? {
        guard text.hasPrefix("=") else { return text }
        // Only translate ordinary same-sheet A1 references; don't guess at named,
        // structured, spilled, external, or cross-sheet references.
        guard !text.contains(where:{"![]#".contains($0)}),
              let rx = try? NSRegularExpression(pattern:#""(?:[^"]|"")*"|(?<![A-Za-z0-9_.])([$]?)([A-Za-z]{1,3})([$]?)([1-9][0-9]{0,6})(?![A-Za-z0-9_.]|\s*\()"#)
        else { return nil }
        let ns=text as NSString
        let out=NSMutableString(string:text)
        for m in rx.matches(in:text,range:NSRange(location:0,length:ns.length)).reversed() where m.range(at:1).location != NSNotFound {
            let ac=ns.substring(with:m.range(at:1)), ar=ns.substring(with:m.range(at:3))
            guard let (r,c)=ArchiveGridAddress.parse((ns.substring(with:m.range(at:2))+ns.substring(with:m.range(at:4))).uppercased()) else { return nil }
            let rr=r+(ar.isEmpty ? rows:0), cc=c+(ac.isEmpty ? columns:0)
            guard (0..<1048576).contains(rr),(0..<16384).contains(cc) else{return nil}
            out.replaceCharacters(in:m.range,with:ac+ArchiveGridAddress.column(cc)+ar+String(rr+1))
        }
        return out as String
    }
}

enum GridCommand { case copy, cut, paste, clear, undo, redo, fillDown, fillRight, find, goto, save, saveCopy, bold }
final class GridBridge {
    weak var grid: SheetGrid?
    weak var formulaField:NSTextField?
    func run(_ command: GridCommand) { grid?.command(command) }
    func jump(_ text:String) -> Bool { grid?.jump(text) ?? false }
    func refreshFocus() { guard let grid else{return};grid.window?.makeFirstResponder(grid) }
}

struct NativeSheetGrid: NSViewRepresentable {
    let bridge: GridBridge
    var id: String
    var values: [String:String]
    var workbook: Bool
    var sheetName: String
    var tables:[String:[String:String]]
    var writable: Bool
    var filteredRows: [Int]?
    var readFormat: (String)->CellLook
    var selected: (String,String,String)->Void
    var flush: ()->Bool
    var validate: ([String:String])->Bool
    var cellWritable: (String)->Bool
    var edit: ([String:String])->Void
    var onCommand: (GridCommand)->Void
    var onMessage: (String)->Void
    func makeNSView(context: Context) -> NSScrollView {
        let scroll=NSScrollView()
        scroll.hasVerticalScroller=true;scroll.hasHorizontalScroller=true;scroll.autohidesScrollers=true
        scroll.borderType = .noBorder
        let canvas=SheetGrid(frame:NSRect(x:0,y:0,width:42+128*104,height:26+5000*24))
        scroll.documentView=canvas
        bridge.grid=canvas
        canvas.bridge=bridge
        scroll.contentView.postsBoundsChangedNotifications=true
        canvas.observe(scroll.contentView)
        context.coordinator.canvas=canvas
        return scroll
    }
    func makeCoordinator()->GridCoordinator{GridCoordinator()}
    func updateNSView(_ view:NSScrollView,context:Context) {
        guard let canvas=context.coordinator.canvas else{return}
        let changed=canvas.sheet != id
        let filteringChanged=canvas.filteredRows != filteredRows
        canvas.sheet=id; canvas.writable=writable && filteredRows==nil; canvas.workbook=workbook
        if filteringChanged {canvas.updateVisualRows(filteredRows)}
        if canvas.data != values || canvas.tables != tables || changed {
            canvas.name=sheetName;canvas.tables=tables
            canvas.data=values
            if workbook { canvas.formulaCount=values.values.lazy.filter{$0.hasPrefix("=")}.count }
            canvas.memo=[:]
        }
        canvas.readFormat=readFormat;canvas.selected=selected;canvas.flush=flush;canvas.validate=validate;canvas.cellWritable=cellWritable;canvas.edit=edit;canvas.onCommand=onCommand;canvas.msg=onMessage
        if changed { canvas.cancelInput();canvas.setPoint(.zero,extending:false,notify:false,reveal:false); view.contentView.scroll(to:.zero);view.reflectScrolledClipView(view.contentView) }
        if filteringChanged && !changed {
            canvas.setPoint(filteredRows == nil ? .zero:.init(r:filteredRows?.first ?? 0,c:canvas.point.c),extending:false,notify:false,reveal:false)
            view.contentView.scroll(to:.zero);view.reflectScrolledClipView(view.contentView)
        }
        canvas.needsDisplay=true
    }
}

final class GridCoordinator { weak var canvas: SheetGrid? }
final class SheetGrid: NSView, NSTextFieldDelegate {
    let h:CGFloat=24, w:CGFloat=104, left:CGFloat=42, top:CGFloat=26
    var point=GridPoint.zero, end=GridPoint.zero, sheet:String?
    var name:String="",tables:[String:[String:String]]=[:]
    var data:[String:String]=[:], workbook=false, writable=false, formulaCount=0, memo:[String:String]=[:]
    var selected: (String,String,String)->Void = {_,_,_ in}
    var flush: ()->Bool = {true}
    var validate: ([String:String])->Bool = {_ in true}
    var cellWritable: (String)->Bool = {_ in true}
    var edit: ([String:String])->Void = {_ in}
    var readFormat: (String)->CellLook = {_ in .init()}
    var onCommand: (GridCommand)->Void = {_ in}, msg: (String)->Void = {_ in}
    var token:NSObjectProtocol?
    weak var bridge:GridBridge?
    var keyMonitor:Any?
    var referencePick:GridFormulaPick?
    var pointsOverride:Bool?
    var pointingByMouse=false
    var updatingPointText=false
    var activeFormulaEditor:NSTextView? {
        guard let responder=window?.firstResponder as? NSTextView,
              input?.currentEditor() === responder || bridge?.formulaField?.currentEditor() === responder,
              responder.string.hasPrefix("="), workbook,writable
        else{return nil}
        return responder
    }
    var input:NSTextField?
    var filteredRows:[Int]?=nil
    var rowPositions:[Int:Int]=[:]
    var rowCount:Int{filteredRows?.count ?? 5000}
    func updateVisualRows(_ rows:[Int]?) {
        filteredRows=rows
        rowPositions=rows.map{Dictionary(uniqueKeysWithValues:$0.enumerated().map{($0.element,$0.offset)})} ?? [:]
        frame.size.height=top+CGFloat(rowCount)*h
    }
    func rowAt(_ slot:Int)->Int {let i=min(max(0,slot),max(0,rowCount-1));return filteredRows?[i] ?? i}
    func slotOf(_ row:Int)->Int? {filteredRows == nil ? row:rowPositions[row]}
    var dragHeader:Int=0
    var extendingDrag=false
    var preventEnd=false
    var insideCopied:[String:String]?=nil
    var clipboardGeneration:Int = -1
    override var isFlipped:Bool{true}
    override var acceptsFirstResponder:Bool{true}
    override func becomeFirstResponder()->Bool{needsDisplay=true;return true}
    override func resignFirstResponder()->Bool{needsDisplay=true;return true}
    deinit{
        if let token{NotificationCenter.default.removeObserver(token)}
        if let keyMonitor{NSEvent.removeMonitor(keyMonitor)}
    }
    override func viewDidMoveToWindow(){
        super.viewDidMoveToWindow()
        if let keyMonitor{NSEvent.removeMonitor(keyMonitor);self.keyMonitor=nil}
        if window != nil {
            keyMonitor=NSEvent.addLocalMonitorForEvents(matching:.keyDown){[weak self] e in
                guard let self,e.window===self.window else{return e}
                return self.pointingKey(e) ? nil:e
            }
        }
    }
    func resetPointPick(){
        guard !updatingPointText else{return}
        referencePick=nil;pointsOverride=nil;pointingByMouse=false;needsDisplay=true
    }
    func canPoint(_ editor:NSTextView)->Bool {
        if editor.hasMarkedText(){return false}
        if let pointsOverride{return pointsOverride}
        if referencePick != nil{return true}
        return FormulaPointing.expectsReference(editor.string,editor.selectedRange().location)
    }
    func writeReference(_ next:GridFormulaPick,in editor:NSTextView,scroll:Bool=true) {
        let address=FormulaPointing.reference(next.anchor,next.tip,next.lock)
        let range=NSRange(location:next.start,length:next.length)
        guard range.location+range.length<=editor.string.utf16.count,range.location>0 else{return}
        updatingPointText=true
        // Update the actual field editor and emit its normal edit notification.
        // SwiftUI's draft gets the same text but never commits on a reference pick.
        if editor.shouldChangeText(in:range,replacementString:address) {
            editor.textStorage?.replaceCharacters(in:range,with:address)
            editor.setSelectedRange(NSRange(location:next.start+address.utf16.count,length:0))
            editor.didChangeText()
            var fresh=next;fresh.length=address.utf16.count
            referencePick=fresh
            if scroll{show(next.tip)}
            needsDisplay=true
            setAccessibilityValue(point.key+" 公式引用 "+address)
        }
        updatingPointText=false
    }
    func rangeEdge(_ p:GridPoint,_ dr:Int,_ dc:Int)->GridPoint {
        func step(_ k:GridPoint)->GridPoint{.init(r:k.r+dr,c:k.c+dc)}
        func filled(_ k:GridPoint)->Bool{!(data[k.key] ?? "").isEmpty}
        var from=p,next=step(p)
        if filled(from) && filled(next) {
            while next != from && filled(next){from=next;next=step(from)}
        }else{
            while next != from {
                from=next
                if filled(from){break}
                next=step(from)
            }
        }
        return from
    }
    func pointingKey(_ event:NSEvent)->Bool {
        guard let editor=activeFormulaEditor else{return false}
        let code=event.keyCode,flags=event.modifierFlags
        if code==120 {
            let enabled = !canPoint(editor)
            if !enabled {referencePick=nil;needsDisplay=true}
            pointsOverride=enabled
            return true
        }
        if code==118, var now=referencePick {
            now.lock=(now.lock+1)%4
            writeReference(now,in:editor,scroll:false);return true
        }
        guard canPoint(editor),!flags.contains(.option),
              let step:[Int] = [123:[0,-1],124:[0,1],125:[1,0],126:[-1,0]][Int(code)] else{
            // Editing keys should behave normally and stop extending the old reference.
            if code != 118 && code != 53 {resetPointPick()}
            return false
        }
        let shift=flags.contains(.shift),r=step[0],c=step[1]
        let previous=referencePick?.tip ?? point
        let next=flags.contains(.command) || flags.contains(.control) ? rangeEdge(previous,r,c):GridPoint(r:previous.r+r,c:previous.c+c)
        let selection=editor.selectedRange()
        var pick=referencePick ?? GridFormulaPick(start:selection.location,length:selection.length,anchor:shift ? point:next,tip:next)
        if !shift{pick.anchor=next};pick.tip=next
        writeReference(pick,in:editor)
        return true
    }
    func pickPoint(_ p:GridPoint,in editor:NSTextView,extending:Bool) {
        guard slotOf(p.r) != nil else{return}
        let selection=editor.selectedRange()
        var pick=referencePick ?? GridFormulaPick(start:selection.location,length:selection.length,anchor:p,tip:p)
        if !extending {pick.anchor=p}
        pick.tip=p
        writeReference(pick,in:editor)
    }
    func observe(_ clip:NSClipView){
        token=NotificationCenter.default.addObserver(forName:NSView.boundsDidChangeNotification,object:clip,queue:nil){[weak self] _ in
            self?.needsDisplay=true
        }
        setAccessibilityElement(true);setAccessibilityRole(.table);setAccessibilityLabel("工作表网格，可用方向键选格，F2 编辑")
    }
    var rect: (Int,Int,Int,Int) { (min(point.r,end.r),max(point.r,end.r),min(point.c,end.c),max(point.c,end.c)) }
    var label:String {point == end ? point.key : GridPoint(r:rect.0,c:rect.2).key+":"+GridPoint(r:rect.1,c:rect.3).key}
    func cellRect(_ r:Int,_ c:Int)->NSRect {NSRect(x:left+CGFloat(c)*w,y:top+CGFloat(slotOf(r) ?? -100)*h,width:w,height:h)}
    var stats:String {
        let b=rect
        guard (b.1-b.0+1)*(b.3-b.2+1)<=10000 else {return "\(b.1-b.0+1) 行 × \(b.3-b.2+1) 列"}
        var count=0,num=0,sum=0.0
        for r in b.0...b.1 {for c in b.2...b.3 {
            let key=GridPoint(r:r,c:c).key
            if let v=data[key],!v.isEmpty {count+=1;if !(workbook && v.hasPrefix("'")),let n=Double(display(key)),n.isFinite {num+=1;sum+=n}}
        }}
        if num>0 && sum.isFinite {return "计数 \(count)    平均值 \(String(format:"%.8g",sum/Double(num)))    求和 \(String(format:"%.8g",sum))"}
        return "计数 \(count)"
    }
    func display(_ key:String)->String {
        let v=data[key] ?? ""
        if workbook && v.hasPrefix("=") {
            if let cached=memo[key]{return cached}
            // Bound synchronous calculation so large formula-heavy sheets still scroll.
            guard data.count<=22000, formulaCount<=1200 else{return v}
            let val=ArchiveFormula.preview(key,cells:data,sheet:name,tables:tables);memo[key]=val;return val
        }
        return workbook ? XLSXFormulaStorage.savedText(v):v
    }
    override func draw(_ dirty:NSRect) {
        let v=visibleRect
        let accent=LabPalette.accentNS
        NSColor.textBackgroundColor.setFill();dirty.fill()
        let rl=max(0,Int(floor((v.minY-top)/h))),rh=min(rowCount-1,Int(floor((v.maxY-top)/h)))
        let cl=max(0,Int(floor((v.minX-left)/w))),ch=min(127,Int(floor((v.maxX-left)/w)))
        guard rl<=rh,cl<=ch else{return}
        let b=rect
        let para=NSMutableParagraphStyle();para.lineBreakMode = .byTruncatingTail
        let numeric=NSMutableParagraphStyle();numeric.lineBreakMode = .byTruncatingTail;numeric.alignment = .right
        let centered=NSMutableParagraphStyle();centered.lineBreakMode = .byClipping;centered.alignment = .center
        func line(_ frame:NSRect,_ header:Bool=false){
            NSColor.labelColor.withAlphaComponent(header ? 0.22:0.12).setStroke()
            let path=NSBezierPath()
            path.move(to:NSPoint(x:frame.minX,y:frame.maxY-0.25))
            path.line(to:NSPoint(x:frame.maxX-0.25,y:frame.maxY-0.25))
            path.line(to:NSPoint(x:frame.maxX-0.25,y:frame.minY))
            path.lineWidth=0.5;path.stroke()
        }
        func write(_ s:String,_ f:NSRect,_ p:NSMutableParagraphStyle,_ color:NSColor,_ size:CGFloat,_ bold:Bool=false) {
            (s as NSString).draw(in:f,withAttributes:[.font:NSFont.systemFont(ofSize:size,weight:bold ? .semibold:.regular),.foregroundColor:color,.paragraphStyle:p])
        }
        NSGraphicsContext.saveGraphicsState()
        NSBezierPath(rect:NSRect(x:v.minX+left,y:v.minY+top,width:max(0,v.width-left),height:max(0,v.height-top))).addClip()
        for slot in rl...rh {let r=rowAt(slot);for c in cl...ch {
            let frame=cellRect(r,c);if !frame.intersects(dirty){continue}
            let key=GridPoint(r:r,c:c).key
            let look=readFormat(key)
            if let color=look.background {color.setFill();frame.fill()}
            if (b.0...b.1).contains(r),(b.2...b.3).contains(c), !(point.r==r && point.c==c) { LabPalette.accentFillNS.setFill();frame.fill() }
            line(frame)
            let s=display(key)
            if !s.isEmpty {
                let one=s.components(separatedBy:.newlines).first ?? s
                let rendered=look.render(one)
                write(rendered,frame.insetBy(dx:5,dy:4),Double(one) == nil ? para:numeric,look.foreground ?? NSColor.labelColor,12,look.bold)
            }
        }}
        if let ref=referencePick {
            let area=cellRect(ref.anchor.r,ref.anchor.c).union(cellRect(ref.tip.r,ref.tip.c))
            LabPalette.referenceFillNS.setFill();area.fill(using:.sourceOver)
            LabPalette.referenceNS.setStroke()
            let box=NSBezierPath(rect:area.insetBy(dx:1,dy:1));box.lineWidth=1.7;box.stroke()
        }
        let region=cellRect(b.0,b.2).union(cellRect(b.1,b.3))
        accent.setStroke();let outline=NSBezierPath(rect:region.insetBy(dx:1,dy:1));outline.lineWidth=1.5;outline.stroke()
        if point != end {let a=NSBezierPath(rect:cellRect(point.r,point.c).insetBy(dx:1,dy:1));a.lineWidth=1.4;a.stroke()}
        if writable {
            let handle=NSRect(x:region.maxX-6,y:region.maxY-6,width:6,height:6)
            NSColor.windowBackgroundColor.setFill();handle.insetBy(dx:-1,dy:-1).fill()
            accent.setFill();handle.fill()
        }
        NSGraphicsContext.restoreGraphicsState()
        func header(_ frame:NSRect,_ s:String,_ active:Bool) {
            NSColor.windowBackgroundColor.setFill();frame.fill()
            if active {LabPalette.accentHeaderNS.setFill();frame.fill()}
            line(frame,true)
            write(s,frame.insetBy(dx:2,dy:5),centered,active ? accent:NSColor.secondaryLabelColor,11,active)
        }
        for slot in rl...rh {let r=rowAt(slot);header(NSRect(x:v.minX,y:top+CGFloat(slot)*h,width:left,height:h),String(r+1),(b.0...b.1).contains(r))}
        for c in cl...ch {header(NSRect(x:left+CGFloat(c)*w,y:v.minY,width:w,height:top),ArchiveGridAddress.column(c),(b.2...b.3).contains(c))}
        header(NSRect(x:v.minX,y:v.minY,width:left,height:top),"◢",false)
    }
    func report(){selected(point.key,label,stats);setAccessibilityValue(label+" "+display(point.key))}
    func setPoint(_ p:GridPoint,extending:Bool,notify:Bool=true,reveal:Bool=true) {
        if !extending {point=p};end=p
        if reveal,slotOf(p.r) != nil { show(p) }
        needsDisplay=true
        if notify{report()}else{setAccessibilityValue(label+" "+display(point.key))}
    }
    func show(_ p:GridPoint) {
        let r=cellRect(p.r,p.c)
        guard let scroll=enclosingScrollView else{return}
        let v=visibleRect
        guard v.width>left+12,v.height>top+12 else{return}
        var o=v.origin
        if r.minX<v.minX+left{o.x=max(0,r.minX-left)}
        else if r.maxX>v.maxX{o.x=r.maxX-v.width}
        if r.minY<v.minY+top{o.y=max(0,r.minY-top)}
        else if r.maxY>v.maxY{o.y=r.maxY-v.height}
        scroll.contentView.scroll(to:o);scroll.reflectScrolledClipView(scroll.contentView)
    }
    func jump(_ text:String)->Bool {
        let parts=text.split(separator:":",omittingEmptySubsequences:false)
        guard (1...2).contains(parts.count),let start=GridPoint(String(parts[0])),
              let finish=GridPoint(String(parts.last!)),slotOf(start.r) != nil,slotOf(finish.r) != nil,commitInput(),flush() else{return false}
        window?.makeFirstResponder(self)
        setPoint(start,extending:false,notify:false)
        setPoint(finish,extending:true,reveal:false)
        return true
    }
    func hit(_ p:NSPoint)->GridPoint {GridPoint(r:rowAt(Int(floor((p.y-top)/h))),c:Int(floor((p.x-left)/w)))}
    var fillOrigin:GridPoint?=nil
    override func mouseDown(with event:NSEvent) {
        if let editor=activeFormulaEditor,canPoint(editor) {
            let p=convert(event.locationInWindow,from:nil),v=visibleRect
            if p.x>=v.minX+left,p.y>=v.minY+top{
                pointingByMouse=true
                pickPoint(hit(p),in:editor,extending:event.modifierFlags.contains(.shift))
                return
            }
        }
        guard commitInput(),flush() else{return}
        window?.makeFirstResponder(self)
        let p=convert(event.locationInWindow,from:nil),v=visibleRect,k=hit(p)
        let b=rect, bottom=cellRect(b.1,b.3)
        extendingDrag=event.modifierFlags.contains(.shift);dragHeader=0;fillOrigin=nil
        if writable && p.x>v.minX+left && p.y>v.minY+top && abs(p.x-bottom.maxX)<6 && abs(p.y-bottom.maxY)<6 {
            fillOrigin=GridPoint(r:b.1,c:b.3);return
        }
        if filteredRows != nil { if p.x>=v.minX+left && p.y>=v.minY+top {setPoint(k,extending:false)};return }
        if p.x<v.minX+left,p.y<v.minY+top {selectAll(nil);return}
        if p.y<v.minY+top {
            dragHeader=1;let start=extendingDrag ? point.c:k.c
            setPoint(.init(r:0,c:start),extending:false,notify:false,reveal:false);setPoint(.init(r:4999,c:k.c),extending:true,reveal:false)
        } else if p.x<v.minX+left {
            dragHeader=2;let start=extendingDrag ? point.r:k.r
            setPoint(.init(r:start,c:0),extending:false,notify:false,reveal:false);setPoint(.init(r:k.r,c:127),extending:true,reveal:false)
        } else {
            setPoint(k,extending:extendingDrag)
            if event.clickCount>1 {beginInput(nil)}
        }
    }
    override func mouseDragged(with event:NSEvent) {
        if pointingByMouse,let editor=activeFormulaEditor {
            let p=convert(event.locationInWindow,from:nil),v=visibleRect
            let q=NSPoint(x:max(v.minX+left+1,p.x),y:max(v.minY+top+1,p.y))
            _=autoscroll(with:event)
            pickPoint(hit(q),in:editor,extending:true)
            return
        }
        guard filteredRows==nil else{return}
        let v=visibleRect,q=convert(event.locationInWindow,from:nil)
        let k=hit(NSPoint(x:max(v.minX+left+1,q.x),y:max(v.minY+top+1,q.y)))
        _=autoscroll(with:event)
        if let o=fillOrigin {
            let vertical=k.r-o.r>=k.c-o.c
            setPoint(.init(r:vertical ? max(k.r,o.r):o.r,c:vertical ? o.c:max(k.c,o.c)),extending:true)
        } else if dragHeader==1 {setPoint(.init(r:4999,c:k.c),extending:true,reveal:false)}
        else if dragHeader==2 {setPoint(.init(r:k.r,c:127),extending:true,reveal:false)}
        else {setPoint(k,extending:true)}
    }
    override func mouseUp(with event:NSEvent) {
        if pointingByMouse{pointingByMouse=false;return}
        if let o=fillOrigin {fillOrigin=nil
            if end.r>o.r && o.r==min(point.r,end.r){command(.fillDown)}
            else if end.c>o.c && o.c==min(point.c,end.c){command(.fillRight)}
            else if end.r>o.r || end.c>o.c {msg("请从单行或单列种子拖动填充；多行区域可用「向下填充」。")}
        }
    }
    func beginInput(_ replacing:String?) {
        guard writable,input==nil else{return}
        guard cellWritable(point.key) else{msg("这个单元格只读。");return}
        let t=NSTextField(frame:cellRect(point.r,point.c).insetBy(dx:1,dy:0))
        t.font=NSFont.systemFont(ofSize:12);t.isBordered=true;t.bezelStyle = .roundedBezel;t.focusRingType = .none;t.delegate=self
        t.drawsBackground=true;t.backgroundColor = .textBackgroundColor
        t.wantsLayer=true
        t.layer?.borderColor = LabPalette.accentNS.cgColor
        t.layer?.borderWidth = 1.5
        t.layer?.cornerRadius = 3
        t.setAccessibilityLabel(point.key+" 单元格编辑")
        t.stringValue=replacing ?? data[point.key] ?? ""
        resetPointPick();input=t;addSubview(t);window?.makeFirstResponder(t)
        if let editor=t.currentEditor(){editor.selectedRange=NSRange(location:(t.stringValue as NSString).length,length:0)}
    }
    func cancelInput(){
        guard let t=input else{return}
        resetPointPick();input=nil;preventEnd=true
        if let current=t.currentEditor(),window?.firstResponder === current {window?.makeFirstResponder(self)}
        t.removeFromSuperview();preventEnd=false
    }
    @discardableResult func commitInput()->Bool{
        guard let t=input else{return true}
        let s=t.currentEditor()?.string ?? t.stringValue
        guard s.utf16.count<=32767 else{msg("单元格不能超过 32,767 字符。");return false}
        guard validate([point.key:s]) else{return false}
        cancelInput()
        apply([point.key:s])
        return true
    }
    func controlTextDidChange(_ obj:Notification){resetPointPick()}
    func controlTextDidEndEditing(_ obj:Notification){
        if !preventEnd && input != nil {
            DispatchQueue.main.async {[weak self] in
                guard let self,let t=self.input,t.currentEditor()==nil else{return};_ = self.commitInput()
            }
        }
    }
    func control(_ control:NSControl,textView:NSTextView,doCommandBy selector:Selector)->Bool {
        let k=NSStringFromSelector(selector)
        if k=="cancelOperation:"{cancelInput();return true}
        let d:[String:(Int,Int)]=["insertNewline:":(1,0),"insertTab:":(0,1),"insertBacktab:":(0,-1)]
        if let (r,c)=d[k] {
            let up=r==1 && NSApp.currentEvent?.modifierFlags.contains(.shift)==true
            if commitInput(){move(up ? -1:r,c,false)}
            return true
        }
        return false
    }
    @discardableResult func apply(_ changes:[String:String])->Bool {
        guard validate(changes) else{return false}
        for (k,v) in changes {if v.isEmpty{data.removeValue(forKey:k)}else{data[k]=v}}
        memo=[:];edit(changes);needsDisplay=true;report();return true
    }
    func move(_ r:Int,_ c:Int,_ extend:Bool) {
        guard flush() else{return}
        let p=extend ? end:point
        let row=filteredRows == nil ? p.r+r:rowAt((slotOf(p.r) ?? 0)+r)
        setPoint(.init(r:row,c:p.c+c),extending:extend && filteredRows==nil)
    }
    override func keyDown(with e:NSEvent){
        let f=e.modifierFlags.intersection(.deviceIndependentFlagsMask)
        let shift=f.contains(.shift)
        if f.contains(.command) || f.contains(.control) {
            guard !f.contains(.option) else{super.keyDown(with:e);return}
            switch e.charactersIgnoringModifiers?.lowercased(){
            case "a":selectAll(nil)
            case "c":command(.copy)
            case "x":command(.cut)
            case "v":command(.paste)
            case "z":command(shift ? .redo:.undo)
            case "y":command(.redo)
            case "s":command(shift ? .saveCopy:.save)
            case "d":command(.fillDown)
            case "r":command(.fillRight)
            case "f":command(.find)
            case "g":command(.goto)
            case "b":command(.bold)
            default:super.keyDown(with:e)
            }
            return
        }
        switch e.keyCode {
        case 123: move(0,-1,shift)
        case 124: move(0,1,shift)
        case 125: move(1,0,shift)
        case 126: move(-1,0,shift)
        case 116: move(-max(1,Int((visibleRect.height-top)/h)-1),0,shift)
        case 121: move(max(1,Int((visibleRect.height-top)/h)-1),0,shift)
        case 36,76: move(shift ? -1:1,0,false)
        case 48:move(0,shift ? -1:1,false)
        case 51,117:command(.clear)
        case 120:beginInput(nil)
        case 53:setPoint(point,extending:false)
        default:
            if writable,let s=e.characters,!s.isEmpty,s.unicodeScalars.allSatisfy({!CharacterSet.controlCharacters.contains($0) && !(0xF700...0xF8FF).contains($0.value)}) {beginInput(s)}
            else{super.keyDown(with:e)}
        }
    }
    override func performKeyEquivalent(with event:NSEvent)->Bool {
        if window?.firstResponder === self, event.modifierFlags.contains(.command),
           ["a","c","x","v","z","y","s","d","r","f","g","b"].contains(event.charactersIgnoringModifiers?.lowercased() ?? "") {
            keyDown(with:event);return true
        }
        return super.performKeyEquivalent(with:event)
    }
    override func selectAll(_ sender:Any?){
        guard filteredRows==nil else {msg("筛选时可逐格浏览或复制，清除筛选后可编辑选区。");return}
        setPoint(.zero,extending:false,notify:false,reveal:false);setPoint(.init(r:4999,c:127),extending:true,reveal:false)
    }
    @objc func copy(_ sender:Any?){command(.copy)}
    @objc func cut(_ sender:Any?){command(.cut)}
    @objc func paste(_ sender:Any?){command(.paste)}
    override func menu(for event:NSEvent)->NSMenu? {
        let p=convert(event.locationInWindow,from:nil),k=hit(p),b=rect
        if !(b.0...b.1).contains(k.r) || !(b.2...b.3).contains(k.c) {guard commitInput(),flush() else{return nil};setPoint(k,extending:false)}
        window?.makeFirstResponder(self)
        let m=NSMenu()
        for (name,action) in [("剪切",#selector(cut(_:))),("复制",#selector(copy(_:))),("粘贴",#selector(paste(_:))),("清除内容",#selector(clearMenu(_:))),("向下填充",#selector(fillMenu(_:)))]{
            let item=m.addItem(withTitle:name,action:action,keyEquivalent:"");item.target=self
        }
        return m
    }
    @objc func clearMenu(_ sender:Any?){command(.clear)}
    @objc func fillMenu(_ sender:Any?){command(.fillDown)}
    private func matrix(_ b:(Int,Int,Int,Int))->[[String]] {
        (b.0...b.1).map{r in (b.2...b.3).map{c in data[GridPoint(r:r,c:c).key] ?? ""}}
    }
    func command(_ op:GridCommand) {
        guard commitInput(),flush() else{return}
        let b=rect,total=(b.1-b.0+1)*(b.3-b.2+1)
        switch op {
        case .clear where writable:
            let keys=data.keys.filter{ key in guard let p=GridPoint(key)else{return false};return (b.0...b.1).contains(p.r) && (b.2...b.3).contains(p.c)}
            guard keys.count<=20000 else{msg("清除范围过大，请分次操作。");return}
            apply(Dictionary(uniqueKeysWithValues:keys.map{($0,"")}))
        case .copy,.cut:
            guard op == .copy || writable else{return}
            if op == .cut && workbook &&
                (data.values.contains(where:{$0.hasPrefix("=")}) || tables.values.contains(where:{$0.values.contains(where:{$0.hasPrefix("=")})})) {
                msg("此工作簿有公式。为避免剪切后破坏引用，请复制，或用默认应用剪切。");return
            }
            guard total<=10000 else{msg("一次复制最多 10,000 格，请缩小选区。");return}
            let cells=matrix(b)
            func escape(_ v:String)->String {v.contains(where:{$0=="\t" || $0=="\"" || $0.isNewline}) ? "\""+v.replacingOccurrences(of:"\"",with:"\"\"")+"\"":v}
            let content=cells.map{$0.map(escape).joined(separator:"\t")}.joined(separator:"\n")
            guard content.utf8.count<=320000 else{msg("复制内容过大，请分批操作。");return}
            let p=NSPasteboard.general;p.clearContents()
            if p.setString(content,forType:.string) {
                var meta:[String:String]=["row":String(b.0),"col":String(b.2)]
                if workbook,op == .copy {for (i,row) in cells.enumerated(){for (j,v) in row.enumerated() where v.hasPrefix("="){meta["\(i),\(j)"]=v}}}
                insideCopied=meta;clipboardGeneration=p.changeCount
                if op == .cut {command(.clear)}
            }
        case .paste where writable:
            guard let raw=NSPasteboard.general.string(forType:.string),!raw.isEmpty else{return}
            guard raw.utf8.count<=320000 else{msg("剪贴板内容过多，请分次粘贴。");return}
            do{
                let rows=try ArchiveDelimited(source:.init(value:raw,encoding:.utf8,bom:Data()),separator:"\t").rows
                let rowsToWrite = rows.count == 1 && rows[0].count == 1 && total<=10000 && total>1 ? Array(repeating:Array(repeating:rows[0][0],count:b.3-b.2+1),count:b.1-b.0+1):rows
                guard b.0+rowsToWrite.count<=5000,rowsToWrite.allSatisfy({$0.count+b.2<=128 && $0.allSatisfy{$0.utf16.count<=32767}}),
                      rowsToWrite.reduce(0,{$0+$1.count})<=10000
                else{msg("粘贴超出范围（5,000 行、128 列或单次 10,000 格）。");return}
                var out:[String:String]=[:]
                let intern=workbook && NSPasteboard.general.changeCount==clipboardGeneration ? insideCopied:nil
                for (i,row) in rowsToWrite.enumerated(){for (j,v) in row.enumerated(){
                    var value=v
                    if let intern,let originR=Int(intern["row"] ?? ""),let originC=Int(intern["col"] ?? ""),let formula=intern["\(rows.count==1 && rows[0].count==1 ? 0:i),\(rows.count==1 && rows[0].count==1 ? 0:j)"] {
                        let repeatCell=rows.count==1 && rows[0].count==1
                        if b.0-originR != 0 || b.2-originC != 0 || (repeatCell && i+j>0) {
                            guard let moved=SheetFill.translated(formula,rows:b.0-originR+(repeatCell ? i:0),columns:b.2-originC+(repeatCell ? j:0)) else{msg("含不支持平移的公式，未粘贴。");return}
                            value=moved
                        }
                    }
                    out[GridPoint(r:b.0+i,c:b.2+j).key]=value
                }}
                guard apply(out) else{return}
                if let last=rowsToWrite.last {setPoint(.init(r:b.0,c:b.2),extending:false,notify:false);setPoint(.init(r:b.0+rowsToWrite.count-1,c:b.2+last.count-1),extending:true,reveal:false)}
            }catch{msg(error.localizedDescription)}
        case .fillDown,.fillRight:
            guard writable,total<=10000 else{msg("填充范围过大或工作表只读。");return}
            var out:[String:String]=[:]
            for r in b.0...b.1 {for c in b.2...b.3 {
                let sr=op == .fillDown ? b.0:r, sc=op == .fillRight ? b.2:c
                guard r != sr || c != sc else{continue}
                let raw=data[GridPoint(r:sr,c:sc).key] ?? ""
                if workbook {
                    guard let v=SheetFill.translated(raw,rows:r-sr,columns:c-sc) else{msg("含不支持平移的公式，未填充。");return}
                    out[GridPoint(r:r,c:c).key]=v
                }else{out[GridPoint(r:r,c:c).key]=raw}
            }}
            apply(out)
        default:onCommand(op)
        }
    }
}
