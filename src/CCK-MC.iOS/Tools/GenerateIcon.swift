import AppKit
import CoreGraphics
import ImageIO
import UniformTypeIdentifiers
let size = 1024
let ctx = CGContext(data: nil, width: size, height: size, bitsPerComponent: 8, bytesPerRow: size*4, space: CGColorSpace(name: CGColorSpace.sRGB)!, bitmapInfo: CGImageAlphaInfo.noneSkipLast.rawValue)!
func color(_ r: CGFloat,_ g: CGFloat,_ b: CGFloat) -> CGColor { CGColor(red:r,green:g,blue:b,alpha:1) }
let navy = color(0.095,0.23,0.34), white = color(0.96,0.98,1), cyan = color(0.35,0.76,0.87)
ctx.setFillColor(navy); ctx.fill(CGRect(x:0,y:0,width:1024,height:1024))
func line(_ points: [CGPoint], _ width: CGFloat, _ ink: CGColor) {
    ctx.setStrokeColor(ink); ctx.setLineWidth(width); ctx.setLineCap(.round); ctx.setLineJoin(.round)
    ctx.beginPath(); ctx.addLines(between:points); ctx.strokePath()
}
// Stylized caliper: fixed jaw, measuring beam and sliding jaw.
line([CGPoint(x:215,y:820),CGPoint(x:215,y:505),CGPoint(x:305,y:505)],46,white)
line([CGPoint(x:215,y:735),CGPoint(x:805,y:735)],42,white)
line([CGPoint(x:570,y:820),CGPoint(x:570,y:505),CGPoint(x:480,y:505)],46,cyan)
for i in 0..<8 { let x = CGFloat(290+i*62); line([CGPoint(x:x,y:713),CGPoint(x:x,y:i%2 == 0 ? 655 : 680)],12,white) }
let graphics = NSGraphicsContext(cgContext:ctx, flipped:false)
NSGraphicsContext.saveGraphicsState(); NSGraphicsContext.current = graphics
func title(_ value:String, _ y:CGFloat, _ font:NSFont, _ ink:NSColor) {
    let a:[NSAttributedString.Key:Any] = [.font:font,.foregroundColor:ink]
    let s = value.size(withAttributes:a)
    value.draw(at:CGPoint(x:(1024-s.width)/2,y:y),withAttributes:a)
}
title("VCK",270,NSFont.systemFont(ofSize:190,weight:.heavy),.white)
title("METROLOGY",180,NSFont.systemFont(ofSize:65,weight:.semibold),NSColor(cgColor:cyan)!)
NSGraphicsContext.restoreGraphicsState()
let url = URL(fileURLWithPath:"Assets.xcassets/AppIcon.appiconset/AppIcon.png")
let dest = CGImageDestinationCreateWithURL(url as CFURL, UTType.png.identifier as CFString, 1,nil)!
CGImageDestinationAddImage(dest,ctx.makeImage()!,nil)
guard CGImageDestinationFinalize(dest) else { fatalError("Icon PNG failed") }
