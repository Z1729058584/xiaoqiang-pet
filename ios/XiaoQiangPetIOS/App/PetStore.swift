import ActivityKit
import SwiftUI
import WidgetKit

@MainActor
final class PetStore: ObservableObject {
    @Published var data: PetData
    @Published private(set) var action: PetAction = .idle
    @Published private(set) var bubble = "脸很严肃，心很软。"

    private var behaviorTask: Task<Void, Never>?
    private var returnTask: Task<Void, Never>?
    private var started = false
    private let activityController = PetLiveActivityController()
    private let sound = PetSoundService()

    init() {
        data = PetPersistence.load()
        applyElapsedTime()
    }

    func start() {
        guard !started else { return }
        started = true
        TextureLibrary.preload()
        behaviorTask = Task { [weak self] in
            while !Task.isCancelled {
                try? await Task.sleep(for: .seconds(30))
                guard let self else { return }
                self.advanceVitals(seconds: 30)
                self.chooseAutomaticBehavior()
            }
        }
    }

    func handleScenePhase(_ phase: ScenePhase) {
        if phase == .background || phase == .inactive {
            data.vitals.lastSeenAt = Date()
            save()
        } else if phase == .active {
            applyElapsedTime()
        }
    }

    func pet() {
        data.vitals.mood = (data.vitals.mood + 5).clamped(to: 0...100)
        data.vitals.bond = (data.vitals.bond + 1.2).clamped(to: 0...100)
        data.vitals.interactionCount += 1
        if data.preferences.soundEnabled { sound.playPurr() }
        perform(.petted, message: "再摸一下也不是不行。", duration: 2.2)
    }

    func feed() {
        data.vitals.hunger = (data.vitals.hunger - 26).clamped(to: 0...100)
        data.vitals.mood = (data.vitals.mood + 4).clamped(to: 0...100)
        data.vitals.bond = (data.vitals.bond + 0.8).clamped(to: 0...100)
        data.vitals.interactionCount += 1
        if data.preferences.soundEnabled { sound.playMeow() }
        perform(.eating, message: "我没有催饭，是碗在催。", duration: 3.4)
    }

    func call() {
        data.vitals.mood = (data.vitals.mood + 2).clamped(to: 0...100)
        if data.preferences.soundEnabled { sound.playMeow() }
        perform(.seekingAttention, message: "来了。我本来就在附近。", duration: 2.6)
    }

    func sleep() {
        returnTask?.cancel()
        action = .sleeping
        bubble = "我闭眼只是为了思考。"
        if data.preferences.soundEnabled { sound.playPurr(looping: true) }
        save()
        activityController.show(data: data, action: action, message: bubble)
    }

    func wake() {
        data.vitals.energy = (data.vitals.energy + 18).clamped(to: 0...100)
        sound.stop()
        perform(.idle, message: "醒了。继续陪你。", duration: 2)
        activityController.end()
    }

    func sing() {
        data.vitals.energy = (data.vitals.energy - 4).clamped(to: 0...100)
        if data.preferences.soundEnabled { sound.playMelody() }
        perform(.singing, message: "这首歌只在手机巡演。", duration: 6)
    }

    func beginDrag() {
        returnTask?.cancel()
        action = .dragged
        bubble = "抱稳一点。"
    }

    func endDrag() {
        perform(.landing, message: "落地。仪态还在。", duration: 0.8)
    }

    func updateProfile(_ update: (inout PetData) -> Void) {
        update(&data)
        data.normalize()
        save()
    }

    func save(reloadWidgets: Bool = true) {
        data.vitals.lastSeenAt = Date()
        PetPersistence.save(data)
        if reloadWidgets { WidgetCenter.shared.reloadAllTimelines() }
        if !data.preferences.soundEnabled { sound.stop() }
    }

    private func perform(_ next: PetAction, message: String, duration: Double) {
        returnTask?.cancel()
        action = next
        bubble = message
        save()
        returnTask = Task { [weak self] in
            try? await Task.sleep(for: .seconds(duration))
            guard !Task.isCancelled, let self else { return }
            self.action = .idle
            self.bubble = self.idleMessage()
        }
    }

    private func chooseAutomaticBehavior() {
        guard action == .idle, !isQuietTime else { return }
        let chance = 0.03 + data.preferences.behaviorFrequency / 2500
        guard Double.random(in: 0...1) < chance else { return }

        if data.vitals.energy < 24 {
            sleep()
        } else if data.vitals.hunger > 78 {
            perform(.seekingAttention, message: "路过饭碗时，可以看一眼。", duration: 3)
        } else {
            let choices: [PetAction] = [.walking, .grooming, .watching, .playing, .stretching]
            let selected = choices.randomElement() ?? .walking
            let message: String = switch selected {
            case .walking: "巡视一下我的领地。"
            case .grooming: "毛没有乱，是光线问题。"
            case .watching: "你忙你的，我看看。"
            case .playing: "这不是闹，是训练。"
            default: "伸展一下，继续陪你。"
            }
            perform(selected, message: message, duration: selected == .walking ? 6 : 3.5)
        }
    }

    private var isQuietTime: Bool {
        let hour = Calendar.current.component(.hour, from: Date())
        let start = data.preferences.quietStartHour
        let end = data.preferences.quietEndHour
        if start == end { return false }
        return start < end ? (hour >= start && hour < end) : (hour >= start || hour < end)
    }

    private func advanceVitals(seconds: TimeInterval) {
        let minutes = seconds / 60
        data.vitals.hunger = (data.vitals.hunger + minutes * 0.18).clamped(to: 0...100)
        if action == .sleeping {
            data.vitals.energy = (data.vitals.energy + minutes * 0.65).clamped(to: 0...100)
        } else {
            data.vitals.energy = (data.vitals.energy - minutes * 0.11).clamped(to: 0...100)
        }
        if data.vitals.hunger > 80 {
            data.vitals.mood = (data.vitals.mood - minutes * 0.08).clamped(to: 0...100)
        }
        save(reloadWidgets: false)
    }

    private func applyElapsedTime() {
        let elapsed = min(max(Date().timeIntervalSince(data.vitals.lastSeenAt), 0), 7 * 24 * 3600)
        advanceVitals(seconds: elapsed)
        let elapsedDays = Calendar.current.dateComponents([.day], from: data.vitals.createdAt, to: Date()).day ?? 0
        let days = max(1, elapsedDays + 1)
        data.vitals.companionDays = days
    }

    private func idleMessage() -> String {
        data.vitals.hunger > 75 ? "我不饿，只是饭碗有点空。" : "脸很严肃，心很软。"
    }
}

@MainActor
private final class PetLiveActivityController {
    private var activity: Activity<PetActivityAttributes>?

    func show(data: PetData, action: PetAction, message: String) {
        let state = PetActivityAttributes.ContentState(
            action: action,
            message: message,
            hunger: Int(data.vitals.hunger.rounded()),
            energy: Int(data.vitals.energy.rounded()))
        Task {
            if let activity {
                await activity.update(ActivityContent(state: state, staleDate: Date().addingTimeInterval(3600)))
            } else if ActivityAuthorizationInfo().areActivitiesEnabled {
                let attributes = PetActivityAttributes(petName: data.profile.name, skin: data.preferences.skin)
                activity = try? Activity.request(
                    attributes: attributes,
                    content: ActivityContent(state: state, staleDate: Date().addingTimeInterval(3600)))
            }
        }
    }

    func end() {
        guard let activity else { return }
        self.activity = nil
        Task { await activity.end(nil, dismissalPolicy: .immediate) }
    }
}
