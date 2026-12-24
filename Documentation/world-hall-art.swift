// Draws the picture atlas of world mode's hall. Usage: swift world-hall-art.swift <fonts folder> <output folder>
// Writes hall_atlas.png and hall_atlas.txt (name x y w h, in pixels from the top left, one picture a line), which
// Editor/World/HallModel.cs lays on the hall. Everything is drawn here from shapes and the game's own fonts; no
// existing artwork is read. Pictures the hall colours itself (wave, crest, lantern, plaster, ...) are light grey.
import AppKit
import CoreGraphics
import CoreText
import Foundation

let fonts = URL(fileURLWithPath: CommandLine.arguments[1]), out = URL(fileURLWithPath: CommandLine.arguments[2])
func font(_ file: String, _ size: CGFloat) -> CTFont {
    let descriptors = CTFontManagerCreateFontDescriptorsFromURL(fonts.appendingPathComponent(file) as CFURL) as! [CTFontDescriptor]
    return CTFontCreateWithFontDescriptor(descriptors[0], size, nil)
}
let brush = "大江户勘亭流.otf", round = "ResourceHanRoundedCN-Heavy.ttf", latin = "DomCasualLTPro-Bold.ttf"

func rgb(_ hex: UInt32, _ a: CGFloat = 1) -> CGColor {
    CGColor(srgbRed: CGFloat((hex >> 16) & 255) / 255, green: CGFloat((hex >> 8) & 255) / 255, blue: CGFloat(hex & 255) / 255, alpha: a)
}
func grey(_ v: CGFloat, _ a: CGFloat = 1) -> CGColor { CGColor(srgbRed: v, green: v, blue: v, alpha: a) }
let space = CGColorSpace(name: CGColorSpace.sRGB)!
func rect(_ x: CGFloat, _ y: CGFloat, _ w: CGFloat, _ h: CGFloat) -> CGRect { CGRect(x: x, y: y, width: w, height: h) }
func rr(_ r: CGRect, _ radius: CGFloat) -> CGPath { CGPath(roundedRect: r, cornerWidth: min(radius, r.width / 2), cornerHeight: min(radius, r.height / 2), transform: nil) }
func fill(_ c: CGContext, _ p: CGPath, _ color: CGColor) { c.addPath(p); c.setFillColor(color); c.fillPath() }
func box(_ c: CGContext, _ r: CGRect, _ color: CGColor) { c.setFillColor(color); c.fill(r) }
func stroke(_ c: CGContext, _ p: CGPath, _ color: CGColor, _ width: CGFloat) {
    c.addPath(p); c.setStrokeColor(color); c.setLineWidth(width); c.setLineJoin(.round); c.setLineCap(.round); c.strokePath()
}
func circle(_ x: CGFloat, _ y: CGFloat, _ r: CGFloat) -> CGPath { CGPath(ellipseIn: CGRect(x: x - r, y: y - r, width: r * 2, height: r * 2), transform: nil) }
func line(_ pts: [(CGFloat, CGFloat)], closed: Bool = false) -> CGPath {
    let p = CGMutablePath(); p.move(to: CGPoint(x: pts[0].0, y: pts[0].1))
    for q in pts.dropFirst() { p.addLine(to: CGPoint(x: q.0, y: q.1)) }
    if closed { p.closeSubpath() }
    return p
}
func gradient(_ c: CGContext, _ p: CGPath, _ colors: [CGColor], _ from: CGPoint, _ to: CGPoint) {
    c.saveGState(); c.addPath(p); c.clip()
    c.drawLinearGradient(CGGradient(colorsSpace: space, colors: colors as CFArray, locations: nil)!, start: from, end: to, options: [.drawsBeforeStartLocation, .drawsAfterEndLocation])
    c.restoreGState()
}
func radial(_ c: CGContext, _ x: CGFloat, _ y: CGFloat, _ r: CGFloat, _ colors: [CGColor]) {
    c.drawRadialGradient(CGGradient(colorsSpace: space, colors: colors as CFArray, locations: nil)!, startCenter: CGPoint(x: x, y: y), startRadius: 0, endCenter: CGPoint(x: x, y: y), endRadius: r, options: [])
}
var seed: UInt64 = 20261224
func next() -> CGFloat { seed = seed &* 6364136223846793005 &+ 1442695040888963407; return CGFloat((seed >> 33) % 100000) / 100000 }

/// The outline of a text, centred on x, y.
func outline(_ text: String, _ file: String, _ size: CGFloat, _ x: CGFloat, _ y: CGFloat, vertical: Bool = false, spacing: CGFloat = 1) -> CGPath {
    let f = font(file, size), all = CGMutablePath()
    if vertical {
        let characters = Array(text)
        for (i, ch) in characters.enumerated() {
            all.addPath(outline(String(ch), file, size, x, y + (CGFloat(i) - CGFloat(characters.count - 1) / 2) * size * spacing))
        }
        return all
    }
    let laid = CTLineCreateWithAttributedString(NSAttributedString(string: text, attributes: [kCTFontAttributeName as NSAttributedString.Key: f]))
    for run in CTLineGetGlyphRuns(laid) as! [CTRun] {
        for i in 0..<CTRunGetGlyphCount(run) {
            var glyph = CGGlyph(), place = CGPoint.zero
            CTRunGetGlyphs(run, CFRange(location: i, length: 1), &glyph); CTRunGetPositions(run, CFRange(location: i, length: 1), &place)
            if let path = CTFontCreatePathForGlyph(f, glyph, nil) { all.addPath(path, transform: CGAffineTransform(a: 1, b: 0, c: 0, d: -1, tx: place.x, ty: 0)) }
        }
    }
    let bounds = all.boundingBoxOfPath
    var move = CGAffineTransform(translationX: x - bounds.midX, y: y - bounds.midY)
    return all.copy(using: &move)!
}

