import Foundation
enum XLSXFormulaStorage {
    private static let future:Set<String>=["IFNA","CONCAT","XLOOKUP","STDEV.S","STDEV.P","VAR.S","VAR.P","T.TEST"]
    private static let rx=try! NSRegularExpression(pattern:#""(?:[^"]|"")*"|'(?:[^']|'')*'|(?<![\w.])([A-Za-z_][A-Za-z0-9_.]*)(?=\s*\()"#)
    static func format(_ s:String,forStorage:Bool)->String {
        let ns=s as NSString
        let out=NSMutableString(string:s)
        for m in rx.matches(in:s,range:NSRange(location:0,length:ns.length)).reversed(){
            let token=m.range(at:1)
            if token.location==NSNotFound {continue}
            let word=ns.substring(with:token)
            if forStorage && future.contains(word.uppercased()){
                out.replaceCharacters(in:token,with:"_xlfn."+word.uppercased())
            }else if !forStorage,word.uppercased().hasPrefix("_XLFN."),future.contains(String(word.dropFirst(6)).uppercased()){
                out.replaceCharacters(in:token,with:String(word.dropFirst(6)))
            }
        }
        return out as String
    }
    private static let formulaLiteral=try! NSRegularExpression(pattern:#""(?:[^"]|"")*""#)
    private static let outsidePolicy=try! NSRegularExpression(
        pattern:#"(?i)(?:\[|\]|\||"|\b(?:WEBSERVICE|HYPERLINK|RTD|DDE|CALL|REGISTER\.ID|EXEC|IMPORTDATA|IMAGE|STOCKHISTORY|PY|INDIRECT)\s*\()"#
    )
    static func safeFormulaForStorage(_ formula:String)->Bool {
        let n=formula.utf16.count
        guard n>0,n<=8192 else{return false}
        // Brackets and words in a quoted comparison aren't active references. Keep
        // quoted sheet identifiers visible to the policy, and forbid dynamic INDIRECT.
        let outside=formulaLiteral.stringByReplacingMatches(in:formula,range:NSRange(location:0,length:n),withTemplate:" ")
        return outsidePolicy.firstMatch(in:outside,range:NSRange(location:0,length:outside.utf16.count))==nil
    }

    // Office ST_Xstring: escape a literal code-shaped underscore and CR in cell text.
    private static let literalEscape=try! NSRegularExpression(pattern:#"_(?=[xX][0-9A-Fa-f]{4}_)"#)
    private static let storedEscape=try! NSRegularExpression(pattern:#"_[xX]([0-9A-Fa-f]{4})_"#)
    static func encodeCellText(_ value:String)->String {
        let ns=value as NSString
        let escaped=literalEscape.stringByReplacingMatches(in:value,range:NSRange(location:0,length:ns.length),withTemplate:"_x005F_")
        return escaped.replacingOccurrences(of:"\r",with:"_x000D_")
    }
    static func decodeCellText(_ value:String)->String {
        let ns=value as NSString
        let units=Array(value.utf16)
        let hits=storedEscape.matches(in:value,range:NSRange(location:0,length:ns.length))
        guard !hits.isEmpty else{return value}
        var decoded:[UInt16]=[],next=0
        for hit in hits {
            guard let unit=UInt16(ns.substring(with:hit.range(at:1)),radix:16) else{continue}
            decoded.append(contentsOf:units[next..<hit.range.location])
            decoded.append(unit)
            next=NSMaxRange(hit.range)
        }
        decoded.append(contentsOf:units[next...])
        return String(decoding:decoded,as:UTF16.self)
    }
    static func inputText(_ s:String)->String{
        let t=s.trimmingCharacters(in:.whitespacesAndNewlines)
        if s.hasPrefix("'") || s.hasPrefix("=") || t=="TRUE" || t=="FALSE" || Double(t) != nil {return "'"+s}
        return s
    }
    static func savedText(_ s:String)->String {s.hasPrefix("'") ? String(s.dropFirst()):s}
}
