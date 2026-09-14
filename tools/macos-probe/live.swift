/**
 * Viblyy — macOS live-probe
 *
 * Steg 0 för macOS, andra halvan. `main.swift` svarar på om konstruktionen går
 * att *bygga* — tap, aggregerat, kanaler — och det svaret är grönt sedan
 * 2026-08-04. Den här svarar på om den *fungerar*, vilket är en annan fråga och
 * den enda som kräver hårdvara.
 *
 * Tre frågor står öppna i docs/architecture.md#platform. Proben mäter dem i den
 * ordning de kan sänka tiern:
 *
 *   1. Flödar ljud genom tappen, eller kommer tystnad?   → `flow`
 *      Faller den finns ingen desktop-tier på macOS att bygga. Mät den först.
 *   2. Ger DRM-skyddat ljud tystnad i tappen?            → `flow --bundle com.apple.Music`
 *      Samma mätning, annan process. Skillnaden mot 1 är hela svaret.
 *   3. Glider rampen eller hackar den?                   → `ramp`
 *      Först här tystas något. Kör den sist.
 *
 * En CI-runner kan bygga och starta det här, men inte besvara något av det:
 * utgången är virtuell, ingen är inloggad, och TCC beter sig inte som mot en
 * riktig användare. Grönt i CI betyder att programmet är kört, inte att svaret
 * är ja.
 *
 * Bygg:  swiftc -O live.swift -o vibly-audio-live -framework CoreAudio -framework AVFoundation
 * Kör:   ./vibly-audio-live list
 *
 * Hjälparna nedan är medvetet kopierade från main.swift i stället för delade.
 * De två probarna har olika livslängd — den ena är klar, den andra körs så länge
 * macOS-tiern är öppen — och 50 rader CoreAudio-boilerplate är ett billigare pris
 * än att en gemensam fil kan sänka båda byggena samtidigt.
 */

import AVFoundation
import CoreAudio
import Darwin
import Foundation

let systemObject = AudioObjectID(kAudioObjectSystemObject)

// Radbuffrad utskrift. Går utskriften till en pipe — CI, `tee`, en fil du sparar
// undan — buffrar den annars i block, och en probe som dödas av en timeout tar då
// med sig precis de rader som visade var den fastnade.
setvbuf(stdout, nil, _IOLBF, 0)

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

