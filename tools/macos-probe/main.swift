/**
 * Viblyy — macOS-probe
 *
 * Step 0 for macOS: measure what CoreAudio actually allows before anything is built
 * against it. The same role inspect-ai-provider.js has for a new AI service, and the
 * same rule — never guess, measure.
 *
 * The question the probe exists for: are process taps (macOS 14.4+) enough for ducking
 * per application, or does macOS become browser plus pause? The background and what the
 * answer means are in docs/architecture.md#platform.
 *
 * It runs in CI because the project has no Mac. That means it can answer whether the
 * API exists, compiles, links and returns noErr — but not whether the ducking sounds
 * good. Runners are VMs with no real audio output. The rest requires hardware, and the
 * probe exists so that session can be spent measuring instead of searching.
 *
 *
 * Bygg:  swiftc -O main.swift -o vibly-audio-probe -framework CoreAudio
 * Run:   ./vibly-audio-probe
 */

import CoreAudio
import Foundation

let systemObject = AudioObjectID(kAudioObjectSystemObject)

// ------------------------------------------------------------ helpers

func address(_ selector: AudioObjectPropertySelector,
             scope: AudioObjectPropertyScope = kAudioObjectPropertyScopeGlobal) -> AudioObjectPropertyAddress {
    AudioObjectPropertyAddress(mSelector: selector,
                               mScope: scope,
                               mElement: kAudioObjectPropertyElementMain)
}

/// OSStatus from CoreAudio is usually four ASCII characters, not a number. Printed as
/// an integer the error cannot be looked up, and that is the whole point of the probe.
func describe(_ status: OSStatus) -> String {
    let n = UInt32(bitPattern: status)
    let bytes = [UInt8((n >> 24) & 0xff), UInt8((n >> 16) & 0xff),
                 UInt8((n >> 8) & 0xff), UInt8(n & 0xff)]
    if bytes.allSatisfy({ $0 >= 0x20 && $0 < 0x7f }),
       let text = String(bytes: bytes, encoding: .ascii) {
        return "'\(text)' (\(status))"
    }
    return "\(status)"
}

func hasProperty(_ object: AudioObjectID, _ selector: AudioObjectPropertySelector) -> Bool {
    var addr = address(selector)
    return AudioObjectHasProperty(object, &addr)
}

func objectIDs(_ selector: AudioObjectPropertySelector) -> (ids: [AudioObjectID], status: OSStatus) {
    var addr = address(selector)
    var size: UInt32 = 0

    var status = AudioObjectGetPropertyDataSize(systemObject, &addr, 0, nil, &size)
    guard status == noErr else { return ([], status) }
    guard size > 0 else { return ([], noErr) }

    var ids = [AudioObjectID](repeating: 0, count: Int(size) / MemoryLayout<AudioObjectID>.size)
    status = AudioObjectGetPropertyData(systemObject, &addr, 0, nil, &size, &ids)
    guard status == noErr else { return ([], status) }
    return (ids, noErr)
}

func stringProperty(_ object: AudioObjectID, _ selector: AudioObjectPropertySelector) -> String? {
    var addr = address(selector)
    var size = UInt32(MemoryLayout<CFString?>.size)
    var value: CFString?
    let status = withUnsafeMutablePointer(to: &value) {
        AudioObjectGetPropertyData(object, &addr, 0, nil, &size, $0)
    }
    guard status == noErr, let value else { return nil }
    return value as String
}

func intProperty(_ object: AudioObjectID, _ selector: AudioObjectPropertySelector) -> Int32? {
    var addr = address(selector)
    var value: Int32 = 0
    var size = UInt32(MemoryLayout<Int32>.size)
    let status = AudioObjectGetPropertyData(object, &addr, 0, nil, &size, &value)
    return status == noErr ? value : nil
}

func section(_ title: String) {
    print("\n── \(title) " + String(repeating: "─", count: max(0, 60 - title.count)))
}

// ------------------------------------------------------------ 1. environment

section("environment")

let os = ProcessInfo.processInfo.operatingSystemVersion
print("macOS            \(os.majorVersion).\(os.minorVersion).\(os.patchVersion)")
#if arch(arm64)
print("arkitektur       arm64")
#else
print("arkitektur       x86_64")
#endif

