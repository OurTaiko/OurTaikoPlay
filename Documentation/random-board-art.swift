// Draws song select's ランダム board (Assets/OurTaiko/DefaultSkin/Graphics/song_select/box/bar_random.png) from two
// pictures: the shape, outline and shading of the もどる board (bar_genre_back.png) and the
// rainbow of the closed board the owner supplied (ArtSource/random_bar_closed.png in OurTaikoLogs). The result has the boards' size and borders, so it opens as they do.
//
//   swift Documentation/random-board-art.swift <back board> <rainbow bar> <output>
import AppKit

func pixels(_ path: String) -> (data: [UInt8], width: Int, height: Int) {
    guard let image = NSImage(contentsOfFile: path)?.cgImage(forProposedRect: nil, context: nil, hints: nil) else { fatalError("Cannot read " + path) }
    let width = image.width, height = image.height
    var data = [UInt8](repeating: 0, count: width * height * 4)
    let context = CGContext(data: &data, width: width, height: height, bitsPerComponent: 8, bytesPerRow: width * 4,
                            space: CGColorSpace(name: CGColorSpace.sRGB)!, bitmapInfo: CGImageAlphaInfo.premultipliedLast.rawValue)!
    context.draw(image, in: CGRect(x: 0, y: 0, width: width, height: height))
    return (data, width, height)
}

let arguments = CommandLine.arguments
guard arguments.count == 4 else { fatalError("usage: random-board-art.swift <back board> <rainbow bar> <output>") }
let board = pixels(arguments[1]), bar = pixels(arguments[2])

// The rainbow across the bar's middle row, inside its outline.
let inset = 24, row = bar.height / 2
func rainbow(_ share: Double) -> (Double, Double, Double) {
    let x = Double(inset) + share * Double(bar.width - 1 - 2 * inset)
    let left = Int(x), right = min(bar.width - 1, left + 1)
    let t = x - Double(left)
    func channel(_ c: Int) -> Double {
        Double(bar.data[(row * bar.width + left) * 4 + c]) * (1 - t) + Double(bar.data[(row * bar.width + right) * 4 + c]) * t
    }
    return (channel(0), channel(1), channel(2))
}

// The back board is one flat colour, lightened at its highlight and darkened at its shade and
// outline. Each pixel's lightness against that colour (taken at the board's middle) is given to
// the rainbow's colour at that column: darker scales it down, lighter mixes it towards white.
func lightness(_ r: Double, _ g: Double, _ b: Double) -> Double { 0.2126 * r + 0.7152 * g + 0.0722 * b }
let middle = ((board.height / 2) * board.width + board.width / 2) * 4
let base = lightness(Double(board.data[middle]), Double(board.data[middle + 1]), Double(board.data[middle + 2]))
var out = board.data
for y in 0..<board.height {
    for x in 0..<board.width {
        let i = (y * board.width + x) * 4
        let alpha = Double(board.data[i + 3])
        if alpha == 0 { continue }
        let light = lightness(Double(board.data[i]), Double(board.data[i + 1]), Double(board.data[i + 2])) * 255 / alpha
        let dark = min(1, light / base), white = max(0, (light - base) / (255 - base))
        let (cr, cg, cb) = rainbow(Double(x) / Double(board.width - 1))
        func mix(_ c: Double) -> UInt8 { UInt8(max(0, min(255, ((c * dark + (255 - c) * white) * alpha / 255).rounded()))) }
        out[i] = mix(cr); out[i + 1] = mix(cg); out[i + 2] = mix(cb)
    }
}

let context = CGContext(data: &out, width: board.width, height: board.height, bitsPerComponent: 8, bytesPerRow: board.width * 4,
                        space: CGColorSpace(name: CGColorSpace.sRGB)!, bitmapInfo: CGImageAlphaInfo.premultipliedLast.rawValue)!
let rep = NSBitmapImageRep(cgImage: context.makeImage()!)
try! rep.representation(using: .png, properties: [:])!.write(to: URL(fileURLWithPath: arguments[3]))
