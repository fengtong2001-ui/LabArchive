// Test-only POSIX counterparts. These do not certify AppKit, NSFileCoordinator,
// Darwin copyfile extended attributes, or an installed native application.
import Glibc
import Foundation
struct NSColor { init(srgbRed:CGFloat,green:CGFloat,blue:CGFloat,alpha:CGFloat) {} }
struct NSFileCoordinator {
    struct WritingOptions: OptionSet {
        let rawValue:Int
        static let forReplacing=Self(rawValue:1)
    }
    init(filePresenter:Any?) {}
    func coordinate(writingItemAt url:URL,options:WritingOptions,error:inout NSError?,_ body:(URL)->Void) {
        body(url)
    }
}
typealias copyfile_flags_t=UInt32
let COPYFILE_DATA:UInt32=1
let COPYFILE_METADATA:UInt32=2
let COPYFILE_XATTR:UInt32=4
let RENAME_EXCL:UInt32=4
func fcopyfile(_ src:Int32,_ dst:Int32,_ unused:OpaquePointer?,_ flags:copyfile_flags_t)->Int32 {
    if flags & COPYFILE_DATA != 0 {
        var buf=[UInt8](repeating:0,count:65536)
        while true {
            let size=buf.withUnsafeMutableBytes { Glibc.read(src,$0.baseAddress,65536) }
            if size<0 { if errno==EINTR { continue };return -1 }
            if size==0 { break }
            var offset=0
            while offset<size {
                let n=buf.withUnsafeBytes { Glibc.write(dst,$0.baseAddress!.advanced(by:offset),size-offset) }
                if n<0 && errno==EINTR { continue }
                if n<=0 { return -1 }
                offset+=n
            }
        }
    }
    if flags & COPYFILE_METADATA != 0 {
        var s=stat()
        guard fstat(src,&s)==0,fchmod(dst,s.st_mode & 0o7777)==0 else {return -1}
    }
    return 0
}
@_silgen_name("renameat2")
func linux_renameat2(_ fromFD:Int32,_ from:UnsafePointer<CChar>,_ toFD:Int32,_ to:UnsafePointer<CChar>,_ flags:UInt32)->Int32
func renameatx_np(_ old:Int32,_ from:String,_ new:Int32,_ to:String,_ flags:UInt32)->Int32 {
    precondition(flags==RENAME_EXCL)
    return from.withCString { a in to.withCString { b in linux_renameat2(old,a,new,b,1) } }
}