// ---------------------------------------------------------------- the atlas

let side = 2048, gutter = 8
struct Picture { let name: String; let w: Int; let h: Int; let wraps: Bool; let body: (CGContext, CGFloat, CGFloat) -> Void }
var pictures: [Picture] = []
/// A picture; one that wraps meets itself at its edges and is laid side by side.
func picture(_ name: String, _ w: Int, _ h: Int, wraps: Bool = false, _ body: @escaping (CGContext, CGFloat, CGFloat) -> Void) {
    pictures.append(Picture(name: name, w: w, h: h, wraps: wraps, body: body))
}
func canvas(_ w: Int, _ h: Int) -> CGContext {
    CGContext(data: nil, width: w, height: h, bitsPerComponent: 8, bytesPerRow: 0, space: space, bitmapInfo: CGImageAlphaInfo.noneSkipLast.rawValue)!
}

// ---------------------------------------------------------------- surfaces

let vermilion: UInt32 = 0xe8482c

// Polished stone, four slabs to a picture, brass between them and a small diamond where they meet.
picture("floor", 512, 512, wraps: true) { c, w, h in
    for (i, tone) in [UInt32(0x3a2f63), 0x33295a, 0x352b5e, 0x3e3268].enumerated() {
        let slab = rect(CGFloat(i % 2) * w / 2, CGFloat(i / 2) * h / 2, w / 2, h / 2)
        box(c, slab, rgb(tone))
        c.saveGState(); c.clip(to: slab)
        for _ in 0..<520 {
            let r = 0.6 + next() * next() * 3.6, tones: [UInt32] = [0x6b5a9a, 0x8a78b8, 0x241b45, 0x4f417c, 0xb78f6a]
            fill(c, circle(slab.minX + next() * slab.width, slab.minY + next() * slab.height, r), rgb(tones[Int(next() * 4.999)], 0.25 + next() * 0.4))
        }
        c.restoreGState()
    }
    for at in [CGFloat(0), w / 2, w] {
        box(c, rect(at - 2, 0, 4, h), rgb(0x9b7440)); box(c, rect(0, at - 2, w, 4), rgb(0x9b7440))
        box(c, rect(at - 0.7, 0, 1.4, h), rgb(0xe0b878)); box(c, rect(0, at - 0.7, w, 1.4), rgb(0xe0b878))
    }
    for x in [CGFloat(0), w / 2, w] { for y in [CGFloat(0), h / 2, h] {
        fill(c, line([(x - 20, y), (x, y - 20), (x + 20, y), (x, y + 20)], closed: true), rgb(0xe0b878))
        fill(c, line([(x - 15, y), (x, y - 15), (x + 15, y), (x, y + 15)], closed: true), rgb(0x7a2438))
    } }
}

// Boards of the stage the cabinets stand on.
picture("wood", 512, 512, wraps: true) { c, w, h in
    let tones: [UInt32] = [0x9a5f34, 0x8b522b, 0xa5683b, 0x935830, 0x86502c, 0x9e6236, 0x8f5530, 0xa06439]
    for i in 0..<8 {
        let y = CGFloat(i) * h / 8, board = rect(0, y, w, h / 8)
        box(c, board, rgb(tones[i]))
        c.saveGState(); c.clip(to: board)
        for _ in 0..<26 {
            let at = y + next() * h / 8, lift = (next() - 0.5) * 7, grain = CGMutablePath()
            grain.move(to: CGPoint(x: 0, y: at)); grain.addCurve(to: CGPoint(x: w, y: at), control1: CGPoint(x: w * 0.3, y: at + lift), control2: CGPoint(x: w * 0.7, y: at - lift))
            stroke(c, grain, next() > 0.4 ? rgb(0x4a2812, 0.12 + next() * 0.2) : rgb(0xffd9a0, 0.06 + next() * 0.1), 0.8 + next() * 1.6)
        }
        c.restoreGState()
        box(c, rect(0, y, w, 1.6), rgb(0xffdca8, 0.22)); box(c, rect(0, y + h / 8 - 2.5, w, 2.5), rgb(0x2a1206, 0.75))
        let joint = CGFloat((i * 197) % 512)
        box(c, rect(joint, y, 2.4, h / 8), rgb(0x2a1206, 0.7))
        for d in [CGFloat(-9), 11] { for q in [CGFloat(14), 50] { fill(c, circle(joint + d, y + q, 2.2), rgb(0x2a1206, 0.6)) } }
    }
}

// 青海波: waves of rings, to be coloured.
picture("wave", 256, 256, wraps: true) { c, w, h in
    box(c, rect(0, 0, w, h), grey(0.66))
    let r = w / 8
    for row in -4...12 {
        let y = CGFloat(row) * r
        for column in -1...5 {
            let x = CGFloat(column) * r * 2 + (row % 2 == 0 ? 0 : r)
            for (i, part) in [CGFloat(1), 0.84, 0.66, 0.48, 0.28].enumerated() { fill(c, circle(x, y + r, r * part), grey(i % 2 == 0 ? 0.98 : 0.6)) }
        }
    }
}

