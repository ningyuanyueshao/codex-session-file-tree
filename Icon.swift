import Foundation
import CoreGraphics
import ImageIO
import UniformTypeIdentifiers

let target = URL(fileURLWithPath: CommandLine.arguments[1],isDirectory:true)
func color(_ r:CGFloat,_ g:CGFloat,_ b:CGFloat,_ a:CGFloat = 1) -> CGColor { CGColor(red:r/255,green:g/255,blue:b/255,alpha:a) }
let sRGB = CGColorSpace(name:CGColorSpace.sRGB)!
for n in [16,32,128,256,512] {
    for factor in [1,2] {
        let size = n * factor
        let ctx = CGContext(data:nil,width:size,height:size,bitsPerComponent:8,bytesPerRow:size*4,space:sRGB,bitmapInfo:CGImageAlphaInfo.premultipliedLast.rawValue)!
        ctx.scaleBy(x:CGFloat(size)/1024,y:CGFloat(size)/1024)
        let bounds = CGRect(x:98,y:98,width:828,height:828)
        let outer = CGPath(roundedRect:bounds,cornerWidth:191,cornerHeight:191,transform:nil)
        ctx.saveGState()
        ctx.setShadow(offset:CGSize(width:0,height:-16),blur:26,color:color(24,45,110,0.28))
        ctx.addPath(outer); ctx.setFillColor(color(69,89,220));ctx.fillPath();ctx.restoreGState()
        ctx.saveGState()
        ctx.addPath(outer);ctx.clip()
        let gradient = CGGradient(colorsSpace:sRGB,colors:[color(86,190,255),color(31,126,242),color(74,66,211)] as CFArray,locations:[0,0.5,1])!
        ctx.drawLinearGradient(gradient,start:CGPoint(x:170,y:925),end:CGPoint(x:850,y:65),options:[.drawsBeforeStartLocation,.drawsAfterEndLocation])
        ctx.addPath(outer);ctx.setStrokeColor(color(255,255,255,0.30));ctx.setLineWidth(9);ctx.strokePath();ctx.restoreGState()
        ctx.saveGState()
        let tab = CGMutablePath()
        tab.move(to:CGPoint(x:213,y:506));tab.addLine(to:CGPoint(x:213,y:690))
        tab.addQuadCurve(to:CGPoint(x:279,y:754),control:CGPoint(x:213,y:754))
        tab.addLine(to:CGPoint(x:415,y:754))
        tab.addCurve(to:CGPoint(x:506,y:697),control1:CGPoint(x:461,y:754),control2:CGPoint(x:466,y:697))
        tab.addLine(to:CGPoint(x:744,y:697))
        tab.addQuadCurve(to:CGPoint(x:811,y:631),control:CGPoint(x:811,y:697))
        tab.addLine(to:CGPoint(x:811,y:506));tab.closeSubpath()
        ctx.addPath(tab);ctx.setFillColor(color(188,224,255));ctx.fillPath()
        ctx.setShadow(offset:CGSize(width:0,height:-13),blur:27,color:color(8,24,123,0.34))
        let face = CGPath(roundedRect:CGRect(x:213,y:275,width:598,height:350),cornerWidth:68,cornerHeight:68,transform:nil)
        ctx.addPath(face);ctx.setFillColor(color(253,254,255));ctx.fillPath();ctx.restoreGState()
        ctx.setLineWidth(49);ctx.setLineJoin(.round);ctx.setLineCap(.round);ctx.setStrokeColor(color(41,117,236))
        ctx.beginPath()
        ctx.move(to:CGPoint(x:406,y:518));ctx.addLine(to:CGPoint(x:338,y:451));ctx.addLine(to:CGPoint(x:406,y:383))
        ctx.move(to:CGPoint(x:618,y:518));ctx.addLine(to:CGPoint(x:686,y:451));ctx.addLine(to:CGPoint(x:618,y:383))
        ctx.move(to:CGPoint(x:544,y:551));ctx.addLine(to:CGPoint(x:480,y:350));ctx.strokePath()
        let out = target.appendingPathComponent("icon_\(n)x\(n)"+(factor == 2 ? "@2x" : "")+".png")
        let writer = CGImageDestinationCreateWithURL(out as CFURL,UTType.png.identifier as CFString,1,nil)!
        CGImageDestinationAddImage(writer,ctx.makeImage()!,nil)
        precondition(CGImageDestinationFinalize(writer))
    }
}

// Use the PNG-based Apple Icon Image container directly.
func lengthData(_ value: Int) -> Data {
    var n = UInt32(value).bigEndian
    return withUnsafeBytes(of:&n) { Data($0) }
}
var blocks = Data()
for (n,lo,hi) in [(16,"icp4","ic11"),(32,"icp5","ic12"),(128,"ic07","ic13"),(256,"ic08","ic14"),(512,"ic09","ic10")] {
    for (suffix,tag) in [("",lo),("@2x",hi)] {
        let url = target.appendingPathComponent("icon_\(n)x\(n)"+suffix+".png")
        let payload = try Data(contentsOf:url)
        blocks += Data(tag.utf8)+lengthData(payload.count+8)+payload
    }
}
let container = Data("icns".utf8)+lengthData(blocks.count+8)+blocks
try container.write(to:URL(fileURLWithPath:CommandLine.arguments[2]))
