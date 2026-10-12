import Foundation

enum PetPersistence {
    static let appGroup = "group.com.xiaoqiang.pet"
    static let dataKey = "pet.data.v1"

    static var defaults: UserDefaults {
        UserDefaults(suiteName: appGroup) ?? .standard
    }

    static func load() -> PetData {
        guard let data = defaults.data(forKey: dataKey),
              var decoded = try? JSONDecoder().decode(PetData.self, from: data) else {
            return PetData()
        }
        decoded.normalize()
        return decoded
    }

    static func save(_ value: PetData) {
        var normalized = value
        normalized.normalize()
        guard let data = try? JSONEncoder().encode(normalized) else { return }
        defaults.set(data, forKey: dataKey)
    }
}