// 三つ巴, the three commas of a drum's head: each a round head whose tail runs along the outside of the next.
func tomoe(_ c: CGContext, _ m: CGFloat, _ r: CGFloat, _ color: CGColor) {
    for i in 0..<3 {
        let from = CGFloat(i) * .pi * 2 / 3 - .pi / 2, head = r * 0.335
        fill(c, circle(m + cos(from) * r * 0.45, m + sin(from) * r * 0.45, head), color)
        var outer: [(CGFloat, CGFloat)] = [], inner: [(CGFloat, CGFloat)] = []
        for k in 0...40 {
            let t = CGFloat(k) / 40, a = from + t * 3.3, u = min(1, t / 0.34), ease = u * u * (3 - 2 * u)
            let far = r * (0.785 + 0.215 * ease), near = min(far, r * (0.2 + 0.665 * ease + 0.135 * max(0, (t - 0.34) / 0.66)))
            outer.append((m + cos(a) * far, m + sin(a) * far)); inner.append((m + cos(a) * near, m + sin(a) * near))
        }
        fill(c, line(outer + inner.reversed(), closed: true), color)
    }
}

// A roundel of the floor before a cabinet: a drum's head and rings, to be coloured.
picture("crest", 384, 384) { c, w, h in
    let m = w / 2
    box(c, rect(0, 0, w, h), grey(0.98)); fill(c, circle(m, m, m * 0.955), grey(0.34)); fill(c, circle(m, m, m * 0.93), grey(0.86))
    for i in 0..<32 { let a = CGFloat(i) * .pi / 16; fill(c, circle(m + cos(a) * m * 0.86, m + sin(a) * m * 0.86, m * 0.032), grey(0.3)) }
    fill(c, circle(m, m, m * 0.79), grey(0.34)); fill(c, circle(m, m, m * 0.765), grey(0.98))
    tomoe(c, m, m * 0.55, grey(0.42))
    stroke(c, circle(m, m, m * 0.67), grey(0.42), 5)
}

picture("plaster", 256, 256, wraps: true) { c, w, h in
    box(c, rect(0, 0, w, h), grey(0.9))
    for _ in 0..<900 {
        let x = next() * w, y = next() * h, r = 1 + next() * 7, tone = next() > 0.5 ? grey(1, 0.05) : grey(0.6, 0.05)
        for dx in [-w, 0, w] { for dy in [-h, 0, h] { fill(c, circle(x + dx, y + dy, r), tone) } }
    }
}

// Upright slats, dark between them.
picture("slats", 256, 256, wraps: true) { c, w, h in
    box(c, rect(0, 0, w, h), rgb(0x150b0a))
    for i in 0..<8 {
        let x = CGFloat(i) * w / 8 + 4, slat = rect(x, 0, w / 8 - 8, h), tone: UInt32 = [0x6e3d22, 0x7a4627, 0x673820, 0x74411f][i % 4]
        gradient(c, CGPath(rect: slat, transform: nil), [rgb(tone), rgb(tone), rgb(0x3a1d10)], CGPoint(x: slat.minX, y: 0), CGPoint(x: slat.maxX, y: 0))
        c.saveGState(); c.clip(to: slat)
        for _ in 0..<7 { box(c, rect(slat.minX + next() * slat.width, 0, 0.8 + next(), h), rgb(next() > 0.5 ? 0x2a1206 : 0xd99a5e, 0.22)) }
        c.restoreGState()
        box(c, rect(slat.minX, 0, 1.8, h), rgb(0xffc98a, 0.35))
    }
}

// A backlit paper window with its lattice (組子).
picture("shoji", 256, 256, wraps: true) { c, w, h in
    gradient(c, CGPath(rect: rect(0, 0, w, h), transform: nil), [rgb(0xfff1cf), rgb(0xffe6b8), rgb(0xfff1cf)], .zero, CGPoint(x: 0, y: h))
    for _ in 0..<260 { let x = next() * w, y = next() * h; stroke(c, line([(x, y), (x + next() * 16 - 8, y + next() * 16 - 8)]), rgb(0xd9a860, 0.16), 1) }
    let wood = rgb(0x3b1d12), n: CGFloat = 4, s = w / n
    for i in 0...Int(n) { box(c, rect(CGFloat(i) * s - 3.5, 0, 7, h), wood); box(c, rect(0, CGFloat(i) * s - 3.5, w, 7), wood) }
    for i in 0..<Int(n) { for j in 0..<Int(n) where (i + j) % 2 == 0 {
        let x = CGFloat(i) * s, y = CGFloat(j) * s
        for p in [line([(x, y), (x + s, y + s)]), line([(x + s, y), (x, y + s)]), line([(x + s / 2, y), (x + s, y + s / 2), (x + s / 2, y + s), (x, y + s / 2)], closed: true)] { stroke(c, p, wood, 3) }
    } }
}

picture("ceiling", 256, 256, wraps: true) { c, w, h in
    box(c, rect(0, 0, w, h), rgb(0x2a2150))
    for _ in 0..<400 { fill(c, circle(next() * w, next() * h, 0.8 + next() * 1.2), rgb(0x130d2c, 0.6)) }
    box(c, rect(0, 0, w, 3), rgb(0x120b28)); box(c, rect(0, 0, 3, h), rgb(0x120b28))
    box(c, rect(0, 3, w, 2), rgb(0x54459a, 0.5)); box(c, rect(3, 0, 2, h), rgb(0x54459a, 0.5))
}

// ---------------------------------------------------------------- what stands and hangs in the hall

