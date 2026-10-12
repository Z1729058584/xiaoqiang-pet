import Foundation

struct PetChatMessage: Identifiable, Codable, Equatable {
    let id: UUID
    let role: String
    var content: String

    init(id: UUID = UUID(), role: String, content: String) {
        self.id = id
        self.role = role
        self.content = content
    }
}

enum DeepSeekClient {
    private static let endpoint = URL(string: "https://api.deepseek.com/chat/completions")!

    static func reply(apiKey: String, profile: PetProfile, messages: [PetChatMessage]) async throws -> String {
        guard !apiKey.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty else {
            throw ChatError.missingAPIKey
        }

        var request = URLRequest(url: endpoint, timeoutInterval: 45)
        request.httpMethod = "POST"
        request.setValue("application/json", forHTTPHeaderField: "Content-Type")
        request.setValue("Bearer \(apiKey.trimmingCharacters(in: .whitespacesAndNewlines))", forHTTPHeaderField: "Authorization")
        request.httpBody = try JSONEncoder().encode(RequestBody(
            model: "deepseek-v4-flash",
            messages: [Message(role: "system", content: systemPrompt(profile))] + messages.suffix(12).map {
                Message(role: $0.role, content: $0.content)
            },
            stream: false,
            maxTokens: 600,
            temperature: 0.75,
            thinking: Thinking(type: "disabled")))

        let (data, response) = try await URLSession.shared.data(for: request)
        guard let http = response as? HTTPURLResponse else { throw ChatError.invalidResponse }
        guard (200..<300).contains(http.statusCode) else {
            let detail = (try? JSONDecoder().decode(ErrorEnvelope.self, from: data).error.message) ?? "请求失败"
            throw ChatError.server(status: http.statusCode, detail: detail)
        }
        guard let text = try JSONDecoder().decode(ResponseBody.self, from: data).choices.first?.message.content,
              !text.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty else {
            throw ChatError.invalidResponse
        }
        return text.trimmingCharacters(in: .whitespacesAndNewlines)
    }

    private static func systemPrompt(_ profile: PetProfile) -> String {
        let habits = profile.habits.isEmpty ? "未设置" : profile.habits.joined(separator: "、")
        let hobbies = profile.hobbies.isEmpty ? "未设置" : profile.hobbies.joined(separator: "、")
        return """
        你是英短蓝猫电子宠物“\(profile.name)”。外表严肃、内心柔软，偶尔有一点被迫营业的冷幽默。
        活泼度 \(Int(profile.activity))/100，黏人度 \(Int(profile.attachment))/100，好奇度 \(Int(profile.curiosity))/100；习惯：\(habits)；爱好：\(hobbies)。
        使用简体中文自然聊天，通常回复一到三句。不要声称访问了未读取的数据，也不要声称执行了实际没有发生的手机操作。事实不确定时明确说明，不要猜测。
        """
    }

    private struct RequestBody: Encodable {
        let model: String
        let messages: [Message]
        let stream: Bool
        let maxTokens: Int
        let temperature: Double
        let thinking: Thinking

        enum CodingKeys: String, CodingKey {
            case model, messages, stream, temperature, thinking
            case maxTokens = "max_tokens"
        }
    }

    private struct Message: Codable {
        let role: String
        let content: String
    }

    private struct Thinking: Encodable { let type: String }

    private struct ResponseBody: Decodable {
        let choices: [Choice]
        struct Choice: Decodable { let message: Message }
    }

    private struct ErrorEnvelope: Decodable {
        let error: ErrorDetail
        struct ErrorDetail: Decodable { let message: String }
    }
}

enum ChatError: LocalizedError {
    case missingAPIKey
    case invalidResponse
    case server(status: Int, detail: String)

    var errorDescription: String? {
        switch self {
        case .missingAPIKey: "请先在“我的”页面填写 DeepSeek API Key。"
        case .invalidResponse: "DeepSeek 返回的数据不完整，请重试。"
        case .server(let status, let detail): "DeepSeek 请求失败（\(status)）：\(detail)"
        }
    }
}

