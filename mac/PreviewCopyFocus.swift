import AppKit
import SwiftUI

@MainActor final class PreviewCopyFocus {
    weak var view:PreviewCopyResponder?
    func focus(){
        if let view,let window=view.window {window.makeFirstResponder(view)}
    }
}
@MainActor final class PreviewCopyResponder:NSView,NSUserInterfaceValidations {
    var onCopy:(()->Void)?
    var onClear:(()->Void)?
    override var acceptsFirstResponder:Bool{true}
    @objc func copy(_ sender:Any?){
        guard window?.firstResponder === self else{return}
        onCopy?()
    }
    func validateUserInterfaceItem(_ item:NSValidatedUserInterfaceItem)->Bool{
        item.action == #selector(copy(_:)) && window?.firstResponder === self && onCopy != nil
    }
    override func performKeyEquivalent(with event:NSEvent)->Bool{
        let modifiers=event.modifierFlags.intersection([.command,.control,.option,.shift])
        guard window?.firstResponder === self,
              modifiers == .command,event.charactersIgnoringModifiers?.lowercased()=="c",
              let onCopy else{return super.performKeyEquivalent(with:event)}
        if !event.isARepeat{onCopy()}
        return true
    }
    override func keyDown(with event:NSEvent){
        if event.keyCode==53,let onClear{onClear();return}
        if performKeyEquivalent(with:event){return}
        super.keyDown(with:event)
    }
}
struct PreviewKeyTarget:NSViewRepresentable {
    let focus:PreviewCopyFocus
    let onCopy:(()->Void)?
    let onClear:()->Void
    func makeNSView(context:Context)->PreviewCopyResponder{
        let view=PreviewCopyResponder(frame:.zero)
        view.focusRingType = .none
        focus.view=view
        return view
    }
    func updateNSView(_ view:PreviewCopyResponder,context:Context){
        view.onCopy=onCopy;view.onClear=onClear
    }
}
struct PreviewSelectionOutline:View{
    let selected:Bool
    var body:some View {
        if selected {
            Rectangle().strokeBorder(.white.opacity(0.95),lineWidth:4)
                .overlay(Rectangle().strokeBorder(LabPalette.accent,lineWidth:2))
                .allowsHitTesting(false).accessibilityHidden(true)
        }
    }
}
