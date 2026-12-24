// Draws world mode's board on Entry and its mark. Usage: swift world-art.swift <output folder>
// Everything is drawn here from shapes; no existing artwork is read.
import AppKit
import CoreGraphics
import Foundation

let out = URL(fileURLWithPath: CommandLine.arguments.count > 1 ? CommandLine.arguments[1] : "out")
try? FileManager.default.createDirectory(at: out, withIntermediateDirectories: true)

func rgb(_ hex: UInt32, _ a: CGFloat = 1) -> CGColor {
    CGColor(srgbRed: CGFloat((hex >> 16) & 255) / 255, green: CGFloat((hex >> 8) & 255) / 255, blue: CGFloat(hex & 255) / 255, alpha: a)
}
let black = rgb(0x000000), white = rgb(0xffffff)

// A canvas with the origin at the top left, like the game's skin coordinates.
func draw(_ name: String, _ w: Int, _ h: Int, _ body: (CGContext) -> Void) {
    let space = CGColorSpace(name: CGColorSpace.sRGB)!
    let c = CGContext(data: nil, width: w, height: h, bitsPerComponent: 8, bytesPerRow: 0, space: space,
                      bitmapInfo: CGImageAlphaInfo.premultipliedLast.rawValue)!
    c.translateBy(x: 0, y: CGFloat(h)); c.scaleBy(x: 1, y: -1)
    c.setAllowsAntialiasing(true); c.interpolationQuality = .high
    body(c)
    let rep = NSBitmapImageRep(cgImage: c.makeImage()!)
    try! rep.representation(using: .png, properties: [:])!.write(to: out.appendingPathComponent(name))
}

func rr(_ r: CGRect, _ radius: CGFloat) -> CGPath { CGPath(roundedRect: r, cornerWidth: min(radius, r.width / 2), cornerHeight: min(radius, r.height / 2), transform: nil) }
func fill(_ c: CGContext, _ p: CGPath, _ color: CGColor) { c.addPath(p); c.setFillColor(color); c.fillPath() }
func stroke(_ c: CGContext, _ p: CGPath, _ color: CGColor, _ width: CGFloat) {
    c.addPath(p); c.setStrokeColor(color); c.setLineWidth(width); c.setLineJoin(.round); c.setLineCap(.round); c.strokePath()
}
func gradient(_ c: CGContext, _ p: CGPath, _ colors: [CGColor], _ from: CGPoint, _ to: CGPoint) {
    c.saveGState(); c.addPath(p); c.clip()
    let g = CGGradient(colorsSpace: CGColorSpace(name: CGColorSpace.sRGB)!, colors: colors as CFArray, locations: nil)!
    c.drawLinearGradient(g, start: from, end: to, options: [.drawsBeforeStartLocation, .drawsAfterEndLocation])
    c.restoreGState()
}
func circle(_ x: CGFloat, _ y: CGFloat, _ r: CGFloat) -> CGPath { CGPath(ellipseIn: CGRect(x: x - r, y: y - r, width: r * 2, height: r * 2), transform: nil) }

// The skin's plate look: a black outline, a flat colour, a light edge on top and a dark one below.
func plate(_ c: CGContext, _ r: CGRect, radius: CGFloat, color: UInt32, outline: CGFloat = 6, shadow: Bool = true) {
    if shadow {
        c.saveGState(); c.setShadow(offset: CGSize(width: 0, height: -6), blur: 8, color: rgb(0, 0.45))
        fill(c, rr(r, radius), black); c.restoreGState()
    }
    fill(c, rr(r, radius), black)
    let inner = r.insetBy(dx: outline, dy: outline)
    fill(c, rr(inner, radius - outline), rgb(color))
    c.saveGState(); c.addPath(rr(inner, radius - outline)); c.clip()
    c.setFillColor(rgb(0xffffff, 0.55)); c.fill(CGRect(x: inner.minX, y: inner.minY, width: inner.width, height: 4))
    c.setFillColor(rgb(0x000000, 0.28)); c.fill(CGRect(x: inner.minX, y: inner.maxY - 5, width: inner.width, height: 5))
    c.restoreGState()
}

// A drum seen from its face: a coloured body ring with studs round a cream head.
func drum(_ c: CGContext, _ x: CGFloat, _ y: CGFloat, _ r: CGFloat, _ color: UInt32) {
    fill(c, circle(x, y, r), black)
    fill(c, circle(x, y, r * 0.9), rgb(color))
    for i in 0..<12 {
        let a = CGFloat(i) * .pi / 6 + .pi / 12
        fill(c, circle(x + cos(a) * r * 0.78, y + sin(a) * r * 0.78, r * 0.06), rgb(0xffe9a8))
    }
    fill(c, circle(x, y, r * 0.66), black)
    fill(c, circle(x, y, r * 0.58), rgb(0xfff4dc))
    c.saveGState(); c.addPath(circle(x, y, r * 0.58)); c.clip()
    fill(c, circle(x + r * 0.12, y + r * 0.14, r * 0.62), rgb(0xf0dcb4, 0.55))
    c.restoreGState()
    // The mark on the head: two commas chasing each other.
    for turn in [0, CGFloat.pi] {
        let p = CGMutablePath()
        p.addArc(center: CGPoint(x: x, y: y), radius: r * 0.27, startAngle: turn - 1.0, endAngle: turn + 1.35, clockwise: false)
        stroke(c, p, rgb(color), r * 0.12)
        fill(c, circle(x + cos(turn - 1.0) * r * 0.27, y + sin(turn - 1.0) * r * 0.27, r * 0.13), rgb(color))
    }
}
let red: UInt32 = 0xf0502d, blue: UInt32 = 0x3aa9c9

