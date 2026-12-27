// Draws the picture of the app on the home screen of a television: swift tools/make-banner.swift
import AppKit
let size = NSSize(width: 320, height: 180)
let rep = NSBitmapImageRep(bitmapDataPlanes: nil, pixelsWide: 320, pixelsHigh: 180, bitsPerSample: 8, samplesPerPixel: 4, hasAlpha: true, isPlanar: false, colorSpaceName: .deviceRGB, bytesPerRow: 0, bitsPerPixel: 0)!
NSGraphicsContext.saveGraphicsState()
NSGraphicsContext.current = NSGraphicsContext(bitmapImageRep: rep)
NSGradient(starting: NSColor(red: 0.07, green: 0.28, blue: 0.15, alpha: 1), ending: NSColor(red: 0.02, green: 0.03, blue: 0.027, alpha: 1))!.draw(in: NSRect(origin: .zero, size: size), angle: -60)
let icon = NSRect(x: 34, y: 50, width: 80, height: 80)
NSGraphicsContext.saveGraphicsState()
NSBezierPath(roundedRect: icon, xRadius: 20, yRadius: 20).addClip()
NSImage(contentsOfFile: "website/icon.png")!.draw(in: icon)
NSGraphicsContext.restoreGraphicsState()
let text = NSAttributedString(string: "V2Go", attributes: [.font: NSFont.systemFont(ofSize: 50, weight: .bold), .foregroundColor: NSColor.white, .kern: -1])
text.draw(at: NSPoint(x: 130, y: 90 - text.size().height / 2))
NSGraphicsContext.restoreGraphicsState()
try! FileManager.default.createDirectory(atPath: "src/V2Go.App/Platform/Android/res/drawable-xhdpi", withIntermediateDirectories: true)
try! rep.representation(using: .png, properties: [:])!.write(to: URL(fileURLWithPath: "src/V2Go.App/Platform/Android/res/drawable-xhdpi/banner.png"))
