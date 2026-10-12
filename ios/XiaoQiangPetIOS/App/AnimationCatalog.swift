import SpriteKit

struct PetAnimationSpec {
    let frames: [String]
    let frameDuration: TimeInterval
    let repeats: Bool
}

enum AnimationCatalog {
    static func spec(skin: PetSkin, action: PetAction) -> PetAnimationSpec {
        switch skin {
        case .xiaoqiang:
            return defaultSpec(action)
        case .blueWhiteFemale:
            return blueWhiteSpec(action)
        }
    }

    private static func defaultSpec(_ action: PetAction) -> PetAnimationSpec {
        switch action {
        case .idle: return .init(frames: ["idle_0", "idle_0", "idle_0", "idle_1"], frameDuration: 0.7, repeats: true)
        case .walking: return .init(frames: names("walk_v2", 8), frameDuration: 0.085, repeats: true)
        case .petted, .seekingAttention: return .init(frames: ["pet_0"], frameDuration: 0.2, repeats: true)
        case .dragged: return .init(frames: ["drag_0"], frameDuration: 0.2, repeats: true)
        case .landing: return .init(frames: ["idle_0"], frameDuration: 0.2, repeats: false)
        case .eating: return .init(frames: ["eat_0"], frameDuration: 0.2, repeats: true)
        case .grooming, .stretching: return .init(frames: ["groom_0"], frameDuration: 0.2, repeats: true)
        case .sleeping: return .init(frames: ["sleep_0", "sleep_0", "sleep_1", "sleep_0"], frameDuration: 0.65, repeats: true)
        case .watching: return .init(frames: ["idle_0"], frameDuration: 0.2, repeats: true)
        case .playing: return .init(frames: ["walk_2", "walk_3", "walk_0", "walk_3"], frameDuration: 0.12, repeats: true)
        case .singing: return .init(frames: ["idle_0", "pet_0", "idle_1", "pet_0"], frameDuration: 0.28, repeats: true)
        }
    }

    private static func blueWhiteSpec(_ action: PetAction) -> PetAnimationSpec {
        switch action {
        case .idle: return .init(frames: names("idle", 8), frameDuration: 0.11, repeats: true)
        case .walking: return .init(frames: names("walk", 8), frameDuration: 0.085, repeats: true)
        case .petted, .seekingAttention: return .init(frames: names("petted", 6), frameDuration: 0.12, repeats: true)
        case .dragged: return .init(frames: names("drag", 3), frameDuration: 0.12, repeats: true)
        case .landing: return .init(frames: names("land", 5), frameDuration: 0.09, repeats: false)
        case .eating: return .init(frames: names("eat", 7), frameDuration: 0.13, repeats: true)
        case .grooming: return .init(frames: names("groom", 8), frameDuration: 0.13, repeats: true)
        case .sleeping: return .init(frames: names("sleep", 6), frameDuration: 0.36, repeats: true)
        case .watching: return .init(frames: names("watching", 4), frameDuration: 0.26, repeats: true)
        case .playing: return .init(frames: names("playing", 8), frameDuration: 0.085, repeats: true)
        case .stretching: return .init(frames: names("stretch", 6), frameDuration: 0.12, repeats: true)
        case .singing: return .init(frames: names("sing", 8), frameDuration: 0.105, repeats: true)
        }
    }

    private static func names(_ prefix: String, _ count: Int) -> [String] {
        (0..<count).map { "\(prefix)_\($0)" }
    }
}

enum TextureLibrary {
    private static let atlases: [PetSkin: SKTextureAtlas] = [
        .xiaoqiang: SKTextureAtlas(named: PetSkin.xiaoqiang.atlasName),
        .blueWhiteFemale: SKTextureAtlas(named: PetSkin.blueWhiteFemale.atlasName)
    ]

    static func preload() {
        SKTextureAtlas.preloadTextureAtlases(Array(atlases.values)) { }
    }

    static func textures(skin: PetSkin, names: [String]) -> [SKTexture] {
        guard let atlas = atlases[skin] else { return [] }
        return names.map {
            let texture = atlas.textureNamed($0)
            texture.filteringMode = .linear
            return texture
        }
    }
}