// A paper lantern: ribs over a glow, a black cap and foot.
func lantern(_ c: CGContext, _ x: CGFloat, _ y: CGFloat, _ w: CGFloat, _ h: CGFloat, _ color: UInt32) {
    let body = CGRect(x: x - w / 2, y: y - h / 2, width: w, height: h)
    fill(c, rr(body.insetBy(dx: -4, dy: -4), w * 0.44), black)
    fill(c, rr(CGRect(x: x - w * 0.28, y: body.minY - h * 0.1 - 3, width: w * 0.56, height: h * 0.2), 3), black)
    fill(c, rr(CGRect(x: x - w * 0.28, y: body.maxY - h * 0.1 + 3, width: w * 0.56, height: h * 0.2), 3), black)
    gradient(c, rr(body, w * 0.42), [rgb(0xfff0b8), rgb(color)], CGPoint(x: x - w * 0.1, y: y), CGPoint(x: x + w * 0.62, y: y + h * 0.2))
    c.saveGState(); c.addPath(rr(body, w * 0.42)); c.clip()
    for i in 1..<6 {
        c.setFillColor(rgb(0x5a1408, 0.3)); c.fill(CGRect(x: body.minX, y: body.minY + h * CGFloat(i) / 6 - 1, width: w, height: 2))
    }
    c.restoreGState()
}

// A cord from one point to another that hangs through, with lanterns on it.
func lanterns(_ c: CGContext, _ from: CGPoint, _ to: CGPoint, sag: CGFloat, count: Int, _ w: CGFloat, _ h: CGFloat) {
    let cord = CGMutablePath(); cord.move(to: from)
    cord.addQuadCurve(to: to, control: CGPoint(x: (from.x + to.x) / 2, y: (from.y + to.y) / 2 + sag * 2))
    stroke(c, cord, black, 4)
    for i in 0..<count {
        let t = (CGFloat(i) + 0.5) / CGFloat(count)
        let x = from.x + (to.x - from.x) * t, y = from.y + (to.y - from.y) * t + sag * 4 * t * (1 - t)
        lantern(c, x, y + h * 0.62, w, h, i % 2 == 0 ? red : 0xf7a823)
    }
}

// The arcade's machine from the front: its sign, its screen and its two drums.
func cabinet(_ c: CGContext, _ x: CGFloat, _ y: CGFloat, _ s: CGFloat) {
    func box(_ left: CGFloat, _ top: CGFloat, _ w: CGFloat, _ h: CGFloat, _ r: CGFloat, _ color: UInt32) {
        let rect = CGRect(x: x + left * s, y: y + top * s, width: w * s, height: h * s)
        fill(c, rr(rect.insetBy(dx: -3, dy: -3), r * s + 3), black); fill(c, rr(rect, r * s), rgb(color))
    }
    box(-44, -58, 88, 118, 8, 0xc9331f)
    box(-50, -74, 100, 22, 8, 0xffd457)
    box(-38, -46, 76, 46, 4, 0x1d2b5c)
    c.setFillColor(rgb(0x8fe8ff)); c.fill(CGRect(x: x - 32 * s, y: y - 32 * s, width: 64 * s, height: 10 * s))
    c.setFillColor(rgb(0xffa04a)); c.fill(CGRect(x: x - 32 * s, y: y - 16 * s, width: 64 * s, height: 10 * s))
    drum(c, x - 25 * s, y + 24 * s, 23 * s, red)
    drum(c, x + 25 * s, y + 24 * s, 23 * s, blue)
}

draw("world_mark.png", 128, 128) { c in
    cabinet(c, 64, 70, 0.92)
}

// ---------------------------------------------------------------- Entry's mode board (1160x460, as the skin's)

func board(_ name: String, open: Bool) {
    draw(name, 1160, 460) { c in
        let r = open ? CGRect(x: 110, y: 55, width: 940, height: 350) : CGRect(x: 110, y: 162, width: 940, height: 136)
        plate(c, r, radius: 24, color: 0x8b3fae, outline: 8)
        let inset = open ? CGRect(x: 182, y: 188, width: 796, height: 196) : CGRect(x: 182, y: 188, width: 796, height: 84)
        fill(c, rr(inset, 10), rgb(0xe6c2f2))
        if open {
            lanterns(c, CGPoint(x: 236, y: 48), CGPoint(x: 924, y: 48), sag: 7, count: 11, 26, 30)
            cabinet(c, 184, 118, 0.8)
            cabinet(c, 976, 118, 0.8)
        }
    }
}
board("world_board_open.png", open: true)
board("world_board_closed.png", open: false)
print("done")
