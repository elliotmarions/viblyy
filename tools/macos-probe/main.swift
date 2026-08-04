/**
 * Flow — macOS-probe
 *
 * Steg 0 för macOS: mät vad CoreAudio faktiskt släpper igenom innan något byggs
 * mot det. Samma roll som inspect-ai-provider.js har för en ny AI-tjänst, och
 * samma regel — gissa aldrig, mät.
 *
 * Frågan proben finns för: räcker process taps (macOS 14.4+) till dämpning per
 * program, eller blir macOS webbläsare plus paus? Bakgrunden och vad svaret
 * betyder står i docs/architecture.md#plattform.
 *
 * Den körs i CI eftersom projektet inte har någon Mac. Det gör att den kan svara
 * på om API:et finns, kompilerar, länkar och returnerar noErr — men inte på om
 * dämpningen låter bra. Runners är VM:er utan riktig ljudutgång. Resten kräver
 * hårdvara, och proben finns för att den sessionen ska gå åt till att mäta i
 * stället för att leta.
 *
 * Bygg:  swiftc -O main.swift -o flow-audio-probe -framework CoreAudio
 * Kör:   ./flow-audio-probe
 */

import CoreAudio
import Foundation

let systemObject = AudioObjectID(kAudioObjectSystemObject)

// ------------------------------------------------------------ hjälpare

func address(_ selector: AudioObjectPropertySelector,
             scope: AudioObjectPropertyScope = kAudioObjectPropertyScopeGlobal) -> AudioObjectPropertyAddress {
    AudioObjectPropertyAddress(mSelector: selector,
                               mScope: scope,
                               mElement: kAudioObjectPropertyElementMain)
}

/// OSStatus från CoreAudio är oftast fyra ASCII-tecken, inte ett tal. Skrivs det
/// ut som heltal går felet inte att slå upp, och det är hela poängen med proben.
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

// ------------------------------------------------------------ 1. miljö

section("miljö")

let os = ProcessInfo.processInfo.operatingSystemVersion
print("macOS            \(os.majorVersion).\(os.minorVersion).\(os.patchVersion)")
#if arch(arm64)
print("arkitektur       arm64")
#else
print("arkitektur       x86_64")
#endif

// Process taps kom i 14.4. Under den versionen är resten av proben meningslös —
// och att den kompilerar säger bara att SDK:n är nyare än maskinen.
let tapsSupported = os.majorVersion > 14 || (os.majorVersion == 14 && os.minorVersion >= 4)
print("process taps     \(tapsSupported ? "stöds av OS-versionen" : "KRÄVER 14.4 — allt nedan väntas misslyckas")")

// ------------------------------------------------------------ 2. utgångar

section("ljudutgångar")

// En runner utan riktig utgång är väntat. Det är noterat här för att felen längre
// ner ska gå att skilja från fel som beror på API:et.
var defaultOutput = AudioObjectID(kAudioObjectUnknown)
var outputAddr = address(kAudioHardwarePropertyDefaultOutputDevice)
var outputSize = UInt32(MemoryLayout<AudioObjectID>.size)
let outputStatus = AudioObjectGetPropertyData(systemObject, &outputAddr, 0, nil, &outputSize, &defaultOutput)

if outputStatus == noErr, defaultOutput != AudioObjectID(kAudioObjectUnknown) {
    let name = stringProperty(defaultOutput, kAudioObjectPropertyName) ?? "namnlös"
    print("standardutgång   \(name) (id \(defaultOutput))")
} else {
    print("standardutgång   saknas — \(describe(outputStatus))")
    print("                 väntat i CI; en aggregerad enhet går inte att mäta utan utgång")
}

// ------------------------------------------------------------ 3. processlistan

section("processer med ljud")

print("kAudioHardwarePropertyProcessObjectList finns: \(hasProperty(systemObject, kAudioHardwarePropertyProcessObjectList))")

let (processes, listStatus) = objectIDs(kAudioHardwarePropertyProcessObjectList)

if listStatus != noErr {
    print("kunde inte läsas — \(describe(listStatus))")
} else if processes.isEmpty {
    print("listan är tom — inget spelar, eller så ser vi den inte")
} else {
    print("\(processes.count) processer:\n")
    for object in processes {
        let pid = intProperty(object, kAudioProcessPropertyPID).map(String.init) ?? "?"
        let bundle = stringProperty(object, kAudioProcessPropertyBundleID) ?? "—"
        let out = intProperty(object, kAudioProcessPropertyIsRunningOutput)
        let playing = out.map { $0 != 0 ? "spelar" : "tyst" } ?? "okänt"
        print("  id \(object)  pid \(pid)  \(playing)  \(bundle)")
    }
}

// ------------------------------------------------------------ 4. tappen

section("process tap")

