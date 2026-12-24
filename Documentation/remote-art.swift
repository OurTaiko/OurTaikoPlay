// Draws the art of OurTaikoPlay's remote two-player play. Usage: swift remote-art.swift <output folder>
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
func radial(_ c: CGContext, _ center: CGPoint, _ radius: CGFloat, _ colors: [CGColor]) {
    let g = CGGradient(colorsSpace: CGColorSpace(name: CGColorSpace.sRGB)!, colors: colors as CFArray, locations: nil)!
    c.drawRadialGradient(g, startCenter: center, startRadius: 0, endCenter: center, endRadius: radius, options: [])
}
func circle(_ x: CGFloat, _ y: CGFloat, _ r: CGFloat) -> CGPath { CGPath(ellipseIn: CGRect(x: x - r, y: y - r, width: r * 2, height: r * 2), transform: nil) }
func poly(_ pts: [(CGFloat, CGFloat)]) -> CGPath {
    let p = CGMutablePath(); p.move(to: CGPoint(x: pts[0].0, y: pts[0].1))
    for q in pts.dropFirst() { p.addLine(to: CGPoint(x: q.0, y: q.1)) }
    p.closeSubpath(); return p
}
func star(_ x: CGFloat, _ y: CGFloat, _ outer: CGFloat, _ inner: CGFloat, _ points: Int = 5, _ turn: CGFloat = -.pi / 2) -> CGPath {
    var pts: [(CGFloat, CGFloat)] = []
    for i in 0..<(points * 2) {
        let r = i % 2 == 0 ? outer : inner, a = turn + CGFloat(i) * .pi / CGFloat(points)
        pts.append((x + cos(a) * r, y + sin(a) * r))
    }
    return poly(pts)
}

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

// The line between the two: beads on an arc, small at the ends.
func beads(_ c: CGContext, _ from: CGPoint, _ to: CGPoint, lift: CGFloat, count: Int, size: CGFloat, outline: Bool = true) {
    for i in 0..<count {
        let t = (CGFloat(i) + 0.5) / CGFloat(count)
        let x = from.x + (to.x - from.x) * t, y = from.y + (to.y - from.y) * t - lift * 4 * t * (1 - t)
        let r = size * (0.62 + 0.38 * sin(t * .pi))
        if outline { fill(c, circle(x, y, r + 3), black) }
        let warm = rgb(0xffb03a), cool = rgb(0x7fe3f2)
        fill(c, circle(x, y, r), t < 0.5 ? warm : cool)
        fill(c, circle(x - r * 0.3, y - r * 0.3, r * 0.3), rgb(0xffffff, 0.8))
    }
}

// ---------------------------------------------------------------- room background: one evening sky over two towns

