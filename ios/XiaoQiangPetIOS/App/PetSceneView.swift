import SpriteKit
import SwiftUI

final class PetScene: SKScene {
    private let pet = SKSpriteNode()
    private var currentSkin: PetSkin?
    private var currentAction: PetAction?

    override init(size: CGSize) {
        super.init(size: size)
        scaleMode = .resizeFill
        backgroundColor = .clear
        pet.size = CGSize(width: 238, height: 238)
        pet.anchorPoint = CGPoint(x: 0.5, y: 0.08)
        addChild(pet)
        positionPetAtRest()
    }

    required init?(coder: NSCoder) { nil }

    override func didChangeSize(_ oldSize: CGSize) {
        super.didChangeSize(oldSize)
        if currentAction != .dragged { positionPetAtRest() }
    }

    func show(skin: PetSkin, action: PetAction) {
        guard skin != currentSkin || action != currentAction else { return }
        currentSkin = skin
        currentAction = action
        pet.removeAction(forKey: "frames")
        pet.removeAction(forKey: "wander")

        let spec = AnimationCatalog.spec(skin: skin, action: action)
        let textures = TextureLibrary.textures(skin: skin, names: spec.frames)
        guard let first = textures.first else { return }
        pet.texture = first
        if textures.count > 1 {
            let animation = SKAction.animate(with: textures, timePerFrame: spec.frameDuration, resize: false, restore: false)
            pet.run(spec.repeats ? .repeatForever(animation) : animation, withKey: "frames")
        }

        if action == .walking { startWander() }
        if action != .dragged { positionPetAtRest() }
    }

    func containsPet(_ viewPoint: CGPoint, in view: SKView) -> Bool {
        pet.contains(convertPoint(fromView: viewPoint))
    }

    func movePet(to viewPoint: CGPoint, in view: SKView) {
        let point = convertPoint(fromView: viewPoint)
        pet.position.x = point.x.clamped(to: 54...max(54, size.width - 54))
        pet.position.y = point.y.clamped(to: 20...max(20, size.height - 120))
    }

    private func positionPetAtRest() {
        pet.position = CGPoint(x: size.width / 2, y: 18)
    }

    private func startWander() {
        let left = max(86, size.width * 0.22)
        let right = min(size.width - 86, size.width * 0.78)
        guard right > left else { return }
        let sequence = SKAction.sequence([
            .run { [weak pet] in pet?.xScale = -abs(pet?.xScale ?? 1) },
            .moveTo(x: left, duration: 2.5),
            .run { [weak pet] in pet?.xScale = abs(pet?.xScale ?? 1) },
            .moveTo(x: right, duration: 2.5)
        ])
        sequence.timingMode = .easeInEaseOut
        pet.run(.repeatForever(sequence), withKey: "wander")
    }
}

struct PetSceneView: UIViewRepresentable {
    @ObservedObject var store: PetStore

    func makeCoordinator() -> Coordinator { Coordinator(store: store) }

    func makeUIView(context: Context) -> SKView {
        let view = SKView()
        view.backgroundColor = .clear
        view.isOpaque = false
        view.ignoresSiblingOrder = true
        view.preferredFramesPerSecond = 60

        let scene = PetScene(size: CGSize(width: 390, height: 330))
        view.presentScene(scene)
        context.coordinator.scene = scene

        let tap = UITapGestureRecognizer(target: context.coordinator, action: #selector(Coordinator.didTap(_:)))
        let pan = UIPanGestureRecognizer(target: context.coordinator, action: #selector(Coordinator.didPan(_:)))
        view.addGestureRecognizer(tap)
        view.addGestureRecognizer(pan)
        return view
    }

    func updateUIView(_ view: SKView, context: Context) {
        context.coordinator.scene?.show(skin: store.data.preferences.skin, action: store.action)
    }

    @MainActor
    final class Coordinator: NSObject {
        let store: PetStore
        weak var scene: PetScene?
        private var draggingPet = false

        init(store: PetStore) { self.store = store }

        @objc func didTap(_ gesture: UITapGestureRecognizer) {
            guard let view = gesture.view as? SKView,
                  scene?.containsPet(gesture.location(in: view), in: view) == true else { return }
            store.pet()
        }

        @objc func didPan(_ gesture: UIPanGestureRecognizer) {
            guard let view = gesture.view as? SKView, let scene else { return }
            let point = gesture.location(in: view)
            switch gesture.state {
            case .began:
                draggingPet = scene.containsPet(point, in: view)
                if draggingPet { store.beginDrag() }
            case .changed:
                if draggingPet { scene.movePet(to: point, in: view) }
            case .ended, .cancelled, .failed:
                if draggingPet { store.endDrag() }
                draggingPet = false
            default:
                break
            }
        }
    }
}

