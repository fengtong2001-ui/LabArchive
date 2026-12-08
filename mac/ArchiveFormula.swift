import Foundation

enum ArchiveFormula {
    static func preview(_ cell: String, cells: [String: String], sheet: String = "", tables: [String:[String:String]] = [:]) -> String {
        let key=cell.uppercased().replacingOccurrences(of:"$",with:"")
        guard let raw=cells[key],raw.hasPrefix("=") else {return XLSXFormulaStorage.savedText(cells[key] ?? "")}
        do {return try Evaluator(cells,sheet:sheet,tables:tables).value(key,depth:0,sheet:sheet.uppercased()).display}
        catch let e as Fault {return e.rawValue}
        catch {return "#VALUE!"}
    }

    private enum Fault: String, Error {
        case unsupported = "#NAME?", invalid = "#VALUE!", ref = "#REF!", division = "#DIV/0!", cycle = "#CYCLE!", numeric = "#NUM!", na = "#N/A", limit = "#LIMIT!"
    }
    private enum Token: Equatable {
        case number(Double), word(String), quotedSheet(String), string(String), op(String), end
    }
    private indirect enum Expr {
        case value(Scalar), cell(String,String?), range(String,String,String?), unary(String,Expr), binary(String,Expr,Expr), call(String,[Expr])
    }
    private enum Scalar {
        case number(Double), text(String), bool(Bool), blank
        var numeric: Double? {
            switch self {
            case .number(let n): return n
            case .bool(let v): return v ? 1 : 0
            case .blank: return 0
            case .text(let s): return Double(s.trimmingCharacters(in:.whitespacesAndNewlines))
            }
        }
        var display: String {
            switch self {
            case .blank:return ""
            case .text(let s):return s
            case .bool(let b):return b ? "TRUE":"FALSE"
            case .number(let n):return n == 0 ? "0" : String(format:"%.12g",locale:Locale(identifier:"en_US_POSIX"),n)
            }
        }
        var truth: Bool? {numeric.map{$0 != 0}}
    }
    private struct Lexer {
        let a:[UInt8]
        var i=0
        init(_ s:String){a=Array(s.utf8)}
        static func digit(_ c:UInt8)->Bool{c>=48&&c<=57}
        static func letter(_ c:UInt8)->Bool{(65...90).contains(c)||(97...122).contains(c)}
        mutating func read()throws->[Token]{
            guard a.count<=4096 else{throw Fault.limit}
            var out=[Token]()
            while i<a.count {
                let c=a[i]
                if c==32||c==9||c==10||c==13{i+=1;continue}
                let start=i
                if Self.digit(c)||(c==46 && i+1<a.count && Self.digit(a[i+1])) {
                    while i<a.count&&Self.digit(a[i]){i+=1}
                    if i<a.count&&a[i]==46{i+=1;while i<a.count&&Self.digit(a[i]){i+=1}}
                    if i<a.count&&(a[i]==69||a[i]==101){
                        i+=1;if i<a.count&&(a[i]==43||a[i]==45){i+=1}
                        let exp=i;while i<a.count&&Self.digit(a[i]){i+=1}
                        if i==exp{throw Fault.invalid}
                    }
                    guard let n=Double(String(decoding:a[start..<i],as:UTF8.self)),n.isFinite else{throw Fault.numeric}
                    out.append(.number(n))
                } else if Self.letter(c)||c==36||c==95 {
                    i+=1
                    while i<a.count&&(Self.letter(a[i])||Self.digit(a[i])||[36,46,95].contains(a[i])){i+=1}
                    out.append(.word(String(decoding:a[start..<i],as:UTF8.self).uppercased()))
                } else if c==39 {
                    i+=1;var bytes=[UInt8](),closed=false
                    while i<a.count {
                        let b=a[i];i+=1
                        if b==39 {
                            if i<a.count&&a[i]==39{i+=1;bytes.append(39)}
                            else {closed=true;break}
                        }else{bytes.append(b)}
                    }
                    guard closed else{throw Fault.invalid}
                    out.append(.quotedSheet(String(decoding:bytes,as:UTF8.self).uppercased()))
                } else if c>=128 {
                    i+=1
                    while i<a.count&&(a[i]>=128||Self.letter(a[i])||Self.digit(a[i])||a[i]==95){i+=1}
                    out.append(.word(String(decoding:a[start..<i],as:UTF8.self).uppercased()))
                } else if c==34 {
                    i+=1;var bytes=[UInt8](),closed=false
                    while i<a.count {
                        let b=a[i];i+=1
                        if b==34 {
                            if i<a.count&&a[i]==34{i+=1;bytes.append(34)}
                            else {closed=true;break}
                        } else {bytes.append(b)}
                    }
                    guard closed else{throw Fault.invalid}
                    out.append(.string(String(decoding:bytes,as:UTF8.self)))
                } else if [43,45,42,47,37,94,40,41,44,58,61,60,62,38,33].contains(c){
                    i+=1
                    if i<a.count&&(c==60&&(a[i]==61||a[i]==62)||c==62&&a[i]==61){i+=1}
                    out.append(.op(String(decoding:a[start..<i],as:UTF8.self)))
                }else{throw Fault.unsupported}
                if out.count>512{throw Fault.limit}
            }
            return out+[.end]
        }
    }
    private struct Parser {
        let tokens:[Token]
        var i=0
        var current:Token{tokens[i]}
        mutating func take(_ s:String)->Bool{if current == .op(s){i+=1;return true};return false}
        static let prec=["=":1,"<>":1,"<":1,">":1,"<=":1,">=":1,"&":2,"+":3,"-":3,"*":4,"/":4,"^":5]
        mutating func parse()throws->Expr{
            let e=try expr(1,0);guard current == .end else{throw Fault.invalid};return e
        }
        mutating func expr(_ min:Int,_ depth:Int)throws->Expr{
            guard depth<65 else{throw Fault.limit}
            var lhs=try factor(depth+1)
            while case .op(let op)=current,let p=Self.prec[op],p>=min {
                i+=1
                let rhs=try expr(p+1,depth+1)
                lhs = .binary(op,lhs,rhs)
            }
            return lhs
        }
        mutating func reference(_ first:String,_ sheet:String?)throws->Expr{
            guard let c=Coord(first) else{throw Fault.unsupported}
            if take(":") {
                guard case .word(let x)=current,let y=Coord(x)else{throw Fault.ref}
                i+=1;return .range(c.key,y.key,sheet)
            }
            return .cell(c.key,sheet)
        }
        mutating func factor(_ depth:Int)throws->Expr{
            guard depth<65 else{throw Fault.limit}
            if take("+"){return .unary("+",try factor(depth+1))}
            if take("-"){return .unary("-",try factor(depth+1))}
            var e:Expr
            if take("(") {
                e=try expr(1,depth+1);guard take(")") else{throw Fault.invalid}
            } else {
                switch current {
                case .number(let n):i+=1;e = .value(.number(n))
                case .string(let s):i+=1;e = .value(.text(s))
                case .quotedSheet(let w):
                    i+=1
                    guard take("!"),case .word(let key)=current else{throw Fault.ref}
                    i+=1;e=try reference(key,w)
                case .word(let w):
                    i+=1
                    if take("!") {
                        guard case .word(let key)=current else{throw Fault.ref}
                        i+=1;e=try reference(key,w)
                    }else if take("(") {
                        var args=[Expr]()
                        if !take(")") {
                            repeat {args.append(try expr(1,depth+1))} while take(",")
                            guard take(")") else{throw Fault.invalid}
                        }
                        e = .call(w,args)
                    }else if w=="TRUE"||w=="FALSE" {e = .value(.bool(w=="TRUE"))}
                    else {
                        e=try reference(w,nil)
                    }
                default:throw Fault.invalid
                }
            }
            while take("%"){e = .unary("%",e)}
            return e
        }
    }
    private struct Coord {
        let row:Int,col:Int
        init(row:Int,col:Int){self.row=row;self.col=col}
        init?(_ s:String){
            let a=Array(s.utf8);var i=0,c=0,r=0
            guard a.count<=12 else{return nil}
            if a.first==36{i+=1}
            let start=i
            while i<a.count&&(65...90).contains(a[i]){c=c*26+Int(a[i]-64);i+=1;if c>16384{return nil}}
            guard i>start else{return nil};if i<a.count&&a[i]==36{i+=1}
            let digits=i
            while i<a.count&&Lexer.digit(a[i]){r=r*10+Int(a[i]-48);i+=1;if r>1048576{return nil}}
            guard i==a.count,i>digits,r>0 else{return nil}
            row=r;col=c
        }
        var key:String{
            var n=col,a=[UInt8]()
            while n>0{n-=1;a.append(UInt8(n%26+65));n/=26}
            return String(decoding:a.reversed(),as:UTF8.self)+String(row)
        }
    }
    private final class Evaluator {
        let tables:[String:[String:String]]
        var current=""
        var active=Set<String>(),memo=[String:Scalar](),budget=20000
        init(_ cells:[String:String], sheet:String, tables:[String:[String:String]]){
            var all=tables;all[sheet.uppercased()]=cells;self.tables=all
        }
        func spend(_ depth:Int)throws{budget-=1;if budget<0||depth>=75{throw Fault.limit}}
        func value(_ key:String,depth:Int,sheet:String?=nil)throws->Scalar{
            try spend(depth)
            let target=sheet ?? current
            let memoKey=target+"!"+key
            if let m=memo[memoKey]{return m}
            guard let cells=tables[target] else{throw Fault.ref}
            guard let raw=cells[key],!raw.isEmpty else{return .blank}
            if raw.hasPrefix("'"){return .text(XLSXFormulaStorage.savedText(raw))}
            guard raw.hasPrefix("=")else{
                if let n=Double(raw.trimmingCharacters(in:.whitespacesAndNewlines)),n.isFinite{return .number(n)}
                if raw=="TRUE"||raw=="FALSE"{return .bool(raw=="TRUE")}
                return .text(raw)
            }
            guard active.insert(memoKey).inserted else{throw Fault.cycle}
            let old=current;current=target
            defer{active.remove(memoKey);current=old}
            var l=Lexer(String(raw.dropFirst()))
            var p=Parser(tokens:try l.read())
            let ans=try eval(p.parse(),depth+1);memo[memoKey]=ans;return ans
        }
        func numeric(_ v:Scalar)throws->Double{guard let n=v.numeric,n.isFinite else{throw Fault.invalid};return n}
        func checked(_ n:Double)throws->Scalar{guard n.isFinite else{throw Fault.numeric};return .number(n)}
        func eval(_ e:Expr,_ d:Int)throws->Scalar{
            try spend(d)
            switch e{
            case .value(let v):return v
            case .cell(let k,let sheet):return try value(k,depth:d+1,sheet:sheet)
            case .range:throw Fault.invalid
            case .unary(let op,let a):
                let v=try numeric(eval(a,d+1))
                return .number(op=="-" ? -v : op=="%" ? v/100:v)
            case .binary(let op,let a,let b):
                let l=try eval(a,d+1),r=try eval(b,d+1)
                if op=="&" {let answer=l.display+r.display;guard answer.utf8.count<=4096 else{throw Fault.limit};return .text(answer)}
                if ["=","<>","<",">","<=",">="].contains(op){
                    let cmp:Int
                    if let x=l.numeric,let y=r.numeric{cmp=x==y ? 0:x<y ? -1:1}
                    else{let v=l.display.caseInsensitiveCompare(r.display);cmp=v.rawValue}
                    switch op{case "=":return .bool(cmp==0);case "<>":return .bool(cmp != 0);case "<":return .bool(cmp<0);case ">":return .bool(cmp>0);case "<=":return .bool(cmp<=0);default:return .bool(cmp>=0)}
                }
                let x=try numeric(l),y=try numeric(r)
                switch op{
                case "+":return try checked(x+y)
                case "-":return try checked(x-y)
                case "*":return try checked(x*y)
                case "/":guard y != 0 else{throw Fault.division};return try checked(x/y)
                case "^":return try checked(pow(x,y))
                default:throw Fault.unsupported
                }
            case .call(let name,let args):return try function(name,args,d+1)
            }
        }
        func values(_ e:Expr,_ d:Int)throws->[(Scalar,Bool)]{
            if case .range(let a,let b,let sheet)=e,let x=Coord(a),let y=Coord(b){
                let rows=min(x.row,y.row)...max(x.row,y.row),cols=min(x.col,y.col)...max(x.col,y.col)
                guard rows.count*cols.count<=5000 else{throw Fault.limit}
                var v=[(Scalar,Bool)]()
                for r in rows{for c in cols{v.append((try value(Coord(row:r,col:c).key,depth:d+1,sheet:sheet),true))}}
                return v
            }
            let v=try eval(e,d+1)
            if case .cell = e{return [(v,true)]}
            return [(v,false)]
        }
        func condition(_ candidate:Scalar,_ criterion:Scalar)->Bool {
            guard case .text(let c)=criterion else {
                switch (candidate,criterion) {
                case (.number(let a),.number(let b)):return a==b
                case (.bool(let a),.bool(let b)):return a==b
                case (.blank,.number(let b)):return b==0
                default:return false
                }
            }
            let op=["<=",">=","<>","<",">","="].first(where:{c.hasPrefix($0)}) ?? ""
            let term=String(c.dropFirst(op.count))
            if (op.isEmpty || op=="=" || op=="<>") && term.contains(where:{"?*~".contains($0)}) {
                var result="^",escaped=false
                for ch in term {
                    if escaped {result+=NSRegularExpression.escapedPattern(for:String(ch));escaped=false}
                    else if ch=="~"{escaped=true}
                    else if ch=="*"{result+=".*"}
                    else if ch=="?"{result+="."}
                    else{result+=NSRegularExpression.escapedPattern(for:String(ch))}
                }
                if escaped{result+="~"};result+="$"
                let match:Bool
                if case .text(let candidateText)=candidate{
                    match=candidateText.range(of:result,options:[.caseInsensitive,.regularExpression]) != nil
                }else{match=false}
                return op=="<>" ? !match:match
            }
            let cmp:ComparisonResult
            if let rhs=Double(term),let lhs=candidate.numeric{
                if case .text=candidate{return op=="<>"}
                if case .bool=candidate{return op=="<>"}
                cmp=lhs<rhs ? .orderedAscending:lhs>rhs ? .orderedDescending:.orderedSame
            }else{cmp=candidate.display.caseInsensitiveCompare(term)}
            switch op {
            case "<":return cmp == .orderedAscending
            case ">":return cmp == .orderedDescending
            case "<=":return cmp != .orderedDescending
            case ">=":return cmp != .orderedAscending
            case "<>":return cmp != .orderedSame
            default:return cmp == .orderedSame
            }
        }
        func function(_ raw:String,_ args:[Expr],_ d:Int)throws->Scalar{
            let name=raw.hasPrefix("_XLFN.") ? String(raw.dropFirst(6)):raw
            switch name{
            case "IF":
                guard (2...3).contains(args.count),let yes=try eval(args[0],d+1).truth else{throw Fault.invalid}
                return try yes ? eval(args[1],d+1) : args.count==3 ? eval(args[2],d+1) : .bool(false)
            case "IFERROR","IFNA":
                guard args.count==2 else{throw Fault.invalid}
                do{return try eval(args[0],d+1)}
                catch let fault as Fault where fault != .limit && fault != .cycle && (name=="IFERROR" || fault == .na){
                    return try eval(args[1],d+1)
                }
            case "AND","OR","NOT":
                guard !args.isEmpty, name != "NOT" || args.count==1 else{throw Fault.invalid}
                let list=try args.flatMap{try values($0,d+1)}.compactMap{v,reference -> Bool? in
                    if reference {if case .blank=v{return nil};if case .text=v{return nil}}
                    return v.truth
                }
                guard !list.isEmpty else{throw Fault.invalid}
                return .bool(name=="NOT" ? !list[0]:name=="AND" ? list.allSatisfy{$0}:list.contains(true))
            case "COUNTA","CONCAT","CONCATENATE","LEN":
                if name=="LEN" {
                    guard args.count==1 else{throw Fault.invalid}
                    return .number(Double(try eval(args[0],d+1).display.utf16.count))
                }
                let list=try args.flatMap{try values($0,d+1)}
                if name=="COUNTA"{return .number(Double(list.filter{if case .blank=$0.0{return false};return true}.count))}
                var output=""
                for (v,_) in list {output+=v.display;guard output.utf8.count<=8192 else{throw Fault.limit}}
                return .text(output)
            case "COUNTIF","SUMIF","AVERAGEIF","COUNTIFS","SUMIFS","AVERAGEIFS":
                let countOnly=name.hasPrefix("COUNT"),mean=name.hasPrefix("AVERAGE"),multi=name.hasSuffix("IFS")
                if multi {guard args.count>=(countOnly ? 2:3),(args.count-(countOnly ? 0:1))%2==0 else{throw Fault.invalid}}
                else{guard (2...(countOnly ? 2:3)).contains(args.count) else{throw Fault.invalid}}
                let start=multi && !countOnly ? 1:0
                let sample=try values(args[start],d+1)
                let measures=countOnly ? sample : (multi ? try values(args[0],d+1) : (args.count==3 ? try values(args[2],d+1) : sample))
                guard sample.count==measures.count else{throw Fault.invalid}
                var masks=Array(repeating:true,count:sample.count)
                for i in stride(from:start,to:multi ? args.count:2,by:2) {
                    let test=i==start ? sample:try values(args[i],d+1)
                    guard test.count==sample.count else{throw Fault.invalid}
                    let criterion=try eval(args[i+1],d+1)
                    for j in test.indices where masks[j] {masks[j]=condition(test[j].0,criterion)}
                }
                var total=0.0,n=0
                for i in masks.indices where masks[i] {
                    if countOnly{n+=1}
                    else if case .number(let v)=measures[i].0{n+=1;total+=v}
                }
                if mean && n==0{throw Fault.division}
                return try checked(countOnly ? Double(n):mean ? total/Double(n):total)
            case "XLOOKUP","MATCH","INDEX","VLOOKUP":
                if name=="INDEX" {
                    guard (2...3).contains(args.count) else{throw Fault.invalid}
                    let data=try values(args[0],d+1), row=try numeric(eval(args[1],d+1))
                    let width:Int, height:Int
                    if case .range(let a,let b,_)=args[0],let x=Coord(a),let y=Coord(b) {width=abs(x.col-y.col)+1;height=abs(x.row-y.row)+1}
                    else{width=1;height=1}
                    let col=args.count==3 ? try numeric(eval(args[2],d+1)):1
                    guard row>=1,row<=Double(height),col>=1,col<=Double(width) else{throw Fault.ref}
                    return data[(Int(row)-1)*width+Int(col)-1].0
                }
                guard args.count>=2 else{throw Fault.invalid}
                let key=try eval(args[0],d+1),list=try values(args[1],d+1)
                if name=="VLOOKUP" {
                    guard args.count==4,try numeric(eval(args[3],d+1))==0,
                          case .range(let a,let b,_)=args[1],let x=Coord(a),let y=Coord(b) else{throw Fault.unsupported}
                    let width=abs(x.col-y.col)+1
                    let c=try numeric(eval(args[2],d+1))
                    guard c>=1,c<=Double(width) else{throw Fault.ref}
                    for i in stride(from:0,to:list.count,by:width) where condition(list[i].0,key){return list[i+Int(c)-1].0}
                    throw Fault.na
                }
                if name=="MATCH"{
                    guard args.count==3,try numeric(eval(args[2],d+1))==0 else{throw Fault.unsupported}
                    guard let i=list.firstIndex(where:{condition($0.0,key)}) else{throw Fault.na}
                    return .number(Double(i+1))
                }
                guard (3...4).contains(args.count) else{throw Fault.unsupported}
                let output=try values(args[2],d+1)
                guard output.count==list.count else{throw Fault.invalid}
                if let i=list.firstIndex(where:{v in
                    if case .text(let a)=v.0,case .text(let b)=key{return a.caseInsensitiveCompare(b) == .orderedSame}
                    return condition(v.0,key)
                }){return output[i].0}
                if args.count==4{return try eval(args[3],d+1)}
                throw Fault.na
            case "ROUND","ROUNDUP","ROUNDDOWN":
                guard args.count==2 else{throw Fault.invalid}
                let x=try numeric(eval(args[0],d+1)),p=try numeric(eval(args[1],d+1)).rounded(.towardZero)
                guard abs(p)<=308 else{throw Fault.numeric}
                let scale=pow(10,p)
                let rule:FloatingPointRoundingRule = name=="ROUNDUP" ? .awayFromZero:name=="ROUNDDOWN" ? .towardZero:.toNearestOrAwayFromZero
                return try checked((x*scale).rounded(rule)/scale)
            case "ABS":
                guard args.count==1 else{throw Fault.invalid};return .number(abs(try numeric(eval(args[0],d+1))))
            case "LOG10","LOG","LN","EXP","POWER":
                guard !args.isEmpty && args.count<=2 && (name=="LOG" || args.count==(name=="POWER" ? 2:1)) else{throw Fault.invalid}
                let x=try numeric(eval(args[0],d+1))
                if name=="EXP"{return try checked(exp(x))}
                if name=="POWER"{return try checked(pow(x,numeric(eval(args[1],d+1))))}
                guard x>0 else{throw Fault.numeric}
                if name=="LN"{return try checked(log(x))}
                if args.count==1{return try checked(log10(x))}
                let base=try numeric(eval(args[1],d+1))
                guard base>0,base != 1 else{throw Fault.numeric}
                return try checked(log(x)/log(base))
            case "SQRT":
                guard args.count==1 else{throw Fault.invalid};return try checked(sqrt(numeric(eval(args[0],d+1))))
            case "SUM","AVERAGE","MIN","MAX","COUNT","STDEV","STDEV.S","STDEV.P","STDEVP","VAR.S","VAR.P","VAR","VARP","MEDIAN","SUMSQ","GEOMEAN":
                guard !args.isEmpty else{throw Fault.invalid}
                var ns=[Double]()
                for a in args {
                    for (v,ref) in try values(a,d+1){
                        switch v{
                        case .number(let n):ns.append(n)
                        case .bool,.text:if !ref,let n=v.numeric{ns.append(n)}
                        case .blank:break
                        }
                    }
                }
                switch name{
                case "SUM":return try checked(ns.reduce(0,+))
                case "COUNT":return .number(Double(ns.count))
                case "MIN":return .number(ns.min() ?? 0)
                case "MAX":return .number(ns.max() ?? 0)
                case "AVERAGE":guard !ns.isEmpty else{throw Fault.division};return try checked(ns.reduce(0,+)/Double(ns.count))
                case "SUMSQ":return try checked(ns.reduce(0){$0+$1*$1})
                case "MEDIAN":
                    guard !ns.isEmpty else{throw Fault.numeric}
                    let mid=ns.count/2,ordered=ns.sorted()
                    return try checked(ns.count%2==1 ? ordered[mid]:ordered[mid-1]/2+ordered[mid]/2)
                case "GEOMEAN":
                    guard !ns.isEmpty,ns.allSatisfy({$0>0}) else{throw Fault.numeric}
                    return try checked(exp(ns.reduce(0){$0+log($1)}/Double(ns.count)))
                default:
                    let sample=["STDEV","STDEV.S","VAR","VAR.S"].contains(name)
                    let denominator=ns.count-(sample ? 1:0)
                    guard denominator>0 else{throw Fault.division}
                    var mean=0.0,m2=0.0
                    for (i,x) in ns.enumerated(){let delta=x-mean;mean+=delta/Double(i+1);m2+=delta*(x-mean)}
                    let result=max(0,m2/Double(denominator))
                    return try checked(name.hasPrefix("VAR") ? result:sqrt(result))
                }
            default:throw Fault.unsupported
            }
        }
    }
}
