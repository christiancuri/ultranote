@testable import AgentKit
import Foundation
import Testing

/// See ``Vectors``.
@Suite("Shared vectors")
struct VectorTests {
    static func line(_ item: JSONValue) -> Data { Data((item["line"]?.stringValue ?? "").utf8) }

    static func lines(_ item: JSONValue) -> [Data] {
        (item["lines"]?.arrayValue ?? []).compactMap(\.stringValue).map { Data($0.utf8) }
    }

    static func effort(_ item: JSONValue) -> AskEffort? { item["effort"]?.stringValue.map(AskEffort.init(rawValue:)) }

    @Test func claudeWire() throws {
        try Vectors.check("claude-wire", [
            "messages": { ClaudeParser.parse(Self.line($0)).vector },
            "models": { item in
                guard case .controlResponse(_, _, let response?, _) = ClaudeParser.parse(Self.line(item)) else { return .null }
                return .array(ClaudeParser.models(fromInitialize: response).map(\.vector))
            },
            "errors": { item in
                var code: String?
                var limit: ClaudeRateLimit?
                for line in Self.lines(item) {
                    switch ClaudeParser.parse(line) {
                    case .assistantError(let value, _): code = value
                    case .rateLimit(let value): limit = value
                    case .result(let result): return ClaudeParser.error(for: result, assistantError: code, rateLimit: limit).vector
                    default: break
                    }
                }
                return .null
            },
            "arguments": { item in
                .array(ClaudeWire.arguments(model: item["model"]?.stringValue ?? "", effort: Self.effort(item), systemPrompt: "PROMPT").map(JSONValue.string))
            },
            "requests": { item in
                let text = item["value"]?.stringValue ?? ""
                return switch item["name"]?.stringValue {
                case "userTurn": ClaudeWire.userTurn(text: text)
                case "initialize": ClaudeWire.initialize(id: "un-1")
                case "interrupt": ClaudeWire.interrupt(id: "un-1")
                case "setModel": ClaudeWire.setModel(id: "un-1", model: text)
                case "setEffort": ClaudeWire.setEffort(id: "un-1", effort: AskEffort(rawValue: text))
                default: .null
                }
            },
        ])
    }

    @Test func codexWire() throws {
        try Vectors.check("codex-wire", [
            "messages": { CodexParser.parse(Self.line($0)).vector },
            "models": { item in
                guard case .response(_, let result?, _) = CodexParser.parse(Self.line(item)) else { return .null }
                let (models, cursor) = CodexParser.models(fromList: result)
                return .members(["models": .array(models.map(\.vector)), "nextCursor": cursor.map(JSONValue.string)])
            },
            "errors": { item in
                var limits: CodexRateLimits?
                for line in Self.lines(item) {
                    switch CodexParser.parse(line) {
                    case .rateLimits(let value): limits = value
                    case .turnCompleted(_, _, _, let error): return CodexParser.askError(for: error, rateLimits: limits).vector
                    default: break
                    }
                }
                return .null
            },
            "arguments": { item in
                .array(CodexWire.arguments(mcpServers: (item["mcpServers"]?.arrayValue ?? []).compactMap(\.stringValue)).map(JSONValue.string))
            },
            "requests": { item in
                let text = item["value"]?.stringValue ?? ""
                let configuration = AskConfiguration(model: "m", effort: Self.effort(item), fast: item["fast"]?.boolValue ?? false)
                return switch item["request"]?.stringValue {
                case "initialize": CodexWire.initialize(id: 1, version: text)
                case "initialized": CodexWire.initialized
                case "threadStart": CodexWire.threadStart(id: 1, model: "m", effort: configuration.effort, cwd: text, baseInstructions: "BASE")
                case "turnStart": CodexWire.turnStart(id: 1, threadID: "t", text: text, configuration: configuration)
                case "turnInterrupt": CodexWire.turnInterrupt(id: 1, threadID: "t", turnID: "u")
                case "threadUnsubscribe": CodexWire.threadUnsubscribe(id: 1, threadID: "t")
                case "modelList": CodexWire.modelList(id: 1, cursor: item["value"]?.stringValue)
                case "decline": CodexWire.declineServerRequest(id: .string(text))
                default: .null
                }
            },
            "configs": { .array(CodexConfig.mcpServerNames(inTOML: $0["toml"]?.stringValue ?? "").map(JSONValue.string)) },
        ])
    }

    @Test func prompts() throws {
        try Vectors.check("prompts", [
            "system": { _ in .string(SystemPrompt.text) },
            "cases": { item in
                let prompt = NotePrompt(
                    instruction: item["instruction"]?.stringValue ?? "",
                    action: item["action"]?.stringValue.flatMap(NoteAction.init(rawValue:)),
                    language: item["language"]?.stringValue,
                    selection: item["selection"]?.stringValue,
                    note: item["note"]?.stringValue,
                    followUp: item["followUp"]?.boolValue ?? false
                )
                return .string(prompt.text)
            },
        ])
    }

    @Test func answerCleanup() throws {
        try Vectors.check("answer-cleanup", ["cases": { .string(AnswerCleanup.clean($0["input"]?.stringValue ?? "")) }])
    }

    /// `expected` is the settings written back, or null when the document can't be read at all.
    @Test func settings() throws {
        try Vectors.check("settings", ["cases": { item in
            let data = Data((item["json"]?.stringValue ?? "").utf8)
            guard let settings = try? JSONDecoder().decode(AISettings.self, from: data),
                  let encoded = try? JSONEncoder().encode(settings) else { return .null }
            return JSONValue.parse(encoded) ?? .null
        }])
    }
}
