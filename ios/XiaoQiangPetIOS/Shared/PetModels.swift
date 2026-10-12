import Foundation

enum PetSkin: String, Codable, CaseIterable, Identifiable, Hashable {
    case xiaoqiang
    case blueWhiteFemale

    var id: String { rawValue }

    var displayName: String {
        switch self {
        case .xiaoqiang: "小强原皮肤"
        case .blueWhiteFemale: "蓝白母猫"
        }
    }

    var atlasName: String {
        switch self {
        case .xiaoqiang: "XiaoQiang"
        case .blueWhiteFemale: "BlueWhiteFemale"
        }
    }
}

enum PetAction: String, Codable, CaseIterable, Hashable {
    case idle
    case walking
    case petted
    case dragged
    case landing
    case eating
    case grooming
    case sleeping
    case watching
    case seekingAttention
    case playing
    case stretching
    case singing
}

struct PetProfile: Codable, Equatable {
    var name = "小强"
    var ownerNickname = ""
    var birthday: Date?
    var activity = 52.0
    var attachment = 58.0
    var curiosity = 48.0
    var habits = ["爱干净", "工作陪伴"]
    var hobbies = ["发呆", "零食"]

    mutating func normalize() {
        name = String(name.trimmingCharacters(in: .whitespacesAndNewlines).prefix(12))
        if name.isEmpty { name = "小强" }
        ownerNickname = String(ownerNickname.trimmingCharacters(in: .whitespacesAndNewlines).prefix(12))
        activity = activity.clamped(to: 0...100)
        attachment = attachment.clamped(to: 0...100)
        curiosity = curiosity.clamped(to: 0...100)
        habits = Array(Set(habits.map { String($0.prefix(12)) }.filter { !$0.isEmpty })).prefixArray(6)
        hobbies = Array(Set(hobbies.map { String($0.prefix(12)) }.filter { !$0.isEmpty })).prefixArray(6)
    }
}

struct PetVitals: Codable, Equatable {
    var hunger = 18.0
    var energy = 82.0
    var mood = 76.0
    var bond = 12.0
    var interactionCount = 0
    var companionDays = 1
    var createdAt = Date()
    var lastSeenAt = Date()

    mutating func normalize() {
        hunger = hunger.clamped(to: 0...100)
        energy = energy.clamped(to: 0...100)
        mood = mood.clamped(to: 0...100)
        bond = bond.clamped(to: 0...100)
        interactionCount = max(0, interactionCount)
        companionDays = max(1, companionDays)
    }
}

struct PetPreferences: Codable, Equatable {
    var behaviorFrequency = 52.0
    var quietStartHour = 23
    var quietEndHour = 8
    var gentleReminders = true
    var soundEnabled = true
    var voiceRepliesEnabled = true
    var skin = PetSkin.xiaoqiang
}

struct PetData: Codable, Equatable {
    var schemaVersion = 1
    var profile = PetProfile()
    var vitals = PetVitals()
    var preferences = PetPreferences()

    mutating func normalize() {
        profile.normalize()
        vitals.normalize()
        preferences.behaviorFrequency = preferences.behaviorFrequency.clamped(to: 0...100)
        preferences.quietStartHour = preferences.quietStartHour.clamped(to: 0...23)
        preferences.quietEndHour = preferences.quietEndHour.clamped(to: 0...23)
    }
}

extension Comparable {
    func clamped(to range: ClosedRange<Self>) -> Self {
        min(max(self, range.lowerBound), range.upperBound)
    }
}

private extension Array {
    func prefixArray(_ count: Int) -> [Element] { Array(prefix(count)) }
}