// Process taps arrived in 14.4. Below that version the rest of the probe is meaningless
// — and that it compiles only says the SDK is newer than the machine.
let tapsSupported = os.majorVersion > 14 || (os.majorVersion == 14 && os.minorVersion >= 4)
print("process taps     \(tapsSupported ? "supported by the OS version" : "REQUIRES 14.4 — everything below is expected to fail")")

// ------------------------------------------------------------ 2. outputs

section("audio outputs")

// A runner without a real output is expected. It is noted here so the errors further
// down can be told apart from errors caused by the API.
var defaultOutput = AudioObjectID(kAudioObjectUnknown)
var outputAddr = address(kAudioHardwarePropertyDefaultOutputDevice)
var outputSize = UInt32(MemoryLayout<AudioObjectID>.size)
let outputStatus = AudioObjectGetPropertyData(systemObject, &outputAddr, 0, nil, &outputSize, &defaultOutput)

if outputStatus == noErr, defaultOutput != AudioObjectID(kAudioObjectUnknown) {
    let name = stringProperty(defaultOutput, kAudioObjectPropertyName) ?? "unnamed"
    print("default output   \(name) (id \(defaultOutput))")
} else {
    print("default output   missing — \(describe(outputStatus))")
    print("                 expected in CI; an aggregate device cannot be measured without an output")
}

// ------------------------------------------------------------ 3. the process list

section("processes with audio")

print("kAudioHardwarePropertyProcessObjectList exists: \(hasProperty(systemObject, kAudioHardwarePropertyProcessObjectList))")

let (processes, listStatus) = objectIDs(kAudioHardwarePropertyProcessObjectList)

if listStatus != noErr {
    print("could not be read — \(describe(listStatus))")
} else if processes.isEmpty {
    print("the list is empty — nothing is playing, or we cannot see it")
} else {
    print("\(processes.count) processes:\n")
    for object in processes {
        let pid = intProperty(object, kAudioProcessPropertyPID).map(String.init) ?? "?"
        let bundle = stringProperty(object, kAudioProcessPropertyBundleID) ?? "—"
        let out = intProperty(object, kAudioProcessPropertyIsRunningOutput)
        let playing = out.map { $0 != 0 ? "playing" : "silent" } ?? "unknown"
        print("  id \(object)  pid \(pid)  \(playing)  \(bundle)")
    }
}

// ------------------------------------------------------------ 4. the tap

section("process tap")

// Two variants, because they can fail on different things: the global one is the one
// that most resembles eavesdropping and therefore the one TCC is most likely to stop,
// while the process-directed one is what Viblyy would actually use.
func tryTap(_ label: String, _ description: CATapDescription) {
    description.name = "Vibly-probe"
    description.isPrivate = true

    // .unmuted deliberately. Ducking would use .mutedWhenTapped — muting a process is
    // the whole mechanism — but a probe must not touch anyone's audio.
    description.muteBehavior = .unmuted

    var tapID = AudioObjectID(kAudioObjectUnknown)
    let status = AudioHardwareCreateProcessTap(description, &tapID)

    if status == noErr {
        print("\(label): OK (id \(tapID))")
        let destroyed = AudioHardwareDestroyProcessTap(tapID)
        if destroyed != noErr {
            print("\(label): could not be cleaned up — \(describe(destroyed))")
        }
    } else {
        print("\(label): NEKAD — \(describe(status))")
    }
}

tryTap("global tap    ", CATapDescription(monoGlobalTapButExcludeProcesses: []))

if let first = processes.first {
    tryTap("tap on process", CATapDescription(stereoMixdownOfProcesses: [first]))
} else {
    print("tap on process: skipped — no process to target")
}

// ------------------------------------------------------------ 5. aggregate device

section("aggregerad enhet")

/// The construction ducking would actually use: the tap is placed in a private
/// aggregate device together with the output, and Viblyy renders on with gain in the
/// device's IO callback. The last part that can be measured without hardware — that it
/// can be created. How it sounds cannot be judged against a virtual output.
func inputChannels(of device: AudioObjectID) -> Int? {
    var addr = address(kAudioDevicePropertyStreamConfiguration, scope: kAudioObjectPropertyScopeInput)

    var size: UInt32 = 0
    guard AudioObjectGetPropertyDataSize(device, &addr, 0, nil, &size) == noErr, size > 0 else { return nil }

    let buffer = UnsafeMutableRawPointer.allocate(
        byteCount: Int(size), alignment: MemoryLayout<AudioBufferList>.alignment)
    defer { buffer.deallocate() }

    guard AudioObjectGetPropertyData(device, &addr, 0, nil, &size, buffer) == noErr else { return nil }

    let list = UnsafeMutableAudioBufferListPointer(buffer.assumingMemoryBound(to: AudioBufferList.self))
    return list.reduce(0) { $0 + Int($1.mNumberChannels) }
}

