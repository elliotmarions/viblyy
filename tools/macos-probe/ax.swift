/**
 * Viblyy — the Accessibility probe for macOS
 *
 * D5 for the Mac. On Windows, Claude Desktop's chat is read through UI Automation: its
 * "Stop response" button starts and ends a turn while the window is shown, and the chat's
 * cache on disk ends a minimised one (docs/desktop.md, D6a and D6b). The Mac equivalent of
 * UIA is the Accessibility API, and nothing is built against it before it is measured. This
 * probe is the measurement, so that the session with a Mac is spent reading its log rather
 * than writing code.
 *
 * What it answers, for Claude Desktop (com.anthropic.claudefordesktop) or any app given:
 *   1. Does the tree have the stop and send buttons, under which role and which attribute
 *      (AXDescription, AXTitle, AXHelp)? Electron builds the tree only for a client that
 *      asks, so the probe sets AXManualAccessibility first, as VoiceOver's peers do.
 *   2. When do they appear and go, relative to the answer, while the window is focused,
 *      covered by another window, on another Space, and minimised? (On Windows the tree
 *      stood still while minimised.)
 *   3. How long does a walk of the tree take — can it be polled every half second?
 *   4. Does the chat's cache (IndexedDB blobs) get a new file when a minimised answer ends,
 *      as on Windows? Only names, sizes and times are read, never a file.
 *   5. The app's CPU per second, the D6b safety net.
 *
 * Privacy: labels are printed only for controls (buttons and the like) and, in `watch`,
 * only when they look like stop, send or cancel. Text in the chat is never read: no
 * AXValue, and no labels of static text, which is where the conversation is.
 *
 * Build: swiftc -O tools/macos-probe/ax.swift -o viblyy-ax-probe
 * Run:   ./viblyy-ax-probe list
 *        ./viblyy-ax-probe dump  [bundle id]     the tree's shape, once
 *        ./viblyy-ax-probe watch [bundle id]     events with times, until Ctrl-C
 * The first run asks for Accessibility in System Settings → Privacy & Security; allow the
 * terminal it runs in, then run it again.
 */

import AppKit
import ApplicationServices
import Foundation

let claudeDesktop = "com.anthropic.claudefordesktop"
let started = Date()

func stamp() -> String {
    let f = DateFormatter()
    f.dateFormat = "HH:mm:ss.SSS"
    return f.string(from: Date()) + String(format: " +%7.2fs", Date().timeIntervalSince(started))
}

func say(_ line: String) {
    print("\(stamp())  \(line)")
    fflush(stdout)
}

// ------------------------------------------------------------ the tree

func attribute(_ element: AXUIElement, _ name: String) -> CFTypeRef? {
    var value: CFTypeRef?
    let error = AXUIElementCopyAttributeValue(element, name as CFString, &value)
    return error == .success ? value : nil
}

func string(_ element: AXUIElement, _ name: String) -> String? {
    guard let s = attribute(element, name) as? String, !s.isEmpty else { return nil }
    return s
}

func children(_ element: AXUIElement) -> [AXUIElement] {
    (attribute(element, kAXChildrenAttribute) as? [AXUIElement]) ?? []
}

/// Roles whose labels name a control, not a piece of the conversation.
let controlRoles: Set<String> = [
    "AXButton", "AXMenuButton", "AXPopUpButton", "AXCheckBox", "AXRadioButton",
    "AXTextArea", "AXTextField", "AXToolbar", "AXWindow",
]

struct Label {
    let role: String
    let attribute: String
    let text: String
    let enabled: Bool?
}

func label(of element: AXUIElement, role: String) -> Label? {
    guard controlRoles.contains(role) else { return nil }
    let enabled = attribute(element, kAXEnabledAttribute) as? Bool
    for name in [kAXDescriptionAttribute, kAXTitleAttribute, kAXHelpAttribute] {
        // A text area's title and help can be the prompt's placeholder, which is fine; its
        // value is what someone typed, which is never asked for.
        if let text = string(element, name) {
            return Label(role: role, attribute: name, text: text, enabled: enabled)
        }
    }
    return nil
}

struct Walk {
    var nodes = 0
    var labels: [Label] = []
    var depth = 0
}

