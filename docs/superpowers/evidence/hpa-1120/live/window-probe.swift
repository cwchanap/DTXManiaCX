// HPA-1120 acceptance window probe. Usage: window-probe <pid>
// Prints kCGWindowBounds of every on-screen window owned by <pid>
// (no kCGWindowName: it needs Screen Recording permission), then each
// NSScreen frame and backingScaleFactor. Bounds/frames are points.
import AppKit
import CoreGraphics

let args = CommandLine.arguments
guard args.count >= 2, let pid = Int32(args[1]) else {
    print("usage: window-probe <pid> [all]")
    exit(2)
}
// Debug mode: args[2] == "all" prints every on-screen window with its owner PID.
let debugAll = args.count >= 3 && args[2] == "all"

let windowList = CGWindowListCopyWindowInfo([.optionAll], kCGNullWindowID) as? [[String: Any]] ?? []
var windows = 0
for window in windowList {
    guard let owner = window[kCGWindowOwnerPID as String] as? NSNumber else { continue }
    if debugAll {
        if let bounds = window[kCGWindowBounds as String] as? [String: NSNumber] {
            let x = bounds["X"]?.doubleValue ?? 0
            let y = bounds["Y"]?.doubleValue ?? 0
            let w = bounds["Width"]?.doubleValue ?? 0
            let h = bounds["Height"]?.doubleValue ?? 0
            let onscreen = (window[kCGWindowIsOnscreen as String] as? NSNumber)?.boolValue ?? false
            let alpha = (window[kCGWindowAlpha as String] as? NSNumber)?.doubleValue ?? -1
            let layer = (window[kCGWindowLayer as String] as? NSNumber)?.int32Value ?? -1
            print(String(format: "WINDOW pid=%d onscreen=%d alpha=%.2f layer=%d x=%.1f y=%.1f w=%.1f h=%.1f",
                         owner.int32Value, onscreen ? 1 : 0, alpha, layer, x, y, w, h))
        }
        continue
    }
    guard owner.int32Value == pid else { continue }
    if let bounds = window[kCGWindowBounds as String] as? [String: NSNumber] {
        let x = bounds["X"]?.doubleValue ?? 0
        let y = bounds["Y"]?.doubleValue ?? 0
        let w = bounds["Width"]?.doubleValue ?? 0
        let h = bounds["Height"]?.doubleValue ?? 0
        print(String(format: "WINDOW x=%.1f y=%.1f w=%.1f h=%.1f", x, y, w, h))
        windows += 1
    }
}
if windows == 0 && !debugAll {
    print("WINDOW none")
}

MainActor.assumeIsolated {
    for screen in NSScreen.screens {
        let f = screen.frame
        print(String(
            format: "SCREEN frame=%.1f,%.1f,%.1f,%.1f scale=%.2f",
            f.origin.x, f.origin.y, f.size.width, f.size.height,
            screen.backingScaleFactor))
    }
}
