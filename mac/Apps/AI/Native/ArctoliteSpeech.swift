// Arctolite AI's ears and voice: Apple's own speech recognition and voices behind a small C interface (MacSpeech.cs calls it).
//
// Nothing said leaves this Mac: every request has requiresOnDeviceRecognition set, and a language without a model on this
// Mac is refused before the microphone opens. The microphone is open only between ear_start and ear_stop.
import AppKit
import AVFoundation
import NaturalLanguage
import Speech

/// kind, number (a request's, a listening's or a sentence's), text, two values. Called on any thread.
public typealias Told = @convention(c) (Int32, Int64, UnsafePointer<CChar>?, Double, Double) -> Void
private var told: Told?
private enum Kind: Int32 { case access = 1, level = 2, words = 3, noWords = 4, earStopped = 5, speaking = 10, word = 11, spoken = 12, hushed = 13 }
private func tell(_ k: Kind, _ n: Int64 = 0, _ text: String? = nil, _ a: Double = 0, _ b: Double = 0) {
    if let text { text.withCString { told?(k.rawValue, n, $0, a, b) } } else { told?(k.rawValue, n, nil, a, b) }
}
private func str(_ p: UnsafePointer<CChar>?) -> String { p.map { String(cString: $0) } ?? "" }
private func out(_ s: String) -> UnsafeMutablePointer<CChar>? { strdup(s) }

@_cdecl("as_init") public func asInit(_ f: Told?) { told = f }
@_cdecl("as_free") public func asFree(_ p: UnsafeMutablePointer<CChar>?) { free(p) }

// ───────── permissions: 0 not asked yet, 1 no, 2 yes ─────────

private func speechAccess(_ s: SFSpeechRecognizerAuthorizationStatus) -> Int32 { s == .authorized ? 2 : s == .notDetermined ? 0 : 1 }
@_cdecl("as_access") public func asAccess(_ microphone: Int32) -> Int32 {
    if microphone == 0 { return speechAccess(SFSpeechRecognizer.authorizationStatus()) }
    let s = AVCaptureDevice.authorizationStatus(for: .audio)
    return s == .authorized ? 2 : s == .notDetermined ? 0 : 1
}
/// Asks (macOS' own window, once); the answer comes as an access event with this number.
@_cdecl("as_ask") public func asAsk(_ microphone: Int32, _ n: Int64) {
    if microphone == 0 { SFSpeechRecognizer.requestAuthorization { tell(.access, n, nil, Double(speechAccess($0))) } }
    else { AVCaptureDevice.requestAccess(for: .audio) { tell(.access, n, nil, $0 ? 2 : 1) } }
}

// ───────── languages and voices, one per line, fields apart by tabs ─────────

/// Every language Apple's recognition knows: "en-US⇥1", 1 when its model is on this Mac. Takes about half a second.
@_cdecl("as_languages") public func asLanguages() -> UnsafeMutablePointer<CChar>? {
    out(SFSpeechRecognizer.supportedLocales().map { l in l.identifier(.bcp47) + "\t" + (SFSpeechRecognizer(locale: l)?.supportsOnDeviceRecognition == true ? "1" : "0") }.joined(separator: "\n"))
}
/// 1: this language's model is on this Mac.
@_cdecl("as_on_device") public func asOnDevice(_ language: UnsafePointer<CChar>?) -> Int32 { SFSpeechRecognizer(locale: Locale(identifier: str(language)))?.supportsOnDeviceRecognition == true ? 1 : 0 }