// A paper lantern unrolled: its ribs and one crest to each half, to be coloured.
picture("lantern", 256, 192) { c, w, h in
    gradient(c, CGPath(rect: rect(0, 0, w, h), transform: nil), [grey(0.74), grey(1), grey(1), grey(0.74)], .zero, CGPoint(x: 0, y: h))
    for i in 0..<14 { box(c, rect(0, CGFloat(i) * h / 14, w, 2), grey(0.45, 0.4)); box(c, rect(0, CGFloat(i) * h / 14 + 2, w, 2), grey(1, 0.5)) }
    for i in 0..<2 {
        let x = w * (0.25 + 0.5 * CGFloat(i)), y = h / 2
        fill(c, circle(x, y, 47), grey(0.12, 0.92)); fill(c, circle(x, y, 40), grey(1, 0.95))
        fill(c, outline("太", brush, 62, x, y), grey(0.1))
    }
    box(c, rect(0, 0, w, 12), grey(0.1)); box(c, rect(0, h - 12, w, 12), grey(0.1))
}

picture("noren", 512, 160) { c, w, h in
    box(c, rect(0, 0, w, h), rgb(0x23306e))
    for _ in 0..<700 { box(c, rect(next() * w, 0, 1, h), rgb(next() > 0.5 ? 0xffffff : 0, 0.03)) }
    for i in 0..<4 {
        let x = (CGFloat(i) + 0.5) * w / 4
        fill(c, circle(x, h * 0.55, 50), rgb(0xf5ead2))
        fill(c, outline(["お", "ん", "が", "く"][i], brush, 78, x, h * 0.55), rgb(0x23306e))
        if i > 0 { box(c, rect(CGFloat(i) * w / 4 - 1.5, h * 0.2, 3, h), rgb(0x0a0f2c)) }
    }
    box(c, rect(0, 0, w, 9), rgb(0x5a3018)); box(c, rect(0, h - 5, w, 5), rgb(0xf5ead2, 0.8))
}

// The head of the great drum, with its studs, and its lacquered body.
picture("skin", 256, 256) { c, w, h in
    let m = w / 2
    box(c, rect(0, 0, w, h), rgb(0xd9b27c)); radial(c, m, m, m * 1.05, [rgb(0xfdf2d8), rgb(0xf6e3bb), rgb(0xd9b27c)])
    for i in 0..<44 { let a = CGFloat(i) * .pi / 22; fill(c, circle(m + cos(a) * m * 0.93, m + sin(a) * m * 0.93, 5.4), rgb(0x2b1a10)); fill(c, circle(m + cos(a) * m * 0.93 - 1.4, m + sin(a) * m * 0.93 - 1.4, 1.8), rgb(0xffe3a8)) }
    tomoe(c, m, m * 0.5, rgb(0x1c1210))
}
picture("lacquer", 128, 128, wraps: true) { c, w, h in
    gradient(c, CGPath(rect: rect(0, 0, w, h), transform: nil), [rgb(0x7c1a12), rgb(0xd23a22), rgb(0xe9573a), rgb(0xd23a22), rgb(0x7c1a12)], .zero, CGPoint(x: 0, y: h))
    for _ in 0..<60 { box(c, rect(0, next() * h, w, 0.8 + next()), rgb(0x3d0a06, 0.18)) }
    for x in stride(from: CGFloat(8), to: w, by: 16) { for y in [CGFloat(7), h - 7] { fill(c, circle(x, y, 4), rgb(0x2b1a10)); fill(c, circle(x - 1, y - 1, 1.4), rgb(0xffe3a8)) } }
}

// A straw-wrapped barrel (菰樽) unrolled, and its lid.
picture("barrel", 256, 192) { c, w, h in
    box(c, rect(0, 0, w, h), rgb(0xf2e4c4))
    for _ in 0..<900 { let x = next() * w, y = next() * h; stroke(c, line([(x, y), (x + 1 - next() * 2, y + 10)]), rgb(0xa88448, 0.18), 1) }
    for i in 0..<2 {
        let x = w * (0.25 + 0.5 * CGFloat(i))
        fill(c, circle(x, h / 2, 58), rgb(i == 0 ? vermilion : 0x24478f)); fill(c, circle(x, h / 2, 50), rgb(0xf7efd9))
        fill(c, outline(i == 0 ? "祭" : "鼓", brush, 80, x, h / 2), rgb(0x1a1210))
    }
    for y in [CGFloat(12), h - 24] { for k in 0..<3 { box(c, rect(0, y + CGFloat(k) * 5 - 2, w, 4), rgb(k == 1 ? 0xd9b878 : 0x9c7a44)) } }
}
picture("lid", 96, 96) { c, w, h in
    box(c, rect(0, 0, w, h), rgb(0xd8b27a))
    for i in 0..<6 { box(c, rect(CGFloat(i) * w / 6, 0, 2, h), rgb(0x8a5f30)) }
    stroke(c, circle(w / 2, h / 2, w / 2 - 6), rgb(0x9c7a44), 10)
}

// ---------------------------------------------------------------- signs and pictures that shine

func neon(_ c: CGContext, _ p: CGPath, _ color: UInt32, _ width: CGFloat) {
    c.saveGState(); c.setShadow(offset: .zero, blur: width * 5, color: rgb(color)); stroke(c, p, rgb(color), width); stroke(c, p, rgb(color), width); c.restoreGState()
    stroke(c, p, rgb(color), width); stroke(c, p, rgb(0xffffff, 0.85), width * 0.4)
}

