// Draws the shared story-mode entry boards. Usage: swift story-art.swift <art folder>
// Original CoreGraphics artwork; does not generate story packs.
import AppKit
import CoreGraphics
import Foundation

let art = URL(fileURLWithPath: CommandLine.arguments.count > 1 ? CommandLine.arguments[1] : "out")
try? FileManager.default.createDirectory(at: art, withIntermediateDirectories: true)
var out = art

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



enum Face { case calm, happy, surprised }

func face(_ c: CGContext, _ x: CGFloat, _ y: CGFloat, _ s: CGFloat, _ f: Face, blush: UInt32) {
    switch f {
    case .calm:
        fill(c, CGPath(ellipseIn: CGRect(x: x - 44 * s, y: y - 20 * s, width: 22 * s, height: 34 * s), transform: nil), black)
        fill(c, CGPath(ellipseIn: CGRect(x: x + 22 * s, y: y - 20 * s, width: 22 * s, height: 34 * s), transform: nil), black)
        fill(c, circle(x - 30 * s, y - 10 * s, 5 * s), white); fill(c, circle(x + 36 * s, y - 10 * s, 5 * s), white)
        let m = CGMutablePath(); m.move(to: CGPoint(x: x - 16 * s, y: y + 30 * s))
        m.addQuadCurve(to: CGPoint(x: x + 16 * s, y: y + 30 * s), control: CGPoint(x: x, y: y + 46 * s))
        stroke(c, m, black, 7 * s)
    case .happy:
        for dx in [-33, 33] as [CGFloat] {
            let e = CGMutablePath(); e.move(to: CGPoint(x: x + (dx - 16) * s, y: y + 6 * s))
            e.addQuadCurve(to: CGPoint(x: x + (dx + 16) * s, y: y + 6 * s), control: CGPoint(x: x + dx * s, y: y - 26 * s))
            stroke(c, e, black, 8 * s)
        }
        let m = CGMutablePath(); m.move(to: CGPoint(x: x - 24 * s, y: y + 24 * s))
        m.addQuadCurve(to: CGPoint(x: x + 24 * s, y: y + 24 * s), control: CGPoint(x: x, y: y + 66 * s)); m.closeSubpath()
        stroke(c, m, black, 7 * s); fill(c, m, rgb(0xd8344a))
    case .surprised:
        for dx in [-33, 33] as [CGFloat] {
            fill(c, circle(x + dx * s, y - 4 * s, 19 * s), black); fill(c, circle(x + dx * s, y - 4 * s, 12 * s), white)
            fill(c, circle(x + dx * s, y - 4 * s, 6 * s), black)
        }
        fill(c, CGPath(ellipseIn: CGRect(x: x - 11 * s, y: y + 26 * s, width: 22 * s, height: 28 * s), transform: nil), black)
    }
    c.setFillColor(rgb(blush, 0.55))
    c.fillEllipse(in: CGRect(x: x - 78 * s, y: y + 14 * s, width: 30 * s, height: 18 * s))
    c.fillEllipse(in: CGRect(x: x + 48 * s, y: y + 14 * s, width: 30 * s, height: 18 * s))
}