func probeAggregate(output: AudioObjectID) {
    guard let outputUID = stringProperty(output, kAudioDevicePropertyDeviceUID) else {
        print("the output's UID could not be read — skipping")
        return
    }
    print("output UID       \(outputUID)")

    // The tap has to live while the device is built, so this one is created separately
    // from the attempts above and cleaned up last.
    let description = processes.isEmpty
        ? CATapDescription(monoGlobalTapButExcludeProcesses: [])
        : CATapDescription(stereoMixdownOfProcesses: processes)
    description.name = "Vibly-probe-aggregate"
    description.isPrivate = true
    description.muteBehavior = .unmuted

    var tapID = AudioObjectID(kAudioObjectUnknown)
    let tapStatus = AudioHardwareCreateProcessTap(description, &tapID)
    guard tapStatus == noErr else {
        print("the tap could not be created — \(describe(tapStatus))")
        return
    }
    defer {
        let status = AudioHardwareDestroyProcessTap(tapID)
        if status != noErr { print("the tap could not be cleaned up — \(describe(status))") }
    }

    let tapUID = description.uuid.uuidString
    print("tappens UID      \(tapUID)")

    let settings: [String: Any] = [
        kAudioAggregateDeviceNameKey: "Viblyy probe",
        kAudioAggregateDeviceUIDKey: UUID().uuidString,
        kAudioAggregateDeviceMainSubDeviceKey: outputUID,
        // Private: the device must never appear in the user's Sound settings. A visible
        // device left behind would be a footprint to clean up.
        kAudioAggregateDeviceIsPrivateKey: true,
        kAudioAggregateDeviceIsStackedKey: false,
        kAudioAggregateDeviceTapAutoStartKey: true,
        kAudioAggregateDeviceSubDeviceListKey: [
            [kAudioSubDeviceUIDKey: outputUID]
        ],
        kAudioAggregateDeviceTapListKey: [
            [kAudioSubTapUIDKey: tapUID,
             kAudioSubTapDriftCompensationKey: true]
        ],
    ]

    var aggregateID = AudioObjectID(kAudioObjectUnknown)
    let status = AudioHardwareCreateAggregateDevice(settings as CFDictionary, &aggregateID)

    guard status == noErr else {
        print("aggregerad enhet: NEKAD — \(describe(status))")
        return
    }
    print("aggregerad enhet: OK (id \(aggregateID))")

    // That the device exists doesn't mean the tap made it in. The channels do: without
    // a tap in the list the device has no input channels to read audio from, and then
    // there is nothing to render on with gain.
    if let channels = inputChannels(of: aggregateID) {
        print("input channels   \(channels)\(channels == 0 ? "  — the tap did NOT make it in" : "")")
    } else {
        print("input channels   could not be read")
    }

    let destroyed = AudioHardwareDestroyAggregateDevice(aggregateID)
    if destroyed != noErr {
        print("the device could not be cleaned up — \(describe(destroyed))")
    }
}

if defaultOutput != AudioObjectID(kAudioObjectUnknown) {
    probeAggregate(output: defaultOutput)
} else {
    print("skipped — no output to aggregate against")
}

// ------------------------------------------------------------ what remains

section("what the probe does not answer")

print("""
That the tap is created without error is not the same as audio coming out of it. A tap
denied permission can look identical from here, and a CI runner is not a representative
TCC environment — the job runs without a logged-in GUI session.

Requires hardware, and is deliberately not here:

  • whether audio actually flows through the tap, and what TCC asks the user about.
    Measure that first — if it fails there is no tier to build
  • whether the ramp glides or stutters when the audio goes through its own IO callback
  • whether DRM-protected audio (Apple Music) comes out as silence in the tap

What is measured above is that the construction can be built, never that it sounds good.
The output in CI is virtual.

Write the answer into docs/architecture.md#platform — not into a handover that gets
overwritten.
""")
