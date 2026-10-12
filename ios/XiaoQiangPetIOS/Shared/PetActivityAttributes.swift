import ActivityKit
import Foundation

struct PetActivityAttributes: ActivityAttributes {
    struct ContentState: Codable, Hashable {
        var action: PetAction
        var message: String
        var hunger: Int
        var energy: Int
    }

    var petName: String
    var skin: PetSkin
}