picture("sign", 1024, 256) { c, w, h in
    box(c, rect(0, 0, w, h), rgb(0x140c2e))
    for i in 0..<13 { box(c, rect(CGFloat(i) * w / 12 - 1, 0, 2, h), rgb(0x241a4a)) }
    neon(c, rr(rect(16, 16, w - 32, h - 32), 50), 0xff5aa5, 6)
    let name = outline("OurTaiko", latin, 178, w * 0.44, h * 0.5)
    c.saveGState(); c.setShadow(offset: .zero, blur: 34, color: rgb(0xffa13a)); fill(c, name, rgb(0xffb95c)); c.restoreGState()
    stroke(c, name, rgb(0xff7a2a), 12); fill(c, name, rgb(0xfff3cf))
    let small = outline("遊技場", brush, 62, w * 0.875, h * 0.5, vertical: true)
    c.saveGState(); c.setShadow(offset: .zero, blur: 22, color: rgb(0x39d9ff)); stroke(c, small, rgb(0x39d9ff), 5); c.restoreGState(); fill(c, small, rgb(0xe8fcff))
}

// The wall opposite the drinks machines: the sun behind the mountain, the sea, and two drums on the waves.
picture("mural", 1024, 448) { c, w, h in
    gradient(c, CGPath(rect: rect(0, 0, w, h), transform: nil), [rgb(0x1b1147), rgb(0x57206b), rgb(0xc33f5f), rgb(0xff9a4a)], .zero, CGPoint(x: 0, y: h * 0.72))
    for _ in 0..<160 { fill(c, circle(next() * w, next() * h * 0.4, 0.6 + next() * 1.8), rgb(0xffffff, 0.2 + next() * 0.6)) }
    fill(c, circle(w * 0.5, h * 0.42, 150), rgb(0xffd257)); radial(c, w * 0.5, h * 0.42, 330, [rgb(0xffd257, 0.45), rgb(0xffd257, 0)])
    let peak = line([(w * 0.2, h * 0.76), (w * 0.40, h * 0.36), (w * 0.44, h * 0.31), (w * 0.5, h * 0.33), (w * 0.555, h * 0.305), (w * 0.60, h * 0.36), (w * 0.8, h * 0.76)], closed: true)
    gradient(c, peak, [rgb(0x3a2a7a), rgb(0x251a58)], CGPoint(x: 0, y: h * 0.3), CGPoint(x: 0, y: h * 0.76))
    fill(c, line([(w * 0.352, h * 0.455), (w * 0.40, h * 0.36), (w * 0.44, h * 0.31), (w * 0.5, h * 0.33), (w * 0.555, h * 0.305), (w * 0.60, h * 0.36), (w * 0.648, h * 0.455), (w * 0.6, h * 0.43), (w * 0.565, h * 0.5), (w * 0.52, h * 0.43), (w * 0.48, h * 0.51), (w * 0.44, h * 0.43), (w * 0.4, h * 0.48)], closed: true), rgb(0xfff4e4))
    // Clouds in bands (えがすみ).
    let clouds: [(CGFloat, CGFloat, CGFloat, UInt32)] = [(0.02, 0.2, 0.26, 0xffe0c0), (0.1, 0.27, 0.2, 0xffc7a0), (0.74, 0.16, 0.24, 0xffe0c0), (0.68, 0.23, 0.2, 0xffc7a0), (0.0, 0.62, 0.22, 0xffe9d2), (0.79, 0.6, 0.23, 0xffe9d2)]
    for (x, y, l, tone) in clouds { fill(c, rr(rect(x * w, y * h, l * w, 22), 11), rgb(tone, 0.9)) }
    // The sea: 青海波, larger towards the viewer.
    c.saveGState(); c.clip(to: rect(0, h * 0.7, w, h))
    box(c, rect(0, h * 0.7, w, h), rgb(0x123a7a))
    var y = h * 0.74, row = 0
    while y < h + 60 {
        let r: CGFloat = 34 + CGFloat(row) * 3, tones: [UInt32] = [0xeafcff, 0x2a7fc4, 0xeafcff, 0x1b58a0]
        var x: CGFloat = row % 2 == 0 ? 0 : r
        while x < w + r { for (i, part) in [CGFloat(1), 0.88, 0.62, 0.5].enumerated() { fill(c, circle(x, y + r * 0.55, r * part), rgb(tones[i])) }; x += r * 2 }
        y += r * 0.62; row += 1
    }
    c.restoreGState()
    let drums: [(CGFloat, UInt32, CGFloat)] = [(w * 0.115, vermilion, -0.2), (w * 0.885, 0x2ba8c9, 0.2)]
    for (x, tone, turn) in drums {
        c.saveGState(); c.translateBy(x: x, y: h * 0.52); c.rotate(by: turn)
        fill(c, circle(0, 0, 74), rgb(0x120a24)); fill(c, circle(0, 0, 67), rgb(tone))
        for i in 0..<14 { let a = CGFloat(i) * .pi / 7; fill(c, circle(cos(a) * 58, sin(a) * 58, 4), rgb(0xffe9a8)) }
        fill(c, circle(0, 0, 50), rgb(0x120a24)); fill(c, circle(0, 0, 45), rgb(0xfff4dc))
        for s in [CGFloat(-1), 1] { fill(c, circle(s * 17, -4, 6.5), rgb(0x120a24)); fill(c, circle(s * 30, 11, 6), rgb(0xff8f8f, 0.8)) }
        let mouth = CGMutablePath(); mouth.addArc(center: CGPoint(x: 0, y: 4), radius: 13, startAngle: 0.25, endAngle: .pi - 0.25, clockwise: false); stroke(c, mouth, rgb(0x120a24), 5)
        c.restoreGState()
    }
}