func walk(_ element: AXUIElement, depth: Int, into result: inout Walk, limit: Int = 30000,
          visit: ((AXUIElement, String, Int) -> Void)? = nil) {
    if result.nodes >= limit || depth > 80 { return }
    result.nodes += 1
    result.depth = max(result.depth, depth)
    let role = string(element, kAXRoleAttribute) ?? "?"
    visit?(element, role, depth)
    if let l = label(of: element, role: role) { result.labels.append(l) }
    for child in children(element) {
        walk(child, depth: depth + 1, into: &result, limit: limit, visit: visit)
    }
}

// ------------------------------------------------------------ the app

func running(_ bundle: String) -> NSRunningApplication? {
    NSRunningApplication.runningApplications(withBundleIdentifier: bundle).first
}

func trusted() -> Bool {
    let prompt = kAXTrustedCheckOptionPrompt.takeUnretainedValue() as String
    return AXIsProcessTrustedWithOptions([prompt: true] as CFDictionary)
}

/// Chromium, and so Electron, builds its accessibility tree only once an assistive client
/// is seen. Setting this is how a client other than VoiceOver says it is one; without it the
/// window may hold a single empty group.
func wake(_ app: AXUIElement) {
    let error = AXUIElementSetAttributeValue(app, "AXManualAccessibility" as CFString, kCFBooleanTrue)
    say("AXManualAccessibility = true: \(error == .success ? "accepted" : "error \(error.rawValue)")")
}

struct WindowState: Equatable {
    var count = 0
    var minimised = 0
    var titles: [String] = []   // window titles: the app's own, like "Claude"
}

func windows(of app: AXUIElement) -> (WindowState, [AXUIElement]) {
    let list = (attribute(app, kAXWindowsAttribute) as? [AXUIElement]) ?? []
    var state = WindowState()
    state.count = list.count
    for w in list {
        if (attribute(w, kAXMinimizedAttribute) as? Bool) == true { state.minimised += 1 }
        state.titles.append(string(w, kAXTitleAttribute) ?? "")
    }
    return (state, list)
}

// ------------------------------------------------------------ CPU and the cache

/// The app's CPU, all its processes together (Electron runs a renderer and a GPU helper
/// beside the main one), as `ps` reports it: percent of one core.
func cpu(of app: NSRunningApplication) -> Double {
    guard let bundlePath = app.bundleURL?.path else { return -1 }
    let ps = Process()
    ps.executableURL = URL(fileURLWithPath: "/bin/ps")
    ps.arguments = ["-A", "-o", "%cpu=,comm="]
    let pipe = Pipe()
    ps.standardOutput = pipe
    do { try ps.run() } catch { return -1 }
    let data = pipe.fileHandleForReading.readDataToEndOfFile()
    ps.waitUntilExit()
    var total = 0.0
    for line in String(decoding: data, as: UTF8.self).split(separator: "\n") {
        let parts = line.trimmingCharacters(in: .whitespaces).split(separator: " ", maxSplits: 1)
        guard parts.count == 2, parts[1].hasPrefix(bundlePath), let v = Double(parts[0]) else { continue }
        total += v
    }
    return total
}

/// Where the Mac app keeps claude.ai's IndexedDB blobs, the same layout as
/// %APPDATA%/Claude/IndexedDB on Windows (ChatCache.cs).
let cacheFolder = FileManager.default.homeDirectoryForCurrentUser
    .appendingPathComponent("Library/Application Support/Claude/IndexedDB/https_claude.ai_0.indexeddb.blob")

func cacheFiles() -> [String: (Int, Date)] {
    var files: [String: (Int, Date)] = [:]
    guard let e = FileManager.default.enumerator(at: cacheFolder,
        includingPropertiesForKeys: [.fileSizeKey, .contentModificationDateKey, .isRegularFileKey]) else { return files }
    for case let url as URL in e {
        guard let v = try? url.resourceValues(forKeys: [.fileSizeKey, .contentModificationDateKey, .isRegularFileKey]),
              v.isRegularFile == true else { continue }
        files[url.path.replacingOccurrences(of: cacheFolder.path + "/", with: "")] =
            (v.fileSize ?? 0, v.contentModificationDate ?? .distantPast)
    }
    return files
}

// ------------------------------------------------------------ commands

let args = CommandLine.arguments
let command = args.count > 1 ? args[1] : "watch"
let bundle = args.count > 2 ? args[2] : claudeDesktop

say("macOS \(ProcessInfo.processInfo.operatingSystemVersionString)")

if command == "list" {
    for app in NSWorkspace.shared.runningApplications where app.activationPolicy == .regular {
        print("  \(app.bundleIdentifier ?? "?")  pid \(app.processIdentifier)  \(app.localizedName ?? "")")
    }
    exit(0)
}