draw("remote_bg.png", 1920, 1080) { c in
    let all = CGRect(x: 0, y: 0, width: 1920, height: 1080)
    // 1P's side is the last of the sunset, 2P's already the blue hour.
    gradient(c, CGPath(rect: all, transform: nil), [rgb(0x7a2f3c), rgb(0x4a2c56), rgb(0x24305e), rgb(0x12395a)], CGPoint(x: 0, y: 300), CGPoint(x: 1920, y: 700))
    gradient(c, CGPath(rect: all, transform: nil), [rgb(0x0a0d26, 0.7), rgb(0x0a0d26, 0), rgb(0x0a0d26, 0.1)], CGPoint(x: 0, y: 0), CGPoint(x: 0, y: 1080))
    var seed: UInt64 = 20261223
    func next() -> CGFloat { seed = seed &* 6364136223846793005 &+ 1442695040888963407; return CGFloat((seed >> 33) % 10000) / 10000 }
    for _ in 0..<150 {
        let x = next() * 1920, y = next() * 520
        fill(c, circle(x, y, 0.8 + next() * 1.9), rgb(0xffffff, (0.15 + next() * 0.45) * (0.4 + 0.6 * x / 1920)))
    }
    radial(c, CGPoint(x: 250, y: 720), 620, [rgb(0xffa04a, 0.42), rgb(0xffa04a, 0)])
    radial(c, CGPoint(x: 1670, y: 640), 560, [rgb(0x6fd9ff, 0.26), rgb(0x6fd9ff, 0)])
    // Hills far away, then a row of roofs on each side; the middle stays open for what is between.
    for (base, height, color, alpha) in [(700.0, 90.0, UInt32(0x2a2348), 0.75), (760.0, 60.0, UInt32(0x1d1b3a), 0.85)] {
        let hills = CGMutablePath(); hills.move(to: CGPoint(x: -10, y: 1090))
        for i in 0...24 {
            let x = CGFloat(i) * 82 - 20
            hills.addLine(to: CGPoint(x: x, y: CGFloat(base) - CGFloat(height) * (0.5 + 0.5 * sin(x / 170 + CGFloat(base)))))
        }
        hills.addLine(to: CGPoint(x: 1940, y: 1090)); hills.closeSubpath()
        fill(c, hills, rgb(color, CGFloat(alpha)))
    }
    func house(_ x: CGFloat, _ w: CGFloat, _ top: CGFloat, _ light: UInt32) {
        c.setFillColor(rgb(0x0f1026)); c.fill(CGRect(x: x, y: top, width: w, height: 1080 - top))
        fill(c, poly([(x - 18, top + 6), (x + w * 0.18, top - 46), (x + w * 0.82, top - 46), (x + w + 18, top + 6)]), rgb(0x090a1a))
        let columns = max(1, Int(w / 46))
        for row in 0..<3 { for column in 0..<columns where next() > 0.38 {
            let cell = CGRect(x: x + 14 + CGFloat(column) * (w - 20) / CGFloat(columns), y: top + 22 + CGFloat(row) * 44, width: 22, height: 26)
            c.setFillColor(rgb(light, 0.5 + next() * 0.4)); c.fill(cell)
            c.setFillColor(rgb(0x0f1026)); c.fill(CGRect(x: cell.midX - 1.5, y: cell.minY, width: 3, height: 26))
        } }
    }
    var x: CGFloat = -30
    while x < 520 { let w = 90 + next() * 80; house(x, w, 800 + next() * 60 + x * 0.1, 0xffc65c); x += w + 10 }
    x = 1390
    while x < 1940 { let w = 90 + next() * 80; house(x, w, 860 + next() * 60 - (x - 1390) * 0.1, 0x9fe6ff); x += w + 10 }
    // The river between them, with both lights on it.
    let river = CGRect(x: 0, y: 900, width: 1920, height: 180)
    gradient(c, CGPath(rect: river, transform: nil), [rgb(0x141432, 0.75), rgb(0x0b1024, 0.95)], CGPoint(x: 0, y: 900), CGPoint(x: 0, y: 1080))
    for _ in 0..<90 {
        let lx = next() * 1920, ly = 912 + next() * 160, w = 30 + next() * 120
        fill(c, rr(CGRect(x: lx, y: ly, width: w, height: 3), 1.5), rgb(lx < 960 ? 0xffb35a : 0x7fdcff, 0.06 + next() * 0.16))
    }
    // One line of light over the sky, from town to town.
    c.saveGState(); c.setAlpha(0.32)
    beads(c, CGPoint(x: 150, y: 470), CGPoint(x: 1770, y: 470), lift: 330, count: 44, size: 5, outline: false)
    c.restoreGState()
    gradient(c, CGPath(rect: all, transform: nil), [rgb(0, 0.28), rgb(0, 0), rgb(0, 0.3)], CGPoint(x: 0, y: 0), CGPoint(x: 0, y: 1080))
}

// ---------------------------------------------------------------- icons

// The mode's mark: two drums and the line between them.
draw("remote_mark.png", 128, 128) { c in
    beads(c, CGPoint(x: 28, y: 52), CGPoint(x: 100, y: 52), lift: 30, count: 6, size: 6)
    drum(c, 36, 82, 31, red)
    drum(c, 92, 82, 31, blue)
}

// The seat nobody has taken yet: a drum's shadow, to be tinted and faded.
draw("remote_seat.png", 360, 360) { c in
    let body = CGMutablePath()
    body.addEllipse(in: CGRect(x: 40, y: 40, width: 280, height: 280))
    c.saveGState(); c.setShadow(offset: .zero, blur: 14, color: rgb(0, 0.5)); fill(c, body, rgb(0xffffff, 0.16)); c.restoreGState()
    c.setLineDash(phase: 0, lengths: [26, 20])
    stroke(c, circle(180, 180, 138), rgb(0xffffff, 0.75), 9)
    c.setLineDash(phase: 0, lengths: [])
    stroke(c, circle(180, 180, 92), rgb(0xffffff, 0.35), 6)
}

// A ring that widens round it: a call going out.
draw("remote_ring.png", 512, 512) { c in
    stroke(c, circle(256, 256, 236), rgb(0xffffff, 0.35), 22)
    stroke(c, circle(256, 256, 236), rgb(0xffffff), 8)
}

// ---------------------------------------------------------------- Entry's mode board (1160x460, as the skin's)

func board(_ name: String, open: Bool) {
    draw(name, 1160, 460) { c in
        let r = open ? CGRect(x: 110, y: 55, width: 940, height: 350) : CGRect(x: 110, y: 162, width: 940, height: 136)
        plate(c, r, radius: 24, color: 0x16907f, outline: 8)
        let inset = open ? CGRect(x: 182, y: 188, width: 796, height: 196) : CGRect(x: 182, y: 188, width: 796, height: 84)
        fill(c, rr(inset, 10), rgb(0x8fdccb))
        if open {
            // One drum at each end of the board and the line between them over its title.
            beads(c, CGPoint(x: 236, y: 92), CGPoint(x: 924, y: 92), lift: 12, count: 20, size: 5)
            drum(c, 190, 122, 50, red)
            drum(c, 970, 122, 50, blue)
        }
    }
}
board("remote_board_open.png", open: true)
board("remote_board_closed.png", open: false)
print("done")