// The street behind the door: an alley at night.
picture("street", 640, 448) { c, w, h in
    gradient(c, CGPath(rect: rect(0, 0, w, h), transform: nil), [rgb(0x0b0a24), rgb(0x2a1a50), rgb(0x59305f)], .zero, CGPoint(x: 0, y: h * 0.7))
    radial(c, w / 2, h * 0.6, 200, [rgb(0xffb35c, 0.6), rgb(0xffb35c, 0)])
    for s in [CGFloat(-1), 1] {
        for i in 0..<4 {
            let near = w * (0.62 - 0.13 * CGFloat(i)), far = near - w * 0.12, top = h * (0.02 + 0.12 * CGFloat(i)), low = h * (1.02 - 0.085 * CGFloat(i))
            let X = { (d: CGFloat) in w / 2 + s * d }
            fill(c, line([(X(near), top - 20), (X(far), top + 22), (X(far), low - 34), (X(near), low)], closed: true), rgb([0x1c1540, 0x241a4c, 0x2c2058, 0x352663][i]))
            for k in 0..<3 {
                let y = top + 26 + CGFloat(k) * (low - top) * 0.2, tone: UInt32 = [0xffc56b, 0xff8a5c, 0x7fe0ff, 0xffe2a0][Int(next() * 3.99)]
                fill(c, line([(X(near - 8), y), (X(far + 8), y + 8), (X(far + 8), y + 36 - CGFloat(i) * 4), (X(near - 8), y + 40)], closed: true), rgb(tone, 0.85))
            }
            let x = X(far + 10), y = top + (low - top) * 0.66
            radial(c, x, y, 46, [rgb(0xff5a36, 0.6), rgb(0xff5a36, 0)]); fill(c, CGPath(ellipseIn: rect(x - 11, y - 15, 22, 30), transform: nil), rgb(0xff7a4a)); box(c, rect(x - 7, y - 17, 14, 4), rgb(0x1a0e10)); box(c, rect(x - 7, y + 13, 14, 4), rgb(0x1a0e10))
        }
    }
    fill(c, line([(w * 0.4, h * 0.76), (w * 0.6, h * 0.76), (w * 1.1, h), (-w * 0.1, h)], closed: true), rgb(0x2a2148))
    for i in 0..<9 { let y = h * 0.77 + pow(CGFloat(i) / 9, 1.8) * h * 0.23; box(c, rect(0, y, w, 1.5), rgb(0x0f0a24, 0.7)) }
    radial(c, w / 2, h * 0.9, 190, [rgb(0xffb35c, 0.34), rgb(0xffb35c, 0)])
}

func poster(_ name: String, _ top: UInt32, _ low: UInt32, _ body: @escaping (CGContext, CGFloat, CGFloat) -> Void) {
    picture(name, 208, 296) { c, w, h in
        gradient(c, CGPath(rect: rect(0, 0, w, h), transform: nil), [rgb(top), rgb(low)], .zero, CGPoint(x: 0, y: h))
        body(c, w, h)
        stroke(c, CGPath(rect: rect(4, 4, w - 8, h - 8), transform: nil), rgb(0xfff4dc), 5)
    }
}
func title(_ c: CGContext, _ text: String, _ size: CGFloat, _ x: CGFloat, _ y: CGFloat, _ color: UInt32, _ edge: UInt32) {
    let p = outline(text, brush, size, x, y); stroke(c, p, rgb(edge), size * 0.17); fill(c, p, rgb(color))
}
poster("poster_festival", 0xffc93d, 0xff6a36) { c, w, h in
    for i in 0..<16 { let a = CGFloat(i) * .pi / 8; fill(c, line([(w / 2, h * 0.58), (w / 2 + cos(a) * 400, h * 0.58 + sin(a) * 400), (w / 2 + cos(a + 0.2) * 400, h * 0.58 + sin(a + 0.2) * 400)], closed: true), rgb(0xfff0b0, 0.45)) }
    fill(c, circle(w / 2, h * 0.62, 70), rgb(0x1a0e14)); fill(c, circle(w / 2, h * 0.62, 63), rgb(vermilion)); fill(c, circle(w / 2, h * 0.62, 46), rgb(0xfff4dc))
    for s in [CGFloat(-1), 1] { stroke(c, line([(w / 2 + s * 84, h * 0.36), (w / 2 + s * 18, h * 0.6)]), rgb(0x1a0e14), 17); stroke(c, line([(w / 2 + s * 84, h * 0.36), (w / 2 + s * 18, h * 0.6)]), rgb(0xf3c98a), 9) }
    title(c, "夏祭り", 66, w / 2, h * 0.16, 0xfffaf0, 0xb01f1a); title(c, "たたいて踊ろう", 24, w / 2, h * 0.91, 0xfffaf0, 0x7a1512)
}
poster("poster_duo", 0x123a7a, 0x7a2f8c) { c, w, h in
    for (s, tone) in [(CGFloat(-1), vermilion), (1, 0x2ba8c9)] {
        let x = w / 2 + s * 42, y = h * 0.5 + s * 26
        fill(c, circle(x, y, 57), rgb(0x0f0a24)); fill(c, circle(x, y, 51), rgb(tone)); fill(c, circle(x, y, 36), rgb(0xfff4dc))
        for e in [CGFloat(-1), 1] { fill(c, circle(x + e * 13, y - 3, 5), rgb(0x0f0a24)) }
        let mouth = CGMutablePath(); mouth.addArc(center: CGPoint(x: x, y: y + 3), radius: 10, startAngle: 0.3, endAngle: .pi - 0.3, clockwise: false); stroke(c, mouth, rgb(0x0f0a24), 4)
    }
    title(c, "ふたりで", 44, w / 2, h * 0.13, 0xffe680, 0x1a0e3a); title(c, "ドン！", 60, w / 2, h * 0.86, 0xfffaf0, 0xb01f5a)
}
poster("poster_wave", 0xf5ead2, 0xf5ead2) { c, w, h in
    fill(c, circle(w * 0.64, h * 0.34, 46), rgb(vermilion))
    for i in 0..<7 { let y = h * 0.55 + CGFloat(i) * 22; for k in -1...5 { let x = CGFloat(k) * 52 + (i % 2 == 0 ? 0 : 26)
        for (n, part) in [CGFloat(30), 24, 17, 10].enumerated() { fill(c, circle(x, y + 16, part), rgb(n % 2 == 0 ? 0x24478f : 0xf5ead2)) } } }
    fill(c, outline("響け", brush, 70, w * 0.25, h * 0.27, vertical: true), rgb(0x1a1210))
}
poster("poster_night", 0x1b1147, 0x0e2a55) { c, w, h in
    let bursts: [(CGFloat, CGFloat, CGFloat, UInt32)] = [(0.3, 0.32, 60, 0xff7fb0), (0.7, 0.24, 46, 0xffd257), (0.62, 0.56, 66, 0x6fe3ff)]
    for (x, y, r, tone) in bursts {
        for ring in 1...4 { for i in 0..<(8 * ring) { let a = CGFloat(i) * .pi * 2 / CGFloat(8 * ring), d = r * CGFloat(ring) / 4; fill(c, circle(x * w + cos(a) * d, y * h + sin(a) * d, 2.6), rgb(tone, 1.1 - 0.18 * CGFloat(ring))) } }
    }
    title(c, "花火大会", 46, w / 2, h * 0.88, 0xffe680, 0x3a1040)
}

