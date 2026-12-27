// Makes the app icon for both systems from design/icon.png. Usage (on macOS): swift tools/make-icon.swift
import AppKit
let root = URL(fileURLWithPath: #filePath).deletingLastPathComponent().deletingLastPathComponent()
let art = NSImage(contentsOf: root.appendingPathComponent("design/icon.png"))!.cgImage(forProposedRect: nil, context: nil, hints: nil)!

/// The picture with round corners; margin is the empty edge that Mac icons have.
func png(_ n: Int, margin: Double) -> Data {
    let c = CGContext(data: nil, width: n, height: n, bitsPerComponent: 8, bytesPerRow: 0, space: CGColorSpace(name: CGColorSpace.sRGB)!, bitmapInfo: CGImageAlphaInfo.premultipliedLast.rawValue)!
    let box = CGRect(x: 0, y: 0, width: n, height: n).insetBy(dx: Double(n) * margin, dy: Double(n) * margin)
    c.interpolationQuality = .high
    c.addPath(CGPath(roundedRect: box, cornerWidth: box.width * 0.225, cornerHeight: box.width * 0.225, transform: nil))
    c.clip()
    c.draw(art, in: box)
    // The letter again as a shape, so that it stays sharp in every size (points of the 500 x 500 picture).
    let v = [(86, 100), (182, 100), (251, 311), (322, 100), (414, 100), (303, 400), (196, 400)].map { CGPoint(x: box.minX + $0.0 / 500 * box.width, y: box.maxY - $0.1 / 500 * box.height) }
    c.setFillColor(CGColor(srgbRed: 1, green: 1, blue: 1, alpha: 1))
    c.addLines(between: v)
    c.fillPath()
    return NSBitmapImageRep(cgImage: c.makeImage()!).representation(using: .png, properties: [:])!
}
func bytes<T: FixedWidthInteger>(_ v: T) -> Data { withUnsafeBytes(of: v) { Data($0) } }

var icns = Data()
for (kind, n) in [("ic11", 32), ("ic12", 64), ("ic07", 128), ("ic08", 256), ("ic13", 256), ("ic09", 512), ("ic14", 512), ("ic10", 1024)] {
    let d = png(n, margin: 0.098)
    icns += kind.data(using: .ascii)! + bytes(UInt32(d.count + 8).bigEndian) + d
}
try ("icns".data(using: .ascii)! + bytes(UInt32(icns.count + 8).bigEndian) + icns).write(to: root.appendingPathComponent("src/V2Go.App/Platform/Mac/app.icns"))

let sizes = [16, 20, 24, 32, 48, 64, 256], images = sizes.map { png($0, margin: 0.02) }
var head = bytes(UInt16(0)) + bytes(UInt16(1)) + bytes(UInt16(sizes.count)), body = Data()
for (n, d) in zip(sizes, images) {
    head += Data([UInt8(n % 256), UInt8(n % 256), 0, 0]) + bytes(UInt16(1)) + bytes(UInt16(32)) + bytes(UInt32(d.count)) + bytes(UInt32(6 + 16 * sizes.count + body.count))
    body += d
}
try (head + body).write(to: root.appendingPathComponent("src/V2Go.App/Assets/app.ico"))
