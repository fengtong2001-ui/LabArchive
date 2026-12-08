import Foundation
import AppKit

enum SheetNumber: Int, CaseIterable {
    case general=0, decimal=2, thousands=4, percent=10, scientific=11
    var title:String {
        switch self {
        case .general:"常规"
        case .decimal:"数值（2 位小数）"
        case .thousands:"千分位（2 位小数）"
        case .percent:"百分比（2 位小数）"
        case .scientific:"科学计数"
        }
    }
}
struct SheetStyleChange: Equatable, Hashable {
    var bold:Bool?=nil
    var number:SheetNumber?=nil
    var fill:String?=nil
}
struct SheetLook {
    var bold=false
    var number:SheetNumber?=nil
    var foreground:String?=nil
    var background:String?=nil
}
struct CellLook {
    var look=SheetLook()
    var overlay:SheetStyleChange?=nil
    var bold:Bool {overlay?.bold ?? look.bold}
    var foreground:NSColor? {Self.color(look.foreground)}
    var background:NSColor? {Self.color(overlay?.fill ?? look.background)}
    static func color(_ source:String?)->NSColor? {
        guard let source,source.count==6 || source.count==8,let rgb=Int(source.suffix(6),radix:16) else{return nil}
        return NSColor(srgbRed:CGFloat((rgb>>16)&255)/255,green:CGFloat((rgb>>8)&255)/255,blue:CGFloat(rgb&255)/255,alpha:1)
    }
    func render(_ s:String)->String {
        guard let f=overlay?.number ?? look.number, f != .general, let v=Double(s),v.isFinite else {return s}
        switch f {
        case .general:return s
        case .decimal:return String(format:"%.2f",v)
        case .thousands:return v.formatted(.number.locale(Locale(identifier:"en_US_POSIX")).precision(.fractionLength(2)))
        case .percent:return v.formatted(.percent.locale(Locale(identifier:"en_US_POSIX")).precision(.fractionLength(2)))
        case .scientific:return String(format:"%.2E",v)
        }
    }
}
