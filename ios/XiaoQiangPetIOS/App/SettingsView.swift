import SwiftUI

struct SettingsView: View {
    @EnvironmentObject private var store: PetStore
    @State private var apiKey = ""
    @State private var habits = ""
    @State private var hobbies = ""
    @State private var saveMessage = ""

    var body: some View {
        NavigationStack {
            Form {
                Section("小强档案") {
                    TextField("名字", text: $store.data.profile.name)
                    TextField("怎么称呼你", text: $store.data.profile.ownerNickname)
                    Picker("皮肤", selection: $store.data.preferences.skin) {
                        ForEach(PetSkin.allCases) { skin in
                            Text(skin.displayName).tag(skin)
                        }
                    }
                }

                Section("性格") {
                    CharacterSlider(title: "活泼", value: $store.data.profile.activity)
                    CharacterSlider(title: "黏人", value: $store.data.profile.attachment)
                    CharacterSlider(title: "好奇", value: $store.data.profile.curiosity)
                }

                Section("习惯和爱好") {
                    TextField("习惯，用逗号分隔", text: $habits)
                    TextField("爱好，用逗号分隔", text: $hobbies)
                }

                Section("陪伴设置") {
                    CharacterSlider(title: "主动频率", value: $store.data.preferences.behaviorFrequency)
                    Toggle("轻柔提醒", isOn: $store.data.preferences.gentleReminders)
                    Toggle("语音播报回复", isOn: $store.data.preferences.voiceRepliesEnabled)
                    Toggle("音效", isOn: $store.data.preferences.soundEnabled)
                }

                Section("DeepSeek") {
                    SecureField("API Key", text: $apiKey)
                        .textInputAutocapitalization(.never)
                        .autocorrectionDisabled()
                    Text("个人测试版密钥保存在本机 Keychain。商业发布应改用服务端代理。")
                        .font(.caption)
                        .foregroundStyle(.secondary)
                }

                Section {
                    Button("保存设置", action: save)
                        .frame(maxWidth: .infinity)
                    if !saveMessage.isEmpty {
                        Text(saveMessage).font(.caption).foregroundStyle(.secondary)
                    }
                }
            }
            .navigationTitle("我的小强")
            .onAppear {
                apiKey = KeychainStore.readAPIKey()
                habits = store.data.profile.habits.joined(separator: "，")
                hobbies = store.data.profile.hobbies.joined(separator: "，")
            }
        }
    }

    private func save() {
        do {
            try KeychainStore.saveAPIKey(apiKey)
            store.data.profile.habits = splitTags(habits)
            store.data.profile.hobbies = splitTags(hobbies)
            store.data.normalize()
            store.save()
            saveMessage = "已保存"
        } catch {
            saveMessage = error.localizedDescription
        }
    }

    private func splitTags(_ value: String) -> [String] {
        Array(value.split(whereSeparator: { ",，、;；".contains($0) }).map(String.init).prefix(6))
    }
}

private struct CharacterSlider: View {
    let title: String
    @Binding var value: Double

    var body: some View {
        VStack(alignment: .leading, spacing: 4) {
            HStack {
                Text(title)
                Spacer()
                Text("\(Int(value.rounded()))").foregroundStyle(.secondary).monospacedDigit()
            }
            Slider(value: $value, in: 0...100, step: 1)
        }
    }
}
