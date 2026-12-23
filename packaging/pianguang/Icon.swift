import AppKit

let size: CGFloat = 1024
let image = NSImage(size: NSSize(width: size, height: size), flipped: false) { _ in
    let tile = NSBezierPath(roundedRect: CGRect(x: 62, y: 62, width: 900, height: 900), xRadius: 214, yRadius: 214)
    NSGradient(starting: NSColor(srgbRed: 0.19, green: 0.23, blue: 0.22, alpha: 1),
               ending: NSColor(srgbRed: 0.06, green: 0.08, blue: 0.08, alpha: 1))?.draw(in: tile, angle: -90)
    NSColor(srgbRed: 0.90, green: 0.63, blue: 0.35, alpha: 1).setStroke()
    let strip = NSBezierPath(roundedRect: CGRect(x: 207, y: 282, width: 610, height: 460), xRadius: 46, yRadius: 46)
    strip.lineWidth = 20
    strip.stroke()
    NSColor(srgbRed: 0.94, green: 0.80, blue: 0.55, alpha: 1).setFill()
    for y in [CGFloat(319), 666] {
        for i in 0..<6 {
            NSBezierPath(roundedRect: CGRect(x: 254 + 88 * CGFloat(i), y: y, width: 70, height: 37),
                         xRadius: 9, yRadius: 9).fill()
        }
    }
    let cell = NSBezierPath(roundedRect: CGRect(x: 253, y: 387, width: 518, height: 250), xRadius: 26, yRadius: 26)
    NSGradient(starting: NSColor(srgbRed: 0.98, green: 0.78, blue: 0.45, alpha: 1),
               ending: NSColor(srgbRed: 0.67, green: 0.29, blue: 0.18, alpha: 1))?.draw(in: cell, angle: 20)
    NSColor(srgbRed: 0.18, green: 0.22, blue: 0.20, alpha: 0.86).setStroke()
    let focus = NSBezierPath()
    focus.lineWidth = 12
    focus.lineCapStyle = .round
    for dx: CGFloat in [-1, 1] {
        for dy: CGFloat in [-1, 1] {
            focus.move(to: CGPoint(x: 512 + 54 * dx, y: 512 + 91 * dy))
            focus.line(to: CGPoint(x: 512 + 91 * dx, y: 512 + 91 * dy))
            focus.line(to: CGPoint(x: 512 + 91 * dx, y: 512 + 54 * dy))
        }
    }
    focus.stroke()
    return true
}
guard let tiff = image.tiffRepresentation, let bitmap = NSBitmapImageRep(data: tiff),
      let png = bitmap.representation(using: .png, properties: [:]) else { exit(1) }
try png.write(to: URL(fileURLWithPath: CommandLine.arguments[1]))
