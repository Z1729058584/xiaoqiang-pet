import AVFoundation

@MainActor
final class PetSoundService {
    private var player: AVAudioPlayer?
    private let melodyEngine = AVAudioEngine()
    private let melodyNode = AVAudioPlayerNode()
    private var melodyReady = false

    func playMeow() { playResource("cat_meow", looping: false) }

    func playPurr(looping: Bool = false) { playResource("cat_purr", looping: looping) }

    func stop() {
        player?.stop()
        player = nil
        melodyNode.stop()
        if melodyEngine.isRunning { melodyEngine.stop() }
    }

    func playMelody() {
        stop()
        let sampleRate = 44_100.0
        let notes: [(Double, Double)] = [
            (392.0, 0.34), (440.0, 0.34), (523.25, 0.5), (440.0, 0.32),
            (392.0, 0.34), (329.63, 0.52), (392.0, 0.34), (440.0, 0.34),
            (523.25, 0.45), (587.33, 0.45), (523.25, 0.7)
        ]
        let frameCount = notes.reduce(0) { $0 + Int($1.1 * sampleRate) }
        guard let format = AVAudioFormat(standardFormatWithSampleRate: sampleRate, channels: 1),
              let buffer = AVAudioPCMBuffer(pcmFormat: format, frameCapacity: AVAudioFrameCount(frameCount)),
              let samples = buffer.floatChannelData?[0] else { return }

        buffer.frameLength = AVAudioFrameCount(frameCount)
        var offset = 0
        for (frequency, duration) in notes {
            let count = Int(duration * sampleRate)
            for index in 0..<count {
                let phase = 2 * Double.pi * frequency * Double(index) / sampleRate
                let attack = Double(index) / (sampleRate * 0.025)
                let release = Double(count - index) / (sampleRate * 0.04)
                let edge = min(min(attack, release), 1)
                let fundamental = sin(phase)
                let catlikeHarmonic = 0.22 * sin(phase * 2.01)
                samples[offset + index] = Float((fundamental + catlikeHarmonic) * 0.18 * max(0, edge))
            }
            offset += count
        }

        do {
            if !melodyReady {
                melodyEngine.attach(melodyNode)
                melodyEngine.connect(melodyNode, to: melodyEngine.mainMixerNode, format: format)
                melodyReady = true
            }
            try melodyEngine.start()
            melodyNode.scheduleBuffer(buffer, at: nil)
            melodyNode.play()
        } catch {
            stop()
        }
    }

    private func playResource(_ name: String, looping: Bool) {
        stop()
        let url = Bundle.main.url(forResource: name, withExtension: "wav", subdirectory: "Sounds")
            ?? Bundle.main.url(forResource: name, withExtension: "wav")
        guard let url else { return }
        do {
            let next = try AVAudioPlayer(contentsOf: url)
            next.numberOfLoops = looping ? -1 : 0
            next.volume = 0.72
            next.prepareToPlay()
            next.play()
            player = next
        } catch {
            player = nil
        }
    }
}