func objectIDs(_ selector: AudioObjectPropertySelector) -> [AudioObjectID] {
    var addr = address(selector)
    var size: UInt32 = 0
    guard AudioObjectGetPropertyDataSize(systemObject, &addr, 0, nil, &size) == noErr, size > 0 else { return [] }

    var ids = [AudioObjectID](repeating: 0, count: Int(size) / MemoryLayout<AudioObjectID>.size)
    guard AudioObjectGetPropertyData(systemObject, &addr, 0, nil, &size, &ids) == noErr else { return [] }
    return ids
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

func dBFS(_ amplitude: Float) -> String {
    guard amplitude > 0 else { return "−∞ dBFS" }
    return String(format: "%.1f dBFS", 20 * log10(Double(amplitude)))
}

// ------------------------------------------------------------ processer

struct AudioProcess {
    let object: AudioObjectID
    let pid: Int32
    let bundle: String
    let playing: Bool

    /// Bundle-ID saknas för ungefär var sjätte process (mätt 2026-08-04, 2 av 12),
    /// så pid är den identifierare som alltid finns. Etiketten faller tillbaka på
    /// den i stället för att visa en tom rad.
    var label: String { bundle.isEmpty ? "pid \(pid)" : bundle }
}

func audioProcesses() -> [AudioProcess] {
    objectIDs(kAudioHardwarePropertyProcessObjectList).map { id in
        AudioProcess(object: id,
                     pid: intProperty(id, kAudioProcessPropertyPID) ?? -1,
                     bundle: stringProperty(id, kAudioProcessPropertyBundleID) ?? "",
                     playing: (intProperty(id, kAudioProcessPropertyIsRunningOutput) ?? 0) != 0)
    }
}

func defaultOutputDevice() -> AudioObjectID? {
    var id = AudioObjectID(kAudioObjectUnknown)
    var addr = address(kAudioHardwarePropertyDefaultOutputDevice)
    var size = UInt32(MemoryLayout<AudioObjectID>.size)
    guard AudioObjectGetPropertyData(systemObject, &addr, 0, nil, &size, &id) == noErr,
          id != AudioObjectID(kAudioObjectUnknown) else { return nil }
    return id
}

func streamFormat(_ device: AudioObjectID, scope: AudioObjectPropertyScope) -> AudioStreamBasicDescription? {
    var addr = address(kAudioDevicePropertyStreamFormat, scope: scope)
    var asbd = AudioStreamBasicDescription()
    var size = UInt32(MemoryLayout<AudioStreamBasicDescription>.size)
    guard AudioObjectGetPropertyData(device, &addr, 0, nil, &size, &asbd) == noErr else { return nil }
    return asbd
}

// ------------------------------------------------------------ mätaren

/// Skrivs bara från IO-tråden och läses först efter `AudioDeviceStop`. Den är en
/// struct bakom en rå pekare med flit: en klass hade dragit in ARC i en
/// realtidscallback, och en allokering där är precis den sortens hack proben
/// finns för att mäta.
struct Meter {
    var callbacks = 0
    var framesIn = 0
    var nonSilentFrames = 0
    var emptyInputCallbacks = 0
    var peak: Float = 0
    var sumSquares: Double = 0

    var lastHost: UInt64 = 0
    var minDeltaMs: Double = .greatestFiniteMagnitude
    var maxDeltaMs: Double = 0
    var sumDeltaMs: Double = 0
    var deltaCount = 0
    var lateCallbacks = 0
    var gapCallbacks = 0

    /// Största gain-hoppet vid en callbackgräns. Rampen räknas ur klocktid, så en
    /// callback som kommer sent ger ett hopp i stället för en glidning — och det
    /// är just det hoppet som hörs som ett hack.
    var maxGainStep: Float = 0
    var lastGain: Float = -1
    var renderedFrames = 0
}

// ------------------------------------------------------------ riggen

/// Tap + aggregerad enhet + IO-proc, med en rivning som går att köra flera gånger.
///
/// Regel 1 gäller även proben: så länge tappen lever är målprocessens normala
/// utgång tystad i `ramp`-läge, och hänger programmet där blir det tyst i stället
/// för lågt. Därför rivs riggen från signalhanterare, från atexit och från en
/// vakthund — tre vägar ut som inte förutsätter att mätningen blev klar.
final class Rig {
    private var tapID = AudioObjectID(kAudioObjectUnknown)
    private var aggregateID = AudioObjectID(kAudioObjectUnknown)
    private var procID: AudioDeviceIOProcID?
    private var running = false
    private let lock = NSLock()

    let outputDevice: AudioObjectID
    let outputUID: String
    private(set) var sampleRate: Double = 48_000
    private(set) var inputChannels = 0

    init?(target: Target, mute: Bool) {
        guard let output = defaultOutputDevice() else {
            print("ingen standardutgång — det finns inget att aggregera mot")
            return nil
        }
        // UID:n slås upp här och aldrig tidigare: den visade sig växla mellan
        // `AVIODevice` och `AVIODevice 2` över sex körningar (2026-08-04). En
        // cachad UID ger ett aggregat byggt mot något som inte finns, och
        // dämpningen misslyckas tyst.
        guard let uid = stringProperty(output, kAudioDevicePropertyDeviceUID) else {
            print("utgångens UID gick inte att läsa")
            return nil
        }
        outputDevice = output
        outputUID = uid

        let name = stringProperty(output, kAudioObjectPropertyName) ?? "namnlös"
        print("utgång           \(name) — UID \(uid)")

        let description: CATapDescription
        switch target {
        case .global:
            description = CATapDescription(stereoGlobalTapButExcludeProcesses: [])
            print("mål              allt systemljud (global tap)")
        case .process(let process):
            description = CATapDescription(stereoMixdownOfProcesses: [process.object])
            print("mål              \(process.label) (pid \(process.pid), \(process.playing ? "spelar" : "tyst just nu"))")
        }
        description.name = "Vibly-live"
        description.isPrivate = true
        // Hela mekanismen: `.mutedWhenTapped` tystar processens normala utgång så
        // länge tappen lever, och då är Viblys callback enda vägen ut för ljudet.
        // `flow`-läget mäter bara och får inte röra någons ljud.
        description.muteBehavior = mute ? .mutedWhenTapped : .unmuted
        print("mute-läge        \(mute ? ".mutedWhenTapped — processens ljud går bara genom oss" : ".unmuted — ljudet spelar som vanligt vid sidan om")")

        let tapStatus = AudioHardwareCreateProcessTap(description, &tapID)
        guard tapStatus == noErr else {
            print("tappen kunde inte skapas — \(describe(tapStatus))")
            return nil
        }

        let settings: [String: Any] = [
            kAudioAggregateDeviceNameKey: "Vibly live",
            kAudioAggregateDeviceUIDKey: UUID().uuidString,
            kAudioAggregateDeviceMainSubDeviceKey: uid,
            kAudioAggregateDeviceIsPrivateKey: true,
            kAudioAggregateDeviceIsStackedKey: false,
            kAudioAggregateDeviceTapAutoStartKey: true,
            kAudioAggregateDeviceSubDeviceListKey: [[kAudioSubDeviceUIDKey: uid]],
            kAudioAggregateDeviceTapListKey: [
                [kAudioSubTapUIDKey: description.uuid.uuidString,
                 kAudioSubTapDriftCompensationKey: true]
            ],
        ]

        let aggregateStatus = AudioHardwareCreateAggregateDevice(settings as CFDictionary, &aggregateID)
        guard aggregateStatus == noErr else {
            print("aggregerad enhet kunde inte skapas — \(describe(aggregateStatus))")
            teardown()
            return nil
        }

        if let format = streamFormat(aggregateID, scope: kAudioObjectPropertyScopeInput) {
            sampleRate = format.mSampleRate > 0 ? format.mSampleRate : 48_000
            inputChannels = Int(format.mChannelsPerFrame)
            let isFloat = format.mFormatFlags & kAudioFormatFlagIsFloat != 0
            let rate = String(format: "%.0f", sampleRate)
            print("ingång           \(rate) Hz, \(inputChannels) kanaler, \(format.mBitsPerChannel) bitar"
                  + (isFloat ? ", float" : ", INTE float — mätningen nedan förutsätter Float32"))
            if inputChannels == 0 {
                print("                 noll kanaler — tappen kom inte med i enheten, det finns inget att läsa")
            }
        } else {
            print("ingångens format gick inte att läsa — fortsätter ändå, men talen nedan är osäkra")
        }
    }

    func start(_ block: @escaping AudioDeviceIOBlock) -> Bool {
        // De två anropen skrivs ut var för sig. Blockerar något av dem är sista
        // raden i utskriften hela diagnosen, och det är inte hypotetiskt:
        // AudioDeviceStart mot ett aggregat byggt på Apple Virtual Sound Device
        // returnerar aldrig (mätt i CI 2026-08-09).
        print("skapar IO-proc…")
        let created = AudioDeviceCreateIOProcIDWithBlock(&procID, aggregateID, nil, block)
        guard created == noErr, procID != nil else {
            print("IO-proc kunde inte skapas — \(describe(created))")
            return false
        }
        print("startar enheten…")
        let started = AudioDeviceStart(aggregateID, procID)
        guard started == noErr else {
            print("IO-proc kunde inte startas — \(describe(started))")
            return false
        }
        print("igång.")
        lock.lock(); running = true; lock.unlock()
        return true
    }

    /// Idempotent, och den enda vägen tillbaka till ett normalt ljudläge.
    func teardown() {
        lock.lock()
        defer { lock.unlock() }

        if let proc = procID {
            if running { AudioDeviceStop(aggregateID, proc) }
            AudioDeviceDestroyIOProcID(aggregateID, proc)
            procID = nil
            running = false
        }
        if aggregateID != AudioObjectID(kAudioObjectUnknown) {
            let status = AudioHardwareDestroyAggregateDevice(aggregateID)
            if status != noErr { print("enheten kunde inte städas — \(describe(status))") }
            aggregateID = AudioObjectID(kAudioObjectUnknown)
        }
        if tapID != AudioObjectID(kAudioObjectUnknown) {
            let status = AudioHardwareDestroyProcessTap(tapID)
            if status != noErr { print("tappen kunde inte städas — \(describe(status))") }
            tapID = AudioObjectID(kAudioObjectUnknown)
        }
    }
}

enum Target {
    case global
    case process(AudioProcess)
}

// Riven från tre håll. `nonisolated(unsafe)` för att signalkällan och atexit ska
// nå den; åtkomsten är serialiserad av riggens egen lock.
nonisolated(unsafe) var activeRig: Rig?
nonisolated(unsafe) var interruptSource: DispatchSourceSignal?
let finished = DispatchSemaphore(value: 0)

func tearDownActiveRig() {
    activeRig?.teardown()
    activeRig = nil
}

/// Ctrl-C. Källan ligger på en global kö med flit: mätningen blockerar
/// huvudtråden, och en handler på .main hade köats bakom den och aldrig körts —
/// alltså ingen väg ut i just det läge där målets ljud går genom oss.
func armInterrupt() {
    signal(SIGINT, SIG_IGN)
    let source = DispatchSource.makeSignalSource(signal: SIGINT, queue: .global())
    source.setEventHandler {
        print("\navbrutet — river riggen")
        finished.signal()
    }
    source.resume()
    interruptSource = source
}

/// Absolut tidsgräns, räknad från innan riggen ens byggs.
///
/// Den tidigare vakthunden armerades efter `AudioDeviceStart`, vilket förutsatte
/// att starten returnerar. Den förutsättningen höll inte: på en runner utan
/// riktig klocka blockerade den för alltid, och då fanns ingen väg ut — i
/// ramp-läge med målets ljud redan tystat. Tystnad utan väg tillbaka är precis
/// det regel 1 förbjuder, så gränsen ska gälla även när CoreAudio aldrig svarar.
func armHardDeadline(_ seconds: Double) {
    DispatchQueue.global().asyncAfter(deadline: .now() + seconds) {
        print("""

        VAKTHUNDEN LÖSTE UT efter \(Int(seconds)) sekunder. Ett CoreAudio-anrop
        returnerade aldrig. Där utskriften ovan slutar är det som fastnade — skriv
        ner den raden, den är mätresultatet den här gången.
        """)
        // Sista utvägen om även rivningen blockerar. Processen dör, och coreaudiod
        // städar tappen och det privata aggregatet som ägdes av den.
        DispatchQueue.global().asyncAfter(deadline: .now() + 3) { _exit(2) }
        tearDownActiveRig()
        exit(2)
    }
}

// ------------------------------------------------------------ sampelåtkomst

/// Går igenom bufferlistan och plockar ut en kanal ur ett frame. Kanalerna kan
/// ligga som en buffer per kanal eller interleavade i en enda; båda förekommer
/// på ett aggregat och skillnaden syns inte förrän man läser fel.
@inline(__always)
func readSample(_ list: UnsafeMutableAudioBufferListPointer, channel: Int, frame: Int) -> Float {
    var remaining = channel
    for buffer in list {
        let channels = Int(buffer.mNumberChannels)
        if remaining < channels {
            guard let data = buffer.mData else { return 0 }
            let samples = data.assumingMemoryBound(to: Float.self)
            return samples[frame * channels + remaining]
        }
        remaining -= channels
    }
    return 0
}

@inline(__always)
func writeSample(_ list: UnsafeMutableAudioBufferListPointer, channel: Int, frame: Int, value: Float) {
    var remaining = channel
    for buffer in list {
        let channels = Int(buffer.mNumberChannels)
        if remaining < channels {
            guard let data = buffer.mData else { return }
            let samples = data.assumingMemoryBound(to: Float.self)
            samples[frame * channels + remaining] = value
            return
        }
        remaining -= channels
    }
}

@inline(__always)
func channelCount(_ list: UnsafeMutableAudioBufferListPointer) -> Int {
    var total = 0
    for buffer in list { total += Int(buffer.mNumberChannels) }
    return total
}

@inline(__always)
func frameCount(_ list: UnsafeMutableAudioBufferListPointer) -> Int {
    guard let first = list.first, first.mNumberChannels > 0 else { return 0 }
    return Int(first.mDataByteSize) / (MemoryLayout<Float>.size * Int(first.mNumberChannels))
}

// ------------------------------------------------------------ rampens form

struct RampPlan {
    let target: Double        // gain att dämpa ner till
    let rampSeconds: Double
    let holdSeconds: Double
    let leadInSeconds: Double

    var period: Double { leadInSeconds + rampSeconds + holdSeconds + rampSeconds }
}

/// Gain som funktion av klocktid, inte av callbacknummer. Det är avsiktligt:
/// räknas rampen per callback glider den alltid perfekt, även när callbacken
/// kommer sent — och då mäter proben sin egen bokföring i stället för ljudet.
@inline(__always)
func gain(at elapsed: Double, _ plan: RampPlan) -> Float {
    var t = elapsed.truncatingRemainder(dividingBy: plan.period)
    if t < plan.leadInSeconds { return 1 }
    t -= plan.leadInSeconds
    if t < plan.rampSeconds {
        return Float(1 + (plan.target - 1) * (t / plan.rampSeconds))
    }
    t -= plan.rampSeconds
    if t < plan.holdSeconds { return Float(plan.target) }
    t -= plan.holdSeconds
    return Float(plan.target + (1 - plan.target) * (t / plan.rampSeconds))
}

// ------------------------------------------------------------ körningen

var timebase = mach_timebase_info_data_t()
mach_timebase_info(&timebase)
let hostToMs = Double(timebase.numer) / Double(timebase.denom) / 1_000_000

/// Bygger riggen, läser formatet och river den — utan att starta IO.
///
/// Det är allt en CI-runner kan pröva deterministiskt, och `rig` finns för att
/// det ska gå att göra utan att låtsas mäta något. IO-vägen står utanför: den
/// enda utgång en runner har är virtuell, och `AudioDeviceStart` mot ett
/// aggregat byggt på den returnerar aldrig.
func inspectRig(target: Target) {
    armInterrupt()
    armHardDeadline(15)

    guard let rig = Rig(target: target, mute: false) else {
        print("\nriggen kom inte upp")
        exit(1)
    }
    activeRig = rig

    section("rivning")
    tearDownActiveRig()
    print("riggen byggd och riven utan att starta IO.")
    print("Det säger ingenting om ljud — kör `flow` på hårdvara för det.")
}

func run(target: Target, seconds: Double, plan: RampPlan?) {
    let mute = plan != nil

    // Före riggen, inte efter. Allt nedan kan blockera, och tappen skapas tidigt.
    armInterrupt()
    armHardDeadline(seconds + 10)

    guard let rig = Rig(target: target, mute: mute) else {
        print("\nriggen kom inte upp — ingenting mättes")
        exit(1)
    }
    activeRig = rig
    atexit { tearDownActiveRig() }

    let meter = UnsafeMutablePointer<Meter>.allocate(capacity: 1)
    meter.initialize(to: Meter())
    defer { meter.deinitialize(count: 1); meter.deallocate() }

    let sampleRate = rig.sampleRate
    let started = mach_absolute_time()

    let block: AudioDeviceIOBlock = { _, inputData, _, outputData, _ in
        let now = mach_absolute_time()
        let input = UnsafeMutableAudioBufferListPointer(UnsafeMutablePointer(mutating: inputData))
        let output = UnsafeMutableAudioBufferListPointer(outputData)

        // Utgången nollas alltid först. Utan det skriver vi ut vad som råkade
        // ligga i bufferten, och i `flow`-läget ska vi inte skriva alls.
        for buffer in output {
            if let data = buffer.mData { memset(data, 0, Int(buffer.mDataByteSize)) }
        }

        meter.pointee.callbacks += 1

        let deltaMs = meter.pointee.lastHost == 0 ? 0 : Double(now - meter.pointee.lastHost) * hostToMs
        meter.pointee.lastHost = now

        let frames = frameCount(input)
        let inChannels = channelCount(input)
        guard frames > 0, inChannels > 0 else {
            meter.pointee.emptyInputCallbacks += 1
            return
        }

        // Först här är buffertlängden känd, och därmed hur långt ett callbackavstånd
        // *borde* vara. Den första callbacken har inget föregående att mäta mot.
        if deltaMs > 0 {
            let expectedMs = Double(frames) / sampleRate * 1000
            meter.pointee.deltaCount += 1
            meter.pointee.sumDeltaMs += deltaMs
            if deltaMs > meter.pointee.maxDeltaMs { meter.pointee.maxDeltaMs = deltaMs }
            if deltaMs < meter.pointee.minDeltaMs { meter.pointee.minDeltaMs = deltaMs }
            if deltaMs > expectedMs * 2 { meter.pointee.lateCallbacks += 1 }
            if deltaMs > expectedMs * 5 { meter.pointee.gapCallbacks += 1 }
        }

        meter.pointee.framesIn += frames

        // Nivån ur tappen. Det här talet är hela svaret på fråga 1 och 2: en tap
        // som nekats behörighet skapas utan fel men levererar nollor.
        var peak = meter.pointee.peak
        var sum = meter.pointee.sumSquares
        var nonSilent = 0
        for frame in 0..<frames {
            var loudest: Float = 0
            for channel in 0..<inChannels {
                let value = abs(readSample(input, channel: channel, frame: frame))
                if value > loudest { loudest = value }
                sum += Double(value) * Double(value)
            }
            if loudest > 0 { nonSilent += 1 }
            if loudest > peak { peak = loudest }
        }
        meter.pointee.peak = peak
        meter.pointee.sumSquares = sum
        meter.pointee.nonSilentFrames += nonSilent

        guard let plan else { return }

        // Renderingsvägen: läs tappen, skriv utgången med gain. Interpolerat per
        // frame — hoppar gainen mellan callbackar hörs det som ett steg, och då
        // vore det stegen vi mätte och inte ljudvägen.
        let outChannels = channelCount(output)
        let outFrames = min(frames, frameCount(output))
        let elapsedAtStart = Double(now - started) * hostToMs / 1000

        let firstGain = gain(at: elapsedAtStart, plan)
        if meter.pointee.lastGain >= 0 {
            let step = abs(firstGain - meter.pointee.lastGain)
            if step > meter.pointee.maxGainStep { meter.pointee.maxGainStep = step }
        }

        var lastGain: Float = firstGain
        for frame in 0..<outFrames {
            let g = gain(at: elapsedAtStart + Double(frame) / sampleRate, plan)
            lastGain = g
            for channel in 0..<outChannels {
                let value = readSample(input, channel: channel % inChannels, frame: frame)
                writeSample(output, channel: channel, frame: frame, value: value * g)
            }
        }
        meter.pointee.lastGain = lastGain
        meter.pointee.renderedFrames += outFrames
    }

    section(mute ? "rampen" : "mätning")
    if mute {
        print("Målets ljud går nu bara genom oss. Lyssna: musiken ska sjunka mjukt,")
        print("ligga kvar dämpad och komma tillbaka — inte klicka, hacka eller stanna.")
    } else {
        print("Ingenting tystas. Spela musik i målprocessen medan mätningen pågår.")
    }
    print("kör \(String(format: "%.0f", seconds)) sekunder — Ctrl-C avbryter och river riggen\n")

    guard rig.start(block) else {
        tearDownActiveRig()
        exit(1)
    }

    // Mätningens egen längd. Den hårda gränsen ligger tio sekunder senare och
    // gäller även om vi aldrig kommer hit.
    DispatchQueue.global().asyncAfter(deadline: .now() + seconds) { finished.signal() }

    finished.wait()
    interruptSource?.cancel()
    tearDownActiveRig()

    report(meter.pointee, plan: plan)
}

// ------------------------------------------------------------ rapporten

func report(_ meter: Meter, plan: RampPlan?) {
    section("resultat")

    print("callbackar       \(meter.callbacks)")
    print("frames in        \(meter.framesIn)")
    if meter.emptyInputCallbacks > 0 {
        print("tomma callbackar \(meter.emptyInputCallbacks) — ingen ingång alls i dem")
    }

    guard meter.framesIn > 0 else {
        print("\nINGEN INGÅNG. Enheten levererade inga frames — det är inte ett svar på")
        print("om ljud flödar, det är ett trasigt rigg. Kontrollera att tappen kom med")
        print("i enheten (ingångskanaler > 0 ovan).")
        return
    }

    let ratio = Double(meter.nonSilentFrames) / Double(meter.framesIn)
    let rms = sqrt(meter.sumSquares / Double(meter.framesIn))

    print(String(format: "icke-tysta       %.1f %% av alla frames", ratio * 100))
    print("topp             \(dBFS(meter.peak))")
    print("RMS              \(dBFS(Float(rms)))")

    section("flödar ljud?")

    if meter.peak == 0 {
        print("""
        TYSTNAD. Tappen levererade \(meter.framesIn) frames och varenda ett var noll.

        Det här är det utfall som sänker tiern, men läs det inte som ett svar förrän
        du uteslutit de tre tråkiga förklaringarna:

          • spelade målprocessen faktiskt ljud under mätningen? Kör `list` igen och
            kontrollera att den står som "spelar"
          • pekar mätningen på rätt process? Chrome och Spotify har hjälpprocesser
            som äger ljudet i stället för huvudprocessen
          • nekade TCC? Se raden ovan, och titta i Systeminställningar →
            Integritetsskydd → Mikrofon / Ljudinspelning efter appen du körde från
            (Terminal, iTerm, Xcode — inte "vibly-audio-live")

        Är alla tre uteslutna är svaret att en tap kan skapas utan fel och ändå ge
        tystnad, och då finns det ingen desktop-tier på macOS att bygga den här vägen.
        """)
    } else if ratio < 0.5 {
        print("""
        LJUD, MEN GLESET. \(String(format: "%.1f", ratio * 100)) % av framen bar signal.

        Väntat om musiken startade sent eller pausades mitt i. Är det inte
        förklaringen är det värt en andra körning — glest ljud i tappen skulle betyda
        att dämpningen släpper igenom hål, och hål hörs.
        """)
    } else {
        print("""
        JA. Ljud flödar genom tappen — \(String(format: "%.1f", ratio * 100)) % av framen bar signal, topp \(dBFS(meter.peak)).

        Det är golvet under macOS desktop-tier, och det som `main.swift` aldrig kunde
        svara på.
        """)
    }

    guard let plan else { return }

    section("glider rampen?")

    let expectedMs = meter.deltaCount > 0 ? meter.sumDeltaMs / Double(meter.deltaCount) : 0
    print(String(format: "callbackperiod   snitt %.2f ms, min %.2f ms, max %.2f ms",
                 expectedMs,
                 meter.minDeltaMs == .greatestFiniteMagnitude ? 0 : meter.minDeltaMs,
                 meter.maxDeltaMs))
    print("sena callbackar  \(meter.lateCallbacks) över 2× förväntat, varav \(meter.gapCallbacks) över 5×")
    print("renderade frames \(meter.renderedFrames)")

    // Slopen är hur mycket gain rampen hinner ändra på en callbacklängd. Ett hopp
    // som är mycket större än så betyder att en callback kom sent nog att rampen
    // hann springa ifrån ljudet — det hörs som ett steg.
    let perCallback = plan.rampSeconds > 0 ? (1 - plan.target) * (expectedMs / 1000) / plan.rampSeconds : 0
    print(String(format: "gain-hopp        max %.4f (väntat per callback: %.4f)",
                 Double(meter.maxGainStep), perCallback))

    let jitterRatio = expectedMs > 0 ? meter.maxDeltaMs / expectedMs : 0
    let stepRatio = perCallback > 0 ? Double(meter.maxGainStep) / perCallback : 0

    if jitterRatio > 3 || stepRatio > 4 || meter.gapCallbacks > 0 {
        print("""

        HACKAR. Största callbackavstånd var \(String(format: "%.1f", jitterRatio))× snittet, \(meter.gapCallbacks) callbackar kom mer än
        5× för sent, och gainen hoppade \(String(format: "%.1f", stepRatio))× mer än en callbacklängd motiverar.

        Rampen glider alltså inte — den tar steg där callbacken kom sent. Det är
        hörbart, och det är ett argument för att lägga rampen i enhetens takt i
        stället för i klocktid, eller för att dämpa mindre brant.
        """)
    } else {
        print("""

        GLIDER. Callbackavstånden höll sig inom \(String(format: "%.1f", jitterRatio))× snittet och gainen tog inga
        steg utöver vad rampens lutning motiverar.

        Talen säger att bokföringen är jämn. Att det *lät* jämnt är fortfarande ditt
        omdöme, inte proben — skriv in båda.
        """)
    }
}

// ------------------------------------------------------------ ingång

func printUsage() {
    print("""
    Viblyy — macOS live-probe

      vibly-audio-live list
          Processer med ljud just nu, med bundle-ID och pid.

      vibly-audio-live rig [mål]
          Bygger tap och aggregerad enhet, läser formatet, river. Startar
          ingen IO och mäter inget ljud. Det är det CI kan pröva.

      vibly-audio-live flow [mål] [--seconds N]
          Mäter om ljud faktiskt flödar genom tappen. Tystar ingenting.
          DRM-frågan är samma kommando mot Apple Music:
              vibly-audio-live flow --bundle com.apple.Music

      vibly-audio-live ramp [mål] [--seconds N] [--gain 0.25] [--ramp-ms 400]
          Tystar målets normala utgång, renderar vidare med gain och mäter om
          rampen glider. Kör den sist — den rör användarens ljud.

      Mål:  --bundle com.spotify.client | --pid 1234 | --global
      Övrigt: --ask-tcc  begär mikrofonbehörighet innan mätningen

    Svaren skrivs in i docs/architecture.md#platform, inte i en överlämning.
    """)
}

var arguments = Array(CommandLine.arguments.dropFirst())
guard let command = arguments.first else {
    printUsage()
    exit(0)
}
arguments.removeFirst()

func value(for flag: String) -> String? {
    guard let index = arguments.firstIndex(of: flag), index + 1 < arguments.count else { return nil }
    return arguments[index + 1]
}

if command == "list" {
    section("processer med ljud")
    let processes = audioProcesses()
    if processes.isEmpty {
        print("listan är tom — inget spelar, eller så ser vi den inte")
    } else {
        for process in processes {
            print("  pid \(process.pid)\t\(process.playing ? "spelar" : "tyst  ")\t\(process.bundle.isEmpty ? "— (inget bundle-ID)" : process.bundle)")
        }
        print("\nVälj den som står som \"spelar\". Chrome och Spotify äger ofta ljudet i en")
        print("hjälpprocess, så det är inte säkert att huvudappen är rätt rad.")
    }
    exit(0)
}

guard command == "flow" || command == "ramp" || command == "rig" else {
    printUsage()
    exit(command == "--help" || command == "-h" ? 0 : 1)
}

section("miljö")

let os = ProcessInfo.processInfo.operatingSystemVersion
print("macOS            \(os.majorVersion).\(os.minorVersion).\(os.patchVersion)")
if os.majorVersion < 14 || (os.majorVersion == 14 && os.minorVersion < 4) {
    print("process taps KRÄVER 14.4 — allt nedan väntas misslyckas")
}

// En signal, inte ett svar. Taps gränsar till samma förtroendefråga som mikrofonen,
// men det är inte bevisat att det är samma TCC-tjänst som styr dem. Det som avgör
// står längre ner: bär framen signal eller är de nollor?
let tcc = AVCaptureDevice.authorizationStatus(for: .audio)
let tccLabel: String
switch tcc {
case .authorized: tccLabel = "beviljad"
case .denied: tccLabel = "NEKAD"
case .restricted: tccLabel = "spärrad av policy"
case .notDetermined: tccLabel = "inte tillfrågad än"
@unknown default: tccLabel = "okänd"
}
print("ljudbehörighet   \(tccLabel)  (signal — tystnad nedan är det som avgör)")

if arguments.contains("--ask-tcc") {
    let waiter = DispatchSemaphore(value: 0)
    AVCaptureDevice.requestAccess(for: .audio) { granted in
        print("ljudbehörighet   \(granted ? "beviljad efter fråga" : "nekad efter fråga")")
        waiter.signal()
    }
    waiter.wait()
}

let processes = audioProcesses()
var target: Target = .global

if let bundle = value(for: "--bundle") {
    guard let match = processes.first(where: { $0.bundle == bundle }) else {
        print("\nhittade ingen process med bundle-ID \(bundle)")
        print("kör `vibly-audio-live list` — appen kanske inte har öppnat ljud än")
        exit(1)
    }
    target = .process(match)
} else if let pidText = value(for: "--pid"), let pid = Int32(pidText) {
    guard let match = processes.first(where: { $0.pid == pid }) else {
        print("\nhittade ingen ljudprocess med pid \(pid)")
        exit(1)
    }
    target = .process(match)
} else if !arguments.contains("--global") {
    // Utan mål: ta den som faktiskt spelar. Det är nästan alltid rätt, och att
    // gissa fel är billigt jämfört med att inte mäta alls.
    if let playing = processes.first(where: { $0.playing }) {
        target = .process(playing)
        print("inget mål angivet — valde \(playing.label), den enda som spelar")
    } else {
        print("inget mål angivet och ingen process spelar — faller tillbaka på global tap")
    }
}

if command == "rig" {
    inspectRig(target: target)
    exit(0)
}

let seconds = Double(value(for: "--seconds") ?? "") ?? 12
let plan: RampPlan? = command == "ramp"
    ? RampPlan(target: Double(value(for: "--gain") ?? "") ?? 0.25,
               rampSeconds: (Double(value(for: "--ramp-ms") ?? "") ?? 400) / 1000,
               holdSeconds: 1.5,
               leadInSeconds: 0.5)
    : nil

run(target: target, seconds: seconds, plan: plan)
