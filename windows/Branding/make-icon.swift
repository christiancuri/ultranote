// Draws windows/Branding/UltraNote.ico from Branding/mark.svg: the flat icon of Branding/make-icons.sh (same gradient,
// same layer opacities), but filling the canvas the way Windows icons do instead of sitting on the macOS grid.
// At 32 px and below the checkbox and the thin lines turn to mush, so those sizes get a larger page with three bold lines.
//
// usage: swift windows/Branding/make-icon.swift [<folder for one PNG per size, to look at>]
import AppKit

let sizes = [16, 20, 24, 32, 40, 48, 64, 128, 256]
let here = URL(fileURLWithPath: #filePath).deletingLastPathComponent()
let mark = try! String(contentsOf: here.appendingPathComponent("../../Branding/mark.svg"), encoding: .utf8)
let output = here.appendingPathComponent("UltraNote.ico")
let previews = CommandLine.arguments.dropFirst().first.map { URL(fileURLWithPath: $0) }

/// The path data of one layer in mark.svg.
func layer(_ id: String) -> String {
    let tag = mark.components(separatedBy: "id=\"\(id)\"")
    precondition(tag.count == 2, "no path with id=\"\(id)\" in mark.svg")
    return tag[1].components(separatedBy: " d=\"")[1].components(separatedBy: "\"")[0]
}

func white(_ path: String, opacity: Double) -> String {
    "<path fill=\"#fff\" fill-rule=\"evenodd\" fill-opacity=\"\(opacity)\" d=\"\(path)\"/>"
}

let fold = "M652 180V268A32 32 0 0 0 684 300H772Z"

/// The text lines of the small sizes, in whole pixels so they stay sharp: thickness, top of each line, left, right, right of the last.
let pixelLines: [Int: (thickness: Int, tops: [Int], left: Int, right: Int, lastRight: Int)] = [
    16: (1, [7, 9, 11], 5, 11, 9),
    20: (2, [7, 10, 13], 6, 14, 11),
    24: (2, [8, 12, 16], 7, 17, 13),
    32: (3, [11, 16, 21], 10, 22, 17),
]

func pixelInk(_ size: Int) -> String {
    guard let lines = pixelLines[size] else { return "" }
    let unit = 1024.0 / Double(size)
    return lines.tops.map { top in
        let right = top == lines.tops.last ? lines.lastRight : lines.right
        let (x, y) = (Double(lines.left) * unit, Double(top) * unit)
        return "<rect x=\"\(x)\" y=\"\(y)\" width=\"\(Double(right - lines.left) * unit)\" height=\"\(Double(lines.thickness) * unit)\" fill=\"#fff\"/>"
    }.joined()
}

func svg(size: Int) -> Data {
    let small = pixelLines[size] != nil
    // The page's center (512, 512) stays in the center; only the scale changes.
    let scale = small ? 1.16 : 0.98
    let offset = 512 * (1 - scale)
    let inset = small ? 0.0 : 24.0
    let side = 1024 - 2 * inset
    let text = """
    <svg xmlns="http://www.w3.org/2000/svg" width="1024" height="1024" viewBox="0 0 1024 1024">
      <defs><linearGradient id="bg" x1="0" y1="0" x2="0" y2="1">
        <stop offset="0" stop-color="#7B61FF"/><stop offset="1" stop-color="#2A1B78"/>
      </linearGradient></defs>
      <rect x="\(inset)" y="\(inset)" width="\(side)" height="\(side)" rx="\(side * 0.2)" fill="url(#bg)"/>
      <g transform="translate(\(offset) \(offset)) scale(\(scale))">
        \(white(layer("page"), opacity: small ? 0.42 : 0.35))\(white(small ? fold : layer("ink"), opacity: 1))
      </g>
      \(pixelInk(size))
    </svg>
    """
    return Data(text.utf8)
}

func render(_ size: Int) -> NSBitmapImageRep {
    let bitmap = NSBitmapImageRep(
        bitmapDataPlanes: nil, pixelsWide: size, pixelsHigh: size, bitsPerSample: 8, samplesPerPixel: 4,
        hasAlpha: true, isPlanar: false, colorSpaceName: .deviceRGB, bytesPerRow: size * 4, bitsPerPixel: 32)!
    NSGraphicsContext.saveGraphicsState()
    NSGraphicsContext.current = NSGraphicsContext(bitmapImageRep: bitmap)
    NSGraphicsContext.current!.imageInterpolation = .high
    let image = NSImage(data: svg(size: size))!
    image.draw(in: NSRect(x: 0, y: 0, width: size, height: size))
    NSGraphicsContext.restoreGraphicsState()
    return bitmap
}

extension Data {
    mutating func append16(_ value: Int) { Swift.withUnsafeBytes(of: UInt16(value).littleEndian) { append(contentsOf: $0) } }
    mutating func append32(_ value: Int) { Swift.withUnsafeBytes(of: UInt32(value).littleEndian) { append(contentsOf: $0) } }
}

/// The classic 32-bit entry (some Windows shell code reads PNG entries only at 256 px): BGRA rows, bottom up, then an empty mask.
func classicEntry(_ bitmap: NSBitmapImageRep) -> Data {
    let size = bitmap.pixelsWide
    var data = Data()
    data.append32(40)
    data.append32(size)
    data.append32(size * 2)
    data.append16(1)
    data.append16(32)
    for _ in 0 ..< 6 { data.append32(0) }
    let pixels = bitmap.bitmapData!
    for y in stride(from: size - 1, through: 0, by: -1) {
        for x in 0 ..< size {
            let p = pixels + y * bitmap.bytesPerRow + x * 4
            let alpha = Int(p[3])
            // The bitmap is premultiplied and icons are not.
            let straight = { (value: UInt8) in alpha == 0 ? UInt8(0) : UInt8(min(255, (Int(value) * 255 + alpha / 2) / alpha)) }
            data.append(contentsOf: [straight(p[2]), straight(p[1]), straight(p[0]), p[3]])
        }
    }
    data.append(Data(count: (size + 31) / 32 * 4 * size))
    return data
}

var images: [Data] = []
for size in sizes {
    let bitmap = render(size)
    let png = bitmap.representation(using: .png, properties: [:])!
    images.append(size == 256 ? png : classicEntry(bitmap))
    if let previews {
        try! FileManager.default.createDirectory(at: previews, withIntermediateDirectories: true)
        try! png.write(to: previews.appendingPathComponent("\(size).png"))
    }
}

var ico = Data()
ico.append16(0)
ico.append16(1)
ico.append16(sizes.count)
var position = 6 + 16 * sizes.count
for (size, image) in zip(sizes, images) {
    ico.append(contentsOf: [UInt8(size % 256), UInt8(size % 256), 0, 0])
    ico.append16(1)
    ico.append16(32)
    ico.append32(image.count)
    ico.append32(position)
    position += image.count
}
images.forEach { ico.append($0) }
try! ico.write(to: output)
print("\(output.standardizedFileURL.path): \(sizes.count) sizes, \(ico.count) bytes")
