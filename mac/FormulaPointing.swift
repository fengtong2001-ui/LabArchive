import AppKit
import SwiftUI

enum FormulaPointing {
    static func expectsReference(_ s:String,_ offset:Int)->Bool {
        guard s.hasPrefix("="),offset>0,offset<=s.utf16.count else{return false}
        let prefix=(s as NSString).substring(to:offset)
        var quotes:Character?
        var i=prefix.startIndex
        while i<prefix.endIndex {
            let c=prefix[i]
            if let q=quotes {
                if q==c {
                    let next=prefix.index(after:i)
                    if next<prefix.endIndex,prefix[next]==q{i=next}
                    else{quotes=nil}
                }
            } else if c=="\"" || c=="'" {quotes=c}
            i=prefix.index(after:i)
        }
        guard quotes==nil,let last=prefix.last(where:{!$0.isWhitespace}) else{return false}
        return "= (,+-*/^&<>:".contains(last)
    }
    static func reference(_ a:GridPoint,_ b:GridPoint,_ lock:Int)->String {
        func address(_ p:GridPoint)->String {
            let c=ArchiveGridAddress.column(p.c),r=String(p.r+1)
            switch lock {
            case 1:return "$"+c+"$"+r
            case 2:return c+"$"+r
            case 3:return "$"+c+r
            default:return c+r
            }
        }
        if a==b{return address(a)}
        return address(.init(r:min(a.r,b.r),c:min(a.c,b.c)))+":"+address(.init(r:max(a.r,b.r),c:max(a.c,b.c)))
    }
}

struct FormulaBarField:NSViewRepresentable {
    let bridge:GridBridge
    @Binding var text:String
    var active:Bool
    var submit:(Int,Int)->Void
    func makeCoordinator()->Coordinator {Coordinator(self)}
    func makeNSView(context:Context)->NSTextField {
        let f=NSTextField(string:text)
        f.font = .monospacedSystemFont(ofSize:13,weight:.regular)
        f.isBezeled=true
        f.bezelStyle = .roundedBezel
        f.focusRingType = .none
        f.drawsBackground=true
        f.backgroundColor = .textBackgroundColor
        f.placeholderString="输入值或公式，方向键可选引用"
        f.setAccessibilityLabel("公式栏")
        f.toolTip="输入 =SUM( 后按方向键选格，按 Shift 扩选；F2 切换光标，F4 锁定引用"
        f.delegate=context.coordinator
        bridge.formulaField=f
        return f
    }
    func updateNSView(_ view:NSTextField,context:Context){
        context.coordinator.parent=self
        view.isEnabled=active
        if view.currentEditor()==nil && view.stringValue != text {view.stringValue=text}
    }
    final class Coordinator:NSObject,NSTextFieldDelegate {
        var parent:FormulaBarField
        init(_ p:FormulaBarField){parent=p}
        // 编辑中用应用强调色描边，退出编辑恢复普通圆角框。
        func controlTextDidBeginEditing(_ notice:Notification){
            guard let f=notice.object as? NSTextField else{return}
            f.wantsLayer=true
            f.layer?.borderColor = LabPalette.accentNS.cgColor
            f.layer?.borderWidth = 1.5
            f.layer?.cornerRadius = 5
        }
        func controlTextDidChange(_ notice:Notification){
            guard let f=notice.object as? NSTextField else{return}
            if let e=f.currentEditor() as? NSTextView {parent.text=e.string}else{parent.text=f.stringValue}
            parent.bridge.grid?.resetPointPick()
        }
        func controlTextDidEndEditing(_ notice:Notification){
            if let f=notice.object as? NSTextField {f.layer?.borderWidth = 0}
            parent.bridge.grid?.resetPointPick()
        }
        func control(_ control:NSControl,textView:NSTextView,doCommandBy selector:Selector)->Bool {
            let key=NSStringFromSelector(selector)
            if key=="cancelOperation:"{
                parent.bridge.grid?.resetPointPick()
                let original=parent.bridge.grid.flatMap{$0.data[$0.point.key]} ?? ""
                textView.string=original;parent.text=original
                parent.bridge.refreshFocus()
                return true
            }
            if key=="insertNewline:" || key=="insertTab:" || key=="insertBacktab:" {
                parent.text=textView.string
                let shift=NSApp.currentEvent?.modifierFlags.contains(.shift)==true
                parent.submit(key=="insertNewline:" ? (shift ? -1:1):0,key=="insertNewline:" ? 0:key=="insertBacktab:" ? -1:1)
                return true
            }
            return false
        }
    }
}

struct GridFormulaPick {
    let start:Int
    var length:Int
    var anchor:GridPoint
    var tip:GridPoint
    var lock:Int=0
}
