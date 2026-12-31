// Draws the app icon in the Mac's shape, from the same design as src/app.ico: swift mac/icon.swift out.png
import AppKit
let size = 1024
let c = CGContext(data: nil, width: size, height: size, bitsPerComponent: 8, bytesPerRow: 0, space: CGColorSpace(name: CGColorSpace.sRGB)!, bitmapInfo: CGImageAlphaInfo.premultipliedLast.rawValue)!
c.translateBy(x: 0, y: 1024); c.scaleBy(x: 1, y: -1)
func color(_ hex: Int) -> CGColor { CGColor(srgbRed: CGFloat(hex >> 16 & 255) / 255, green: CGFloat(hex >> 8 & 255) / 255, blue: CGFloat(hex & 255) / 255, alpha: 1) }
let tile = CGPath(roundedRect: CGRect(x: 100, y: 100, width: 824, height: 824), cornerWidth: 185, cornerHeight: 185, transform: nil)
c.saveGState(); c.addPath(tile); c.clip()
let g = CGGradient(colorsSpace: nil, colors: [color(0x1FA5A8), color(0x0E5866)] as CFArray, locations: [0, 1])!
c.drawLinearGradient(g, start: CGPoint(x: 100, y: 100), end: CGPoint(x: 924, y: 924), options: [])
c.restoreGState()
c.setFillColor(color(0xFFFFFF))
c.addPath(CGPath(roundedRect: CGRect(x: 190, y: 352, width: 644, height: 320), cornerWidth: 44, cornerHeight: 44, transform: nil)); c.fillPath()
c.setFillColor(color(0x0E5866))
for (x, w) in [(246, 62), (330, 22), (372, 14), (404, 52)] { c.fill(CGRect(x: x, y: 422, width: w, height: 180)) }
c.fill(CGRect(x: 512, y: 432, width: 260, height: 50))
c.fill(CGRect(x: 512, y: 542, width: 170, height: 50))
let rep = NSBitmapImageRep(cgImage: c.makeImage()!)
try! rep.representation(using: .png, properties: [:])!.write(to: URL(fileURLWithPath: CommandLine.arguments[1]))
