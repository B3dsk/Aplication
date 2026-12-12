import Foundation
import CoreGraphics
import ImageIO
import UniformTypeIdentifiers
let svg = try String(contentsOfFile: "../../branding/vck-metrology.svg", encoding: .utf8)
let size = 1024
let ctx = CGContext(data:nil,width:size,height:size,bitsPerComponent:8,bytesPerRow:size*4,space:CGColorSpace(name:CGColorSpace.sRGB)!,bitmapInfo:CGImageAlphaInfo.noneSkipLast.rawValue)!
func color(_ hex:String)->CGColor {
    let v=UInt32(hex,radix:16)!
    return CGColor(red:CGFloat((v>>16)&255)/255,green:CGFloat((v>>8)&255)/255,blue:CGFloat(v&255)/255,alpha:1)
}
ctx.setFillColor(color("04143D"));ctx.fill(CGRect(x:0,y:0,width:1024,height:1024))
let re=try NSRegularExpression(pattern:##"<path fill="#([A-Fa-f0-9]{6})" fill-rule="evenodd" d="([^"]+)""##)
let ns=svg as NSString
let matches=re.matches(in:svg,range:NSRange(location:0,length:ns.length))
precondition(matches.count==2)
for m in matches {
    let path=CGMutablePath()
    for part in ns.substring(with:m.range(at:2)).split(separator:"Z") {
        let coords=part.dropFirst().split(separator:" ").map { $0.split(separator:",").map { Double($0)! } }
        for (i,p) in coords.enumerated() {
            let pt=CGPoint(x:p[0],y:1024-p[1])
            if i==0 { path.move(to:pt) } else { path.addLine(to:pt) }
        }
        path.closeSubpath()
    }
    ctx.addPath(path);ctx.setFillColor(color(ns.substring(with:m.range(at:1))));ctx.fillPath(using:.evenOdd)
}
let url=URL(fileURLWithPath:"Assets.xcassets/AppIcon.appiconset/AppIcon.png")
let dest=CGImageDestinationCreateWithURL(url as CFURL,UTType.png.identifier as CFString,1,nil)!
CGImageDestinationAddImage(dest,ctx.makeImage()!,nil)
guard CGImageDestinationFinalize(dest) else { fatalError("PNG failed") }