// The drinks and capsule machines' fronts.
func machine(_ name: String, _ body: UInt32, _ light: UInt32, _ word: String) {
    picture(name, 256, 480) { c, w, h in
        box(c, rect(0, 0, w, h), rgb(body))
        let window = rect(16, 60, w - 32, 236)
        fill(c, rr(window.insetBy(dx: -5, dy: -5), 10), rgb(0x18121e)); gradient(c, rr(window, 7), [rgb(0xfdfdff), rgb(light)], CGPoint(x: 0, y: 60), CGPoint(x: 0, y: 296))
        let cans: [UInt32] = [0xe8482c, 0x2f8fd0, 0xffb51f, 0x35a35a, 0x8a4fd8, 0xf06fa0, 0x3a3a48, 0xf5efe0]
        for row in 0..<3 {
            let y = 74 + CGFloat(row) * 76
            for i in 0..<7 {
                let x = 27 + CGFloat(i) * 29.6, tall: CGFloat = row == 1 ? 50 : 44, tone = cans[(i * 3 + row * 5) % 8]
                fill(c, rr(rect(x, y + 50 - tall, 23, tall), 5), rgb(tone)); box(c, rect(x + 3, y + 50 - tall + 4, 4, tall - 8), rgb(0xffffff, 0.5)); fill(c, circle(x + 12, y + 28, 7), rgb(0xffffff, 0.85))
                fill(c, rr(rect(x + 3, y + 56, 17, 7), 3), rgb((i + row) % 5 == 0 ? 0xff5a36 : 0x47c2ff))
            }
            box(c, rect(18, y + 66, w - 36, 3), rgb(0x9aa0b4))
        }
        fill(c, rr(rect(16, 14, w - 32, 36), 8), rgb(0xfffaf0)); fill(c, outline(word, round, 24, w / 2, 32), rgb(body))
        fill(c, rr(rect(176, 312, 58, 74), 8), rgb(0x20202c)); fill(c, rr(rect(186, 322, 38, 16), 3), rgb(0x46ff9a)); box(c, rect(192, 348, 26, 4), rgb(0x000000)); fill(c, circle(205, 368, 7), rgb(0xc8c8d4))
        fill(c, rr(rect(22, 402, w - 44, 56), 10), rgb(0x14101c)); fill(c, rr(rect(30, 410, w - 60, 26), 6), rgb(0x2c2838))
        for i in 0..<5 { fill(c, circle(40 + CGFloat(i) * 25, 350, 9), rgb(0xffffff, 0.16)) }
        box(c, rect(0, 0, w, 5), rgb(0xffffff, 0.35)); box(c, rect(0, h - 8, w, 8), rgb(0x000000, 0.5))
    }
}
machine("drinks_red", 0xc8281e, 0xe6f2ff, "つめた〜い")
machine("drinks_blue", 0x1f5fae, 0xfff2dc, "あったか〜い")
picture("capsules", 224, 224) { c, w, h in
    box(c, rect(0, 0, w, h), rgb(0xf5efe0))
    let window = rect(14, 12, w - 28, 110)
    fill(c, rr(window.insetBy(dx: -4, dy: -4), 14), rgb(0xb3261c)); fill(c, rr(window, 11), rgb(0x2b2140))
    c.saveGState(); c.addPath(rr(window, 11)); c.clip()
    let tones: [UInt32] = [0xff5a36, 0x45c8e8, 0xffc93d, 0x61d67a, 0xff7fb0, 0xa884f0]
    for row in 0..<4 { for i in 0..<9 {
        let x = 22 + CGFloat(i) * 23 + (row % 2 == 0 ? 0 : 11), y = 112 - CGFloat(row) * 20
        fill(c, circle(x, y, 12.5), rgb(0xf6f6ff)); c.saveGState(); c.clip(to: rect(x - 14, y, 28, 14)); fill(c, circle(x, y, 12.5), rgb(tones[(i * 5 + row * 2) % 6])); c.restoreGState(); fill(c, circle(x - 4, y - 5, 3), rgb(0xffffff))
    } }
    c.restoreGState()
    fill(c, circle(w / 2, 166, 27), rgb(0x9a9aac)); fill(c, circle(w / 2, 166, 22), rgb(0xe4e4f0)); c.saveGState(); c.translateBy(x: w / 2, y: 166); c.rotate(by: 0.5); fill(c, rr(rect(-20, -5, 40, 10), 5), rgb(0x6a6a80)); c.restoreGState()
    fill(c, rr(rect(20, 146, 40, 40), 5), rgb(0xffc93d)); fill(c, outline("百", brush, 30, 40, 166), rgb(0x7a1512))
    fill(c, rr(rect(w - 64, 150, 44, 46), 8), rgb(0x2b2140)); box(c, rect(0, h - 7, w, 7), rgb(0xb3261c))
}