// The lantern: a paper lantern with dark caps, ribs across it and a tassel.
func lantern(_ c: CGContext, _ x: CGFloat, _ y: CGFloat, _ s: CGFloat, _ f: Face? = .calm, lit: Bool = true) {
    let body = CGPath(ellipseIn: CGRect(x: x - 150 * s, y: y - 170 * s, width: 300 * s, height: 340 * s), transform: nil)
    // The tassel, behind the body.
    let t = CGMutablePath(); t.move(to: CGPoint(x: x, y: y + 190 * s)); t.addLine(to: CGPoint(x: x, y: y + 250 * s))
    stroke(c, t, black, 16 * s); stroke(c, t, rgb(0xffc93d), 7 * s)
    fill(c, circle(x, y + 262 * s, 20 * s), black); fill(c, circle(x, y + 262 * s, 13 * s), rgb(0xffc93d))
    stroke(c, body, black, 16 * s); fill(c, body, rgb(0xff5a36))
    c.saveGState(); c.addPath(body); c.clip()
    if lit { radial(c, CGPoint(x: x, y: y + 20 * s), 190 * s, [rgb(0xffe08a, 0.9), rgb(0xffe08a, 0)]) }
    for i in -3...3 {
        let ry = y + CGFloat(i) * 46 * s
        let rib = CGMutablePath(); rib.move(to: CGPoint(x: x - 160 * s, y: ry))
        rib.addQuadCurve(to: CGPoint(x: x + 160 * s, y: ry), control: CGPoint(x: x, y: ry + 22 * s))
        stroke(c, rib, rgb(0xb5301a, 0.5), 4 * s)
    }
    c.setFillColor(rgb(0xffffff, 0.3)); c.fillEllipse(in: CGRect(x: x - 120 * s, y: y - 150 * s, width: 110 * s, height: 150 * s))
    c.restoreGState()
    for cy in [y - 176 * s, y + 176 * s] {
        let cap = rr(CGRect(x: x - 76 * s, y: cy - 18 * s, width: 152 * s, height: 36 * s), 12 * s)
        stroke(c, cap, black, 14 * s); fill(c, cap, rgb(0x2b2440))
    }
    if let f = f { face(c, x, y - 4 * s, 1.5 * s, f, blush: 0xffd0c0) }
}

// The bell: a round bell with a slit, a ribbon bow on top.
func bell(_ c: CGContext, _ x: CGFloat, _ y: CGFloat, _ s: CGFloat, _ f: Face? = .calm) {
    for dx in [-1, 1] as [CGFloat] {
        let bow = poly([(x, y - 150 * s), (x + dx * 110 * s, y - 214 * s), (x + dx * 110 * s, y - 106 * s)])
        stroke(c, bow, black, 16 * s); fill(c, bow, rgb(0x35a8ff))
    }
    fill(c, circle(x, y - 154 * s, 30 * s), black); fill(c, circle(x, y - 154 * s, 20 * s), rgb(0x7cc8ff))
    let body = circle(x, y + 20 * s, 168 * s)
    stroke(c, body, black, 16 * s); fill(c, body, rgb(0xffc93d))
    c.saveGState(); c.addPath(body); c.clip()
    c.setFillColor(rgb(0xd98e12, 0.55)); c.fillEllipse(in: CGRect(x: x - 150 * s, y: y + 70 * s, width: 300 * s, height: 160 * s))
    c.setFillColor(rgb(0xffffff, 0.34)); c.fillEllipse(in: CGRect(x: x - 130 * s, y: y - 140 * s, width: 120 * s, height: 130 * s))
    c.restoreGState()
    // The band and the slit under the face.
    let band = CGMutablePath(); band.move(to: CGPoint(x: x - 166 * s, y: y + 66 * s))
    band.addQuadCurve(to: CGPoint(x: x + 166 * s, y: y + 66 * s), control: CGPoint(x: x, y: y + 96 * s))
    stroke(c, band, black, 9 * s)
    let slit = CGMutablePath(); slit.move(to: CGPoint(x: x, y: y + 104 * s)); slit.addLine(to: CGPoint(x: x, y: y + 160 * s))
    stroke(c, slit, black, 12 * s)
    fill(c, circle(x, y + 104 * s, 13 * s), black)
    if let f = f { face(c, x, y - 20 * s, 1.5 * s, f, blush: 0xff9a6a) }
}

// ---------------------------------------------------------------- Entry's mode board (1160x460, as the skin's)

out = art
func board(_ name: String, open: Bool) {
    draw(name, 1160, 460) { c in
        let r = open ? CGRect(x: 110, y: 55, width: 940, height: 350) : CGRect(x: 110, y: 162, width: 940, height: 136)
        plate(c, r, radius: 24, color: 0xb8344a, outline: 8)
        let inset = open ? CGRect(x: 182, y: 188, width: 796, height: 196) : CGRect(x: 182, y: 188, width: 796, height: 84)
        fill(c, rr(inset, 10), rgb(0xf0a3a8))
        if open {
            lantern(c, 196, 118, 0.22, .happy)
            bell(c, 962, 122, 0.22, .happy)
        }
    }
}
board("story_board_open.png", open: true)
board("story_board_closed.png", open: false)
print("done")
