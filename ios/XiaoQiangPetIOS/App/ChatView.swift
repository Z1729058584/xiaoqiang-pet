import SwiftUI

struct ChatView: View {
    @EnvironmentObject private var store: PetStore
    @StateObject private var speech = SpeechService()
    @State private var messages = [PetChatMessage(role: "assistant", content: "我在。你慢慢说。")]
    @State private var draft = ""
    @State private var isSending = false
    @FocusState private var inputFocused: Bool

    var body: some View {
        NavigationStack {
            VStack(spacing: 0) {
                ScrollViewReader { proxy in
                    ScrollView {
                        LazyVStack(spacing: 12) {
                            ForEach(messages) { message in
                                MessageRow(message: message)
                                    .id(message.id)
                            }
                            if isSending {
                                HStack {
                                    ProgressView()
                                    Text("小强正在认真想……").font(.caption).foregroundStyle(.secondary)
                                    Spacer()
                                }
                            }
                        }
                        .padding()
                    }
                    .onChange(of: messages.count) { _, _ in
                        if let id = messages.last?.id { withAnimation { proxy.scrollTo(id, anchor: .bottom) } }
                    }
                }

                if !speech.errorMessage.isEmpty {
                    Text(speech.errorMessage)
                        .font(.caption)
                        .foregroundStyle(.red)
                        .padding(.horizontal)
                        .padding(.top, 6)
                }

                HStack(alignment: .bottom, spacing: 8) {
                    Button {
                        toggleVoice()
                    } label: {
                        Image(systemName: speech.isListening ? "stop.fill" : "mic.fill")
                            .frame(width: 40, height: 40)
                    }
                    .buttonStyle(.bordered)
                    .tint(speech.isListening ? .red : .teal)
                    .accessibilityLabel(speech.isListening ? "停止录音" : "开始语音")

                    TextField("和小强说点什么", text: $draft, axis: .vertical)
                        .lineLimit(1...4)
                        .textFieldStyle(.roundedBorder)
                        .focused($inputFocused)
                        .onSubmit { send() }

                    Button(action: send) {
                        Image(systemName: "arrow.up.circle.fill")
                            .font(.title2)
                            .frame(width: 40, height: 40)
                    }
                    .disabled(draft.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty || isSending)
                    .accessibilityLabel("发送")
                }
                .padding()
                .background(.bar)
            }
            .navigationTitle("和\(store.data.profile.name)对话")
            .onChange(of: speech.transcript) { _, value in
                if speech.isListening { draft = value }
            }
            .onDisappear { speech.cancel() }
        }
    }

    private func toggleVoice() {
        if speech.isListening {
            speech.stop()
        } else {
            Task {
                await speech.start { finalText in
                    draft = finalText
                    send()
                }
            }
        }
    }

    private func send() {
        let text = draft.trimmingCharacters(in: .whitespacesAndNewlines)
        guard !text.isEmpty, !isSending else { return }
        draft = ""
        inputFocused = false
        messages.append(PetChatMessage(role: "user", content: text))
        isSending = true

        Task {
            do {
                let reply = try await DeepSeekClient.reply(
                    apiKey: KeychainStore.readAPIKey(),
                    profile: store.data.profile,
                    messages: messages)
                messages.append(PetChatMessage(role: "assistant", content: reply))
                if store.data.preferences.voiceRepliesEnabled { speech.speak(reply) }
            } catch {
                messages.append(PetChatMessage(role: "assistant", content: error.localizedDescription))
            }
            isSending = false
        }
    }
}

private struct MessageRow: View {
    let message: PetChatMessage

    var body: some View {
        HStack {
            if message.role == "user" { Spacer(minLength: 48) }
            Text(message.content)
                .font(.body)
                .padding(.horizontal, 13)
                .padding(.vertical, 10)
                .foregroundStyle(message.role == "user" ? .white : .primary)
                .background(
                    message.role == "user" ? Color(red: 0.89, green: 0.31, blue: 0.28) : Color(uiColor: .secondarySystemBackground),
                    in: RoundedRectangle(cornerRadius: 8))
            if message.role != "user" { Spacer(minLength: 48) }
        }
    }
}