// Två varianter, eftersom de kan falla på olika saker: den globala är den som
// mest liknar avlyssning och därför den TCC troligast stoppar, medan den
// processriktade är den Flow faktiskt skulle använda.
func tryTap(_ label: String, _ description: CATapDescription) {
    description.name = "Flow-probe"
    description.isPrivate = true

    // .unmuted med flit. Ducking skulle använda .mutedWhenTapped — att tysta en
    // process är hela mekanismen — men en probe ska inte röra någons ljud.
    description.muteBehavior = .unmuted

    var tapID = AudioObjectID(kAudioObjectUnknown)
    let status = AudioHardwareCreateProcessTap(description, &tapID)

    if status == noErr {
        print("\(label): OK (id \(tapID))")
        let destroyed = AudioHardwareDestroyProcessTap(tapID)
        if destroyed != noErr {
            print("\(label): kunde inte städas — \(describe(destroyed))")
        }
    } else {
        print("\(label): NEKAD — \(describe(status))")
    }
}

tryTap("global tap    ", CATapDescription(monoGlobalTapButExcludeProcesses: []))

if let first = processes.first {
    tryTap("tap på process", CATapDescription(stereoMixdownOfProcesses: [first]))
} else {
    print("tap på process: hoppas över — ingen process att rikta mot")
}

// ------------------------------------------------------------ 5. aggregerad enhet

section("aggregerad enhet")

/// Konstruktionen dämpningen faktiskt skulle använda: tappen läggs i en privat
/// aggregerad enhet tillsammans med utgången, och Flow renderar vidare med gain i
/// enhetens IO-callback. Sista biten som går att mäta utan hårdvara — att den går
/// att skapa. Hur den låter går inte att avgöra mot en virtuell utgång.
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
        print("utgångens UID gick inte att läsa — hoppar över")
        return
    }
    print("utgångens UID    \(outputUID)")

    // Tappen måste leva medan enheten byggs, så den här skapas separat från
    // försöken ovan och städas sist.
    let description = processes.isEmpty
        ? CATapDescription(monoGlobalTapButExcludeProcesses: [])
        : CATapDescription(stereoMixdownOfProcesses: processes)
    description.name = "Flow-probe-aggregate"
    description.isPrivate = true
    description.muteBehavior = .unmuted

    var tapID = AudioObjectID(kAudioObjectUnknown)
    let tapStatus = AudioHardwareCreateProcessTap(description, &tapID)
    guard tapStatus == noErr else {
        print("tappen kunde inte skapas — \(describe(tapStatus))")
        return
    }
    defer {
        let status = AudioHardwareDestroyProcessTap(tapID)
        if status != noErr { print("tappen kunde inte städas — \(describe(status))") }
    }

    let tapUID = description.uuid.uuidString
    print("tappens UID      \(tapUID)")

    let settings: [String: Any] = [
        kAudioAggregateDeviceNameKey: "Flow probe",
        kAudioAggregateDeviceUIDKey: UUID().uuidString,
        kAudioAggregateDeviceMainSubDeviceKey: outputUID,
        // Privat: enheten ska aldrig dyka upp i Ljud-inställningarna för
        // användaren. En kvarlämnad synlig enhet vore ett fotavtryck att städa.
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

    // Att enheten finns säger inte att tappen kom med i den. Kanalerna gör det:
    // utan tap i listan har enheten inga ingångskanaler att läsa ljudet ur, och
    // då finns ingenting att rendera vidare med gain.
    if let channels = inputChannels(of: aggregateID) {
        print("ingångskanaler   \(channels)\(channels == 0 ? "  — tappen kom INTE med" : "")")
    } else {
        print("ingångskanaler   kunde inte läsas")
    }

    let destroyed = AudioHardwareDestroyAggregateDevice(aggregateID)
    if destroyed != noErr {
        print("enheten kunde inte städas — \(describe(destroyed))")
    }
}

if defaultOutput != AudioObjectID(kAudioObjectUnknown) {
    probeAggregate(output: defaultOutput)
} else {
    print("hoppas över — ingen utgång att aggregera mot")
}

// ------------------------------------------------------------ vad som återstår

section("vad proben inte svarar på")

print("""
Att tappen skapas utan fel är inte samma sak som att ljud kommer ut ur den. En
tap som nekas behörighet kan se likadan ut härifrån, och en CI-runner är ingen
representativ TCC-miljö — jobbet kör utan inloggad GUI-session.

Kräver hårdvara, och ligger avsiktligt inte här:

  • om ljud faktiskt flödar genom tappen, och vad TCC frågar användaren om.
    Mät den först — faller den finns ingen tier att bygga
  • om rampen glider eller hackar när ljudet går genom en egen IO-callback
  • om DRM-skyddat ljud (Apple Music) kommer ut som tystnad i tappen

Det som mäts ovan är att konstruktionen går att bygga, aldrig att den låter bra.
Utgången i CI är virtuell.

Skriv in svaret i docs/architecture.md#plattform — inte i en överlämning som
skrivs över.
""")