// A lit board by the door: which way to the drums, without a word.
picture("arrow", 192, 96) { c, w, h in
    box(c, rect(0, 0, w, h), rgb(0x140c2e))
    neon(c, rr(rect(9, 9, w - 18, h - 18), 18), 0x39d9ff, 4)
    neon(c, line([(34, 48), (92, 48)]), 0xffb347, 7); neon(c, line([(70, 27), (94, 48), (70, 69)]), 0xffb347, 7)
    neon(c, circle(140, 48, 23), 0xff5a6a, 6); neon(c, circle(140, 48, 9), 0xff5a6a, 5)
}
picture("leaf", 96, 96) { c, w, h in
    gradient(c, CGPath(rect: rect(0, 0, w, h), transform: nil), [rgb(0x2f8a45), rgb(0x5cc05f)], .zero, CGPoint(x: w, y: 0))
    for i in 0..<9 { let y = CGFloat(i) * 12; stroke(c, line([(w / 2, y + 10), (0, y - 8)]), rgb(0x1f5f33, 0.6), 2); stroke(c, line([(w / 2, y + 10), (w, y - 8)]), rgb(0x1f5f33, 0.6), 2) }
    box(c, rect(w / 2 - 2, 0, 4, h), rgb(0xa8e08a))
}
picture("white", 32, 32) { c, w, h in box(c, rect(0, 0, w, h), grey(1)) }
picture("fade", 32, 128) { c, w, h in gradient(c, CGPath(rect: rect(0, 0, w, h), transform: nil), [grey(1), grey(0.25)], .zero, CGPoint(x: 0, y: h)) }

// ---------------------------------------------------------------- laying it out

let atlas = canvas(side, side)
box(atlas, rect(0, 0, CGFloat(side), CGFloat(side)), rgb(0x808080))
var x = 0, y = 0, shelf = 0, lines: [String] = []
for p in pictures.sorted(by: { $0.h != $1.h ? $0.h > $1.h : $0.name < $1.name }) {
    let own = canvas(p.w, p.h)
    own.translateBy(x: 0, y: CGFloat(p.h)); own.scaleBy(x: 1, y: -1); own.setAllowsAntialiasing(true)
    p.body(own, CGFloat(p.w), CGFloat(p.h))
    let image = own.makeImage()!, fullW = p.w + gutter * 2, fullH = p.h + gutter * 2
    if x + fullW > side { x = 0; y += shelf; shelf = 0 }
    shelf = max(shelf, fullH)
    guard y + fullH <= side else { fatalError("\(p.name) does not fit") }
    // Round each picture is more of it, so that smaller copies do not mix neighbours in.
    atlas.saveGState()
    atlas.clip(to: rect(CGFloat(x), CGFloat(side - y - fullH), CGFloat(fullW), CGFloat(fullH)))
    let left = CGFloat(x + gutter), low = CGFloat(side - y - gutter - p.h), W = CGFloat(p.w), H = CGFloat(p.h)
    atlas.interpolationQuality = .none
    for dx in [CGFloat(-1), 1, 0] { for dy in [CGFloat(-1), 1, 0] {
        if p.wraps { atlas.draw(image, in: rect(left + dx * W, low + dy * H, W, H)); continue }
        // Mirrored over the edge.
        atlas.saveGState(); atlas.translateBy(x: left + (dx > 0 ? 2 * W : 0), y: low + (dy > 0 ? 2 * H : 0))
        atlas.scaleBy(x: dx == 0 ? 1 : -1, y: dy == 0 ? 1 : -1); atlas.draw(image, in: rect(0, 0, W, H)); atlas.restoreGState()
    } }
    atlas.restoreGState()
    lines.append("\(p.name) \(x + gutter) \(y + gutter) \(p.w) \(p.h)")
    x += fullW
}
try! NSBitmapImageRep(cgImage: atlas.makeImage()!).representation(using: .png, properties: [:])!.write(to: out.appendingPathComponent("hall_atlas.png"))
try! (lines.joined(separator: "\n") + "\n").write(to: out.appendingPathComponent("hall_atlas.txt"), atomically: true, encoding: .utf8)
print("used to y \(y + shelf) of \(side)")