guard trusted() else {
    say("Not allowed to read other apps yet. System Settings → Privacy & Security → Accessibility:")
    say("turn on the terminal this runs in (Terminal, iTerm, …), then run the probe again.")
    exit(1)
}

guard let app = running(bundle) else {
    say("\(bundle) is not running. Start it, or give another bundle id (`list` shows them).")
    exit(1)
}
say("\(app.localizedName ?? bundle) pid \(app.processIdentifier), \(app.bundleURL?.path ?? "?")")
let root = AXUIElementCreateApplication(app.processIdentifier)
wake(root)
// Chromium builds the tree a moment after it is asked for, as UIA's did on Windows.
Thread.sleep(forTimeInterval: 2)

if command == "dump" {
    var result = Walk()
    let t0 = Date()
    walk(root, depth: 0, into: &result) { element, role, depth in
        let pad = String(repeating: "  ", count: min(depth, 40))
        if let l = label(of: element, role: role) {
            let on = l.enabled.map { $0 ? "" : " (disabled)" } ?? ""
            print("\(pad)\(role)  \(l.attribute)=\"\(l.text.prefix(80))\"\(on)")
        } else {
            print("\(pad)\(role)")
        }
    }
    say(String(format: "%ld nodes, depth %ld, walked in %.0f ms", result.nodes, result.depth,
               Date().timeIntervalSince(t0) * 1000))
    exit(0)
}

guard command == "watch" else {
    print("usage: viblyy-ax-probe list | dump [bundle id] | watch [bundle id]")
    exit(2)
}

// watch: every half second, the labels that look like a turn's controls, the windows, the
// frontmost app and the walk's cost; every second, the CPU and the cache.
let interesting = try! NSRegularExpression(pattern: "stop|send|cancel|regenerat|retry", options: [.caseInsensitive])
func matters(_ text: String) -> Bool {
    interesting.firstMatch(in: text, range: NSRange(text.startIndex..., in: text)) != nil
}

say("watching; send a message, let it answer, then try covered, another Space and minimised. Ctrl-C ends.")
var lastLabels: Set<String> = []
var lastWindows = WindowState()
var lastFront = ""
var lastCache = cacheFiles()
say("cache: \(FileManager.default.fileExists(atPath: cacheFolder.path) ? "\(lastCache.count) files in \(cacheFolder.path)" : "no \(cacheFolder.path)")")
var tick = 0
var slowest = 0.0

while true {
    let t0 = Date()
    var result = Walk()
    walk(root, depth: 0, into: &result)
    let ms = Date().timeIntervalSince(t0) * 1000
    slowest = max(slowest, ms)

    let labels = Set(result.labels.filter { matters($0.text) }.map {
        "\($0.role) \($0.attribute)=\"\($0.text)\"\($0.enabled == false ? " disabled" : "")"
    })
    for gone in lastLabels.subtracting(labels).sorted() { say("- \(gone)") }
    for came in labels.subtracting(lastLabels).sorted() {
        say("+ \(came)  (walk \(Int(ms)) ms, \(result.nodes) nodes)")
    }
    lastLabels = labels

    let (state, _) = windows(of: root)
    if state != lastWindows {
        say("windows: \(state.count), minimised \(state.minimised), titles \(state.titles)")
        lastWindows = state
    }
    let front = NSWorkspace.shared.frontmostApplication?.bundleIdentifier ?? "?"
    if front != lastFront {
        say("frontmost: \(front)")
        lastFront = front
    }

    if tick % 2 == 0 {
        let c = cpu(of: app)
        let files = cacheFiles()
        var changed: [String] = []
        for (name, (size, date)) in files {
            if let old = lastCache[name], old.0 == size, old.1 == date { continue }
            changed.append("\(name) \(size) B, written \(String(format: "%.2f", Date().timeIntervalSince(date))) s ago")
        }
        lastCache = files
        for c in changed.sorted() { say("cache: \(c)") }
        if tick % 10 == 0 {
            say(String(format: "cpu %.1f %%, walk %.0f ms (slowest %.0f), %ld nodes", c, ms, slowest, result.nodes))
        } else if c >= 0 {
            print(String(format: "%@  cpu %.1f %%", stamp(), c))
        }
    }
    if app.isTerminated { say("the app quit"); exit(0) }
    tick += 1
    let rest = 0.5 - Date().timeIntervalSince(t0)
    if rest > 0 { Thread.sleep(forTimeInterval: rest) }
}