/// The installed voices: id, name, language, quality (1 to 3). Sound effects and personal voices are left out.
@_cdecl("as_voices") public func asVoices() -> UnsafeMutablePointer<CChar>? {
    out(AVSpeechSynthesisVoice.speechVoices().filter { v in if #available(macOS 14, *) { return v.voiceTraits.isDisjoint(with: [.isNoveltyVoice, .isPersonalVoice]) } else { return true } }
        .map { [$0.identifier, $0.name, $0.language, String($0.quality.rawValue)].joined(separator: "\t") }.joined(separator: "\n"))
}
/// The voice macOS itself would use for a language ("" when it has none).
@_cdecl("as_usual_voice") public func asUsualVoice(_ language: UnsafePointer<CChar>?) -> UnsafeMutablePointer<CChar>? { out(AVSpeechSynthesisVoice(language: str(language))?.identifier ?? "") }
/// What language a text is in ("en"), "" when that isn't clear.
@_cdecl("as_language_of") public func asLanguageOf(_ text: UnsafePointer<CChar>?) -> UnsafeMutablePointer<CChar>? {
    let r = NLLanguageRecognizer(); r.processString(String(str(text).prefix(600)))
    guard let (l, p) = r.languageHypotheses(withMaximum: 1).first, p > 0.75 else { return out("") }
    return out(l.rawValue)
}

// ───────── speaking ─────────

private final class Mouth: NSObject, AVSpeechSynthesizerDelegate, @unchecked Sendable {
    let synth = AVSpeechSynthesizer(); var numbers: [ObjectIdentifier: Int64] = [:]; let lock = NSLock()
    override init() { super.init(); synth.delegate = self }
    func n(_ u: AVSpeechUtterance, done: Bool = false) -> Int64 { lock.lock(); defer { lock.unlock() }; return (done ? numbers.removeValue(forKey: ObjectIdentifier(u)) : numbers[ObjectIdentifier(u)]) ?? -1 }
    func say(_ n: Int64, _ text: String, _ voice: String, _ rate: Float, _ pitch: Float, _ volume: Float) {
        let u = AVSpeechUtterance(string: text); if !voice.isEmpty { u.voice = AVSpeechSynthesisVoice(identifier: voice) }
        u.rate = rate; u.pitchMultiplier = pitch; u.volume = volume
        lock.lock(); numbers[ObjectIdentifier(u)] = n; lock.unlock(); synth.speak(u)
    }
    func speechSynthesizer(_: AVSpeechSynthesizer, didStart u: AVSpeechUtterance) { tell(.speaking, n(u)) }
    func speechSynthesizer(_: AVSpeechSynthesizer, willSpeakRangeOfSpeechString r: NSRange, utterance u: AVSpeechUtterance) { tell(.word, n(u), nil, Double(r.location), Double(r.length)) }
    func speechSynthesizer(_: AVSpeechSynthesizer, didFinish u: AVSpeechUtterance) { tell(.spoken, n(u, done: true)) }
    func speechSynthesizer(_: AVSpeechSynthesizer, didCancel u: AVSpeechUtterance) { tell(.hushed, n(u, done: true)) }
}
private var mouth: Mouth?
/// Says a sentence after the ones already waiting. rate: 0…1, 0.5 is normal. Main thread.
@_cdecl("as_say") public func asSay(_ n: Int64, _ text: UnsafePointer<CChar>?, _ voice: UnsafePointer<CChar>?, _ rate: Double, _ pitch: Double, _ volume: Double) {
    if mouth == nil { mouth = Mouth() }
    mouth!.say(n, str(text), str(voice), Float(rate), Float(pitch), Float(volume))
}
/// Silence, now, and lets the voices go. Main thread.
@_cdecl("as_hush") public func asHush() { mouth?.synth.stopSpeaking(at: .immediate); mouth = nil; own?.stop(); own = nil; player?.stop(); player = nil }

/// The voice chosen in System Settings. Siri's voices are only to be had this way: macOS doesn't list them for apps, and the
/// newer speech interface swaps them for another voice. Each sentence is made into a sound first and then played like the
/// natural voices' (spoken directly, a Siri voice says it's done long before it is, and the next would talk over it).
private final class OwnVoice: NSObject, NSSpeechSynthesizerDelegate {
    let synth = NSSpeechSynthesizer(); var waiting: [(Int64, String, Float, Float)] = [], now: (Int64, String, Float, URL)?; let normal: Float
    override init() { normal = synth.rate; super.init(); synth.delegate = self }
    func say(_ n: Int64, _ text: String, _ speed: Float, _ volume: Float) { waiting.append((n, text, speed, volume)); next() }
    func next() {
        guard now == nil, !waiting.isEmpty else { return }
        let (n, text, speed, volume) = waiting.removeFirst(); let to = FileManager.default.temporaryDirectory.appendingPathComponent("arctolite-\(UUID().uuidString).aiff")
        synth.rate = normal * speed; now = (n, text, volume, to); if !synth.startSpeaking(text, to: to) { made() }
    }
    func made() {
        guard let (n, text, volume, at) = now else { return }; now = nil; let sound = try? Data(contentsOf: at); try? FileManager.default.removeItem(at: at)
        if let sound, sound.count > 4096 { play(n, sound, volume) } else { text.withCString { asSay(n, $0, "", Double(AVSpeechUtteranceDefaultSpeechRate), 1, Double(volume)) } }
        DispatchQueue.main.async { [weak self] in self?.next() }
    }
    func stop() { waiting = []; synth.delegate = nil; synth.stopSpeaking(); if let at = now?.3 { try? FileManager.default.removeItem(at: at) }; now = nil }
    func speechSynthesizer(_: NSSpeechSynthesizer, didFinishSpeaking ok: Bool) { made() }
}
private var own: OwnVoice?
/// speed: 1 is normal. Main thread.
@_cdecl("as_say_own") public func asSayOwn(_ n: Int64, _ text: UnsafePointer<CChar>?, _ speed: Double, _ volume: Double) { if own == nil { own = OwnVoice() }; own!.say(n, str(text), Float(speed), Float(volume)) }
/// The id of the voice chosen in System Settings; "" when macOS keeps it to itself (a Siri voice).
@_cdecl("as_own_voice") public func asOwnVoice() -> UnsafeMutablePointer<CChar>? { out(NSSpeechSynthesizer.defaultVoice.rawValue) }

/// Plays finished recordings (the natural voices, samples) one after the other.
private final class Recordings: NSObject, AVAudioPlayerDelegate {
    var waiting: [(Int64, AVAudioPlayer)] = [], now: (Int64, AVAudioPlayer)?
    func play(_ n: Int64, _ sound: Data, _ volume: Float) { guard let p = try? AVAudioPlayer(data: sound) else { tell(.spoken, n); return }; p.volume = volume; p.delegate = self; p.prepareToPlay(); waiting.append((n, p)); next() }
    func next() { guard now == nil, !waiting.isEmpty else { return }; now = waiting.removeFirst(); if now!.1.play() { tell(.speaking, now!.0) } else { done() } }
    func done() { guard let (n, _) = now else { return }; now = nil; tell(.spoken, n); next() }
    func stop() { waiting = []; now?.1.delegate = nil; now?.1.stop(); now = nil }
    func audioPlayerDidFinishPlaying(_ p: AVAudioPlayer, successfully _: Bool) { if p === now?.1 { done() } }
    func audioPlayerDecodeErrorDidOccur(_ p: AVAudioPlayer, error _: Error?) { if p === now?.1 { done() } }
}
private var player: Recordings?
private func play(_ n: Int64, _ sound: Data, _ volume: Float) { if player == nil { player = Recordings() }; player!.play(n, sound, volume) }
/// A whole sound file (WAV, MP3). Main thread.
@_cdecl("as_play") public func asPlay(_ n: Int64, _ sound: UnsafePointer<UInt8>, _ length: Int32, _ volume: Double) { play(n, Data(bytes: sound, count: Int(length)), Float(volume)) }

// ───────── listening ─────────

private final class Ear {
    static let q = DispatchQueue(label: "arctolite.ear"); static let results: OperationQueue = { let o = OperationQueue(); o.maxConcurrentOperationCount = 1; o.underlyingQueue = q; return o }()
    let recognizer: SFSpeechRecognizer; let echo: Bool
    var engine: AVAudioEngine?, watcher: NSObjectProtocol?, file: DispatchSourceTimer?
    var request: SFSpeechAudioBufferRecognitionRequest?, task: SFSpeechRecognitionTask?, turn: Int64 = 0
    /// The last second or so while nobody is being recognised: the start of an interruption is in it.
    var recent: [AVAudioPCMBuffer] = [], recentSeconds = 0.0, open = true
    private(set) var cancels = false

    init(_ r: SFSpeechRecognizer, echo: Bool) { recognizer = r; self.echo = echo; r.queue = Ear.results }

    func start() throws {
        let e = AVAudioEngine(), input = e.inputNode; cancels = false
        if echo && !noEcho {
            do {
                try input.setVoiceProcessingEnabled(true); cancels = true
                if #available(macOS 14, *) { input.voiceProcessingOtherAudioDuckingConfiguration = .init(enableAdvancedDucking: false, duckingLevel: .min) } // the answer mustn't get quieter
            } catch { NSLog("Arctolite AI: no echo cancellation: %@", error.localizedDescription) }
        }
        var f = input.outputFormat(forBus: 0)
        if f.sampleRate == 0 || f.channelCount == 0 {
            guard cancels else { throw trouble("No microphone was found.") }
            try? input.setVoiceProcessingEnabled(false); cancels = false; f = input.outputFormat(forBus: 0)
            guard f.sampleRate > 0, f.channelCount > 0 else { throw trouble("No microphone was found.") }
        }
        input.installTap(onBus: 0, bufferSize: AVAudioFrameCount(f.sampleRate / 12), format: f) { [weak self] b, _ in
            guard let self, let m = Ear.mono(b) else { return }
            Ear.q.async { self.hear(m) }
        }
        e.prepare()
        do { try e.start() } catch {
            input.removeTap(onBus: 0); guard cancels else { throw error }
            // Some microphones can't be opened with echo cancellation: without it then.
            NSLog("Arctolite AI: echo cancellation didn't start: %@", error.localizedDescription); noEcho = true; try start(); return
        }
        engine = e
        // Another microphone was plugged in or chosen: open that one.
        watcher = NotificationCenter.default.addObserver(forName: .AVAudioEngineConfigurationChange, object: e, queue: nil) { [weak self] _ in Ear.q.async { self?.again() } }
    }
    private var noEcho: Bool = false
    private func trouble(_ s: String) -> NSError { NSError(domain: "Arctolite", code: 1, userInfo: [NSLocalizedDescriptionKey: s]) }
    private func again() {
        guard open, engine != nil else { return }
        shut(); do { try start() } catch { open = false; tell(.earStopped, 0, error.localizedDescription) }
    }
    private func shut() {
        if let watcher { NotificationCenter.default.removeObserver(watcher) }; watcher = nil
        engine?.inputNode.removeTap(onBus: 0); engine?.stop(); engine = nil
    }

    /// One channel is enough (echo cancellation gives several), and it must be ours: the engine uses its buffer again.
    static func mono(_ b: AVAudioPCMBuffer) -> AVAudioPCMBuffer? {
        guard let from = b.floatChannelData, let f = AVAudioFormat(commonFormat: .pcmFormatFloat32, sampleRate: b.format.sampleRate, channels: 1, interleaved: false),
              let m = AVAudioPCMBuffer(pcmFormat: f, frameCapacity: b.frameLength), let to = m.floatChannelData else { return nil }
        m.frameLength = b.frameLength; let step = b.stride
        for i in 0..<Int(b.frameLength) { to[0][i] = from[0][i * step] }
        return m
    }
    func hear(_ b: AVAudioPCMBuffer) {
        guard open, let s = b.floatChannelData, b.frameLength > 0 else { return }
        var sum: Float = 0; for i in 0..<Int(b.frameLength) { sum += s[0][i] * s[0][i] }
        let seconds = Double(b.frameLength) / b.format.sampleRate
        if let request { request.append(b) } else {
            recent.append(b); recentSeconds += seconds
            while recentSeconds > 1.2, recent.count > 1 { recentSeconds -= Double(recent[0].frameLength) / recent[0].format.sampleRate; recent.removeFirst() }
        }
        tell(.level, turn, nil, Double((sum / Float(b.frameLength)).squareRoot()) * 32768, seconds * 1000)
    }

    func listen(_ n: Int64) {
        drop(); guard open else { return }
        let r = SFSpeechAudioBufferRecognitionRequest(); r.requiresOnDeviceRecognition = true; r.shouldReportPartialResults = true; r.addsPunctuation = true; r.taskHint = .dictation; r.contextualStrings = ["Arctolite"]
        turn = n; request = r
        for b in recent { r.append(b) }; recent = []; recentSeconds = 0
        task = recognizer.recognitionTask(with: r) { [weak self] result, error in
            guard let self, self.turn == n else { return }
            if let result { tell(.words, n, result.bestTranscription.formattedString, result.isFinal ? 1 : 0, result.speechRecognitionMetadata != nil ? 1 : 0); if result.isFinal { self.done() }; return }
            if let error = error as NSError? { self.done(); tell(.noWords, n, "\(error.domain) \(error.code)\t\(error.localizedDescription)") }
        }
    }
    /// The question is over: the last words come as a final result.
    func finish() { request?.endAudio(); request = nil }
    private func done() { request = nil; task = nil }
    func drop() { turn = 0; request?.endAudio(); request = nil; task?.cancel(); task = nil }
    func stop() { open = false; drop(); file?.cancel(); file = nil; shut(); recent = [] }

    /// For tests: a sound file, at its own pace, in place of the microphone; then silence.
    func play(_ path: String) throws {
        let a = try AVAudioFile(forReading: URL(fileURLWithPath: path)); let f = a.processingFormat; let size = AVAudioFrameCount(f.sampleRate / 12)
        let t = DispatchSource.makeTimerSource(queue: Ear.q); t.schedule(deadline: .now(), repeating: Double(size) / f.sampleRate)
        t.setEventHandler { [weak self] in
            guard let self, let b = AVAudioPCMBuffer(pcmFormat: f, frameCapacity: size) else { return }
            if a.framePosition < a.length { try? a.read(into: b, frameCount: size) }
            if b.frameLength == 0 { b.frameLength = size; if let s = b.floatChannelData { for c in 0..<Int(f.channelCount) { for i in 0..<Int(size) { s[c][i * b.stride] = 0 } } } }
            if let m = Ear.mono(b) { self.hear(m) }
        }
        file = t; t.resume()
    }
}
private var ear: Ear?

/// Opens the microphone. Nil: it's open. Else why not, in words. Takes a moment: not on the main thread. `file`: a sound file in its place (tests).
@_cdecl("as_ear_start") public func asEarStart(_ language: UnsafePointer<CChar>?, _ echo: Int32, _ file: UnsafePointer<CChar>?) -> UnsafeMutablePointer<CChar>? {
    Ear.q.sync {
        ear?.stop(); ear = nil
        guard let r = SFSpeechRecognizer(locale: Locale(identifier: str(language))) else { return out("language") }
        guard r.supportsOnDeviceRecognition else { return out("language") } // never over the network
        let e = Ear(r, echo: echo != 0)
        do { if let file { try e.play(str(file)) } else { try e.start() } } catch { e.stop(); return out(error.localizedDescription) }
        ear = e; return nil
    }
}
/// 1: what the Mac itself plays is taken out of what the microphone hears.
@_cdecl("as_ear_cancels_echo") public func asEarCancelsEcho() -> Int32 { Ear.q.sync { ear?.cancels == true ? 1 : 0 } }
/// Recognises from now on (and the second before); words come with this number.
@_cdecl("as_ear_listen") public func asEarListen(_ n: Int64) { Ear.q.async { ear?.listen(n) } }
@_cdecl("as_ear_finish") public func asEarFinish() { Ear.q.async { ear?.finish() } }
@_cdecl("as_ear_drop") public func asEarDrop() { Ear.q.async { ear?.drop() } }
/// Closes the microphone (macOS' orange dot goes out). Waits until it is.
@_cdecl("as_ear_stop") public func asEarStop() { Ear.q.sync { ear?.stop(); ear = nil } }
