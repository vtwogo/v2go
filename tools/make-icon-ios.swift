// Makes the iPhone icon from design/icon.png: square and without transparency, iOS rounds it. Usage: swift tools/make-icon-ios.swift
import AppKit
let art = NSImage(contentsOfFile: "design/icon.png")!.cgImage(forProposedRect: nil, context: nil, hints: nil)!
let n = 1024
let c = CGContext(data: nil, width: n, height: n, bitsPerComponent: 8, bytesPerRow: 0, space: CGColorSpace(name: CGColorSpace.sRGB)!, bitmapInfo: CGImageAlphaInfo.noneSkipLast.rawValue)!
c.interpolationQuality = .high
c.draw(art, in: CGRect(x: 0, y: 0, width: n, height: n))
c.setFillColor(CGColor(srgbRed: 1, green: 1, blue: 1, alpha: 1))
c.addLines(between: [(86, 100), (182, 100), (251, 311), (322, 100), (414, 100), (303, 400), (196, 400)].map { CGPoint(x: $0.0 / 500.0 * 1024, y: 1024 - $0.1 / 500.0 * 1024) })
c.fillPath()
try NSBitmapImageRep(cgImage: c.makeImage()!).representation(using: .png, properties: [:])!.write(to: URL(fileURLWithPath: "src/V2Go.App/Platform/iOS/Assets.xcassets/AppIcon.appiconset/icon.png"))
