// Pictures that stand in for a camera: a made-up room, and codes held into it. swift codes.swift <folder>
import AppKit
import CoreImage.CIFilterBuiltins
let to = CommandLine.arguments[1]
func picture(_ name: String, _ code: ((CGContext) -> Void)?) {
    let g = CGContext(data: nil, width: 1280, height: 720, bitsPerComponent: 8, bytesPerRow: 0, space: CGColorSpace(name: CGColorSpace.sRGB)!, bitmapInfo: CGImageAlphaInfo.noneSkipLast.rawValue)!
    let sky = CGGradient(colorsSpace: nil, colors: [CGColor(red: 0.18, green: 0.24, blue: 0.36, alpha: 1), CGColor(red: 0.95, green: 0.62, blue: 0.42, alpha: 1)] as CFArray, locations: nil)!
    g.drawLinearGradient(sky, start: CGPoint(x: 0, y: 720), end: .zero, options: [])
    g.setFillColor(CGColor(red: 1, green: 0.87, blue: 0.55, alpha: 1)); g.fillEllipse(in: CGRect(x: 180, y: 330, width: 150, height: 150))
    for (i, h) in [150, 230, 120, 270, 180, 90, 210].enumerated() { g.setFillColor(CGColor(red: 0.1 + 0.02 * Double(i), green: 0.13, blue: 0.22, alpha: 1)); g.fill(CGRect(x: i * 190, y: 0, width: 176, height: h)) }
    if let code { g.setFillColor(.white); g.fill(CGRect(x: 640, y: 200, width: 440, height: 360)); code(g) }
    let d = CGImageDestinationCreateWithURL(URL(fileURLWithPath: to + "/" + name + ".png") as CFURL, "public.png" as CFString, 1, nil)!; CGImageDestinationAddImage(d, g.makeImage()!, nil); CGImageDestinationFinalize(d)
}
func put(_ i: CIImage, _ g: CGContext, _ r: CGRect) { g.interpolationQuality = .none; g.draw(CIContext().createCGImage(i, from: i.extent)!, in: r) }
func qr(_ s: String) -> (CGContext) -> Void { let f = CIFilter.qrCodeGenerator(); f.message = Data(s.utf8); return { put(f.outputImage!, $0, CGRect(x: 720, y: 240, width: 280, height: 280)) } }
picture("room", nil)
picture("web", qr("https://example.com/menu?table=7"))
picture("wifi", qr("WIFI:S:Harbour Guests;T:WPA;P:blue\\;boat7;;"))
picture("phone", qr("tel:+1-555-0100"))
let c = CIFilter.code128BarcodeGenerator(); c.message = Data("ARC-128".utf8); picture("code128", { put(c.outputImage!, $0, CGRect(x: 690, y: 300, width: 340, height: 150)) })
let z = CIFilter.aztecCodeGenerator(); z.message = Data("just some words".utf8); picture("aztec", { put(z.outputImage!, $0, CGRect(x: 740, y: 260, width: 240, height: 240)) })
// EAN-13, drawn bar by bar
let digits = "4006381333931".map { Int(String($0))! }, L = ["0001101", "0011001", "0010011", "0111101", "0100011", "0110001", "0101111", "0111011", "0110111", "0001011"], parity = ["LLLLLL", "LLGLGG", "LLGGLG", "LLGGGL", "LGLLGG", "LGGLLG", "LGGGLL", "LGLGLG", "LGLGGL", "LGGLGL"]
var bars = "101"; let R = L.map { String($0.map { $0 == "0" ? "1" : "0" }) }
for (i, p) in parity[digits[0]].enumerated() { let d = digits[i + 1]; bars += p == "L" ? L[d] : String(R[d].reversed()) }
bars += "01010"; for d in digits[7...] { bars += R[d] }; bars += "101"
picture("ean13", { g in g.setFillColor(.black); for (i, b) in bars.enumerated() where b == "1" { g.fill(CGRect(x: 717 + i * 3, y: 300, width: 3, height: 160)) } })
