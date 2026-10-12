import SwiftUI

struct ContentView: View {
    var body: some View {
        TabView {
            PetRoomView()
                .tabItem { Label("小强", systemImage: "pawprint.fill") }
            ChatView()
                .tabItem { Label("对话", systemImage: "bubble.left.and.bubble.right.fill") }
            SettingsView()
                .tabItem { Label("我的", systemImage: "slider.horizontal.3") }
        }
        .tint(Color(red: 0.89, green: 0.31, blue: 0.28))
    }
}

private struct PetRoomView: View {
    @EnvironmentObject private var store: PetStore

    var body: some View {
        VStack(spacing: 0) {
            HStack(alignment: .center) {
                VStack(alignment: .leading, spacing: 3) {
                    Text(store.data.profile.name)
                        .font(.title2.bold())
                    Text("陪伴第 \(store.data.vitals.companionDays) 天")
                        .font(.caption)
                        .foregroundStyle(.secondary)
                }
                Spacer()
                SkinButton(store: store)
            }
            .padding(.horizontal, 20)
            .padding(.top, 10)

            HStack(spacing: 16) {
                VitalView(title: "心情", value: store.data.vitals.mood, color: .pink)
                VitalView(title: "饥饿", value: store.data.vitals.hunger, color: .orange)
                VitalView(title: "精力", value: store.data.vitals.energy, color: .teal)
            }
            .padding(.horizontal, 20)
            .padding(.vertical, 12)

            ZStack(alignment: .bottom) {
                Color(red: 0.91, green: 0.96, blue: 0.95)
                Rectangle()
                    .fill(Color(red: 0.82, green: 0.89, blue: 0.86))
                    .frame(height: 42)
                PetSceneView(store: store)
                Text(store.bubble)
                    .font(.callout)
                    .multilineTextAlignment(.center)
                    .padding(.horizontal, 14)
                    .padding(.vertical, 9)
                    .background(.regularMaterial, in: RoundedRectangle(cornerRadius: 8))
                    .padding(.bottom, 260)
                    .padding(.horizontal, 36)
            }
            .clipShape(RoundedRectangle(cornerRadius: 8))
            .padding(.horizontal, 12)
            .frame(maxHeight: .infinity)

            HStack(spacing: 6) {
                ActionButton(title: "摸头", icon: "hand.tap.fill", color: .pink, action: store.pet)
                ActionButton(title: "喂食", icon: "fork.knife", color: .orange, action: store.feed)
                ActionButton(title: "呼唤", icon: "bell.fill", color: .teal, action: store.call)
                if store.action == .sleeping {
                    ActionButton(title: "叫醒", icon: "sun.max.fill", color: .yellow, action: store.wake)
                } else {
                    ActionButton(title: "睡觉", icon: "moon.zzz.fill", color: .indigo, action: store.sleep)
                }
                ActionButton(title: "唱歌", icon: "music.note", color: .purple, action: store.sing)
            }
            .padding(.horizontal, 10)
            .padding(.vertical, 12)
        }
        .background(Color(uiColor: .systemBackground))
    }
}

private struct VitalView: View {
    let title: String
    let value: Double
    let color: Color

    var body: some View {
        VStack(alignment: .leading, spacing: 5) {
            HStack {
                Text(title).font(.caption)
                Spacer()
                Text("\(Int(value.rounded()))").font(.caption.monospacedDigit())
            }
            ProgressView(value: value, total: 100).tint(color)
        }
        .frame(maxWidth: .infinity)
    }
}

private struct ActionButton: View {
    let title: String
    let icon: String
    let color: Color
    let action: () -> Void

    var body: some View {
        Button(action: action) {
            VStack(spacing: 5) {
                Image(systemName: icon).font(.title3)
                Text(title).font(.caption2)
            }
            .frame(maxWidth: .infinity, minHeight: 48)
        }
        .buttonStyle(.borderless)
        .foregroundStyle(color)
        .accessibilityLabel(title)
    }
}

private struct SkinButton: View {
    @ObservedObject var store: PetStore

    var body: some View {
        Menu {
            ForEach(PetSkin.allCases) { skin in
                Button {
                    store.updateProfile { $0.preferences.skin = skin }
                } label: {
                    Label(skin.displayName, systemImage: store.data.preferences.skin == skin ? "checkmark" : "pawprint")
                }
            }
        } label: {
            Image(systemName: "paintpalette.fill")
                .font(.title3)
                .frame(width: 44, height: 44)
        }
        .accessibilityLabel("切换皮肤")
    }
}
