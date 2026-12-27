// Compile with swift from the project root. Each tile contains one glyph.
import AppKit
let tile = 256
let image = NSBitmapImageRep(bitmapDataPlanes:nil,pixelsWide:tile*4,pixelsHigh:tile,bitsPerSample:8,samplesPerPixel:4,hasAlpha:true,isPlanar:false,colorSpaceName:.deviceRGB,bytesPerRow:0,bitsPerPixel:0)!
NSGraphicsContext.current = NSGraphicsContext(bitmapImageRep:image)
NSColor.black.setFill()
NSRect(x:0,y:0,width:tile*4,height:tile).fill()
let font = NSFont(name:"PingFangSC-Semibold", size:232) ?? NSFont.boldSystemFont(ofSize:232)
for (i,c) in "齐楚燕赵".enumerated() {
    let label = NSAttributedString(string:String(c),attributes:[.font:font,.foregroundColor:NSColor.white])
    let box = CTLineGetBoundsWithOptions(CTLineCreateWithAttributedString(label), [.useGlyphPathBounds])
    let context=NSGraphicsContext.current!.cgContext
    context.textPosition=CGPoint(x:CGFloat(i*tile+tile/2)-box.midX,y:128-box.midY)
    CTLineDraw(CTLineCreateWithAttributedString(label),context)
}
try image.representation(using:.png, properties:[:])!.write(to:URL(fileURLWithPath:"Game/Assets/Resources/Siege/Standards.png"))
