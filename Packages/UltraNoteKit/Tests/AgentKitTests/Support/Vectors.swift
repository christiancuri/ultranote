@testable import AgentKit
import Foundation
import Testing

/// `shared/vectors/agents/*.json`: cases the Windows app's C# tests read too, so both engines stay
/// equal. The Swift behavior is the reference. After changing it on purpose, or adding a case
/// (inputs only), fill in the expected values with
///
///     ULTRANOTE_WRITE_VECTORS=1 swift test --filter AgentKitTests.VectorTests
enum Vectors {
    static let writing = ProcessInfo.processInfo.environment["ULTRANOTE_WRITE_VECTORS"] == "1"

    static func url(_ name: String) -> URL {
        var root = URL(fileURLWithPath: #filePath)
        for _ in 0..<6 { root.deleteLastPathComponent() }
        return root.appending(path: "shared/vectors/agents/\(name).json")
    }

    /// Recomputes `expected` of every case in each section and compares it with the file.
    static func check(_ name: String, _ sections: [String: (JSONValue) -> JSONValue]) throws {
        let data = try Data(contentsOf: url(name))
        guard case .object(var document)? = JSONValue.parse(data) else {
            Issue.record("\(name).json is not an object")
            return
        }
        for (section, compute) in sections {
            let cases = document[section]?.arrayValue ?? []
            #expect(!cases.isEmpty, "\(name).json has no \(section)")
            document[section] = .array(cases.map { item in
                guard case .object(var fields) = item else { return item }
                let actual = compute(item)
                if !writing {
                    #expect(fields["expected"] == actual, "\(name).json, \(section): \(fields["name"]?.stringValue ?? "?")")
                }
                fields["expected"] = actual
                return .object(fields)
            })
        }
        if writing { try write(.object(document), to: url(name)) }
    }

    private static func write(_ document: JSONValue, to url: URL) throws {
        let encoder = JSONEncoder()
        encoder.outputFormatting = [.sortedKeys, .withoutEscapingSlashes, .prettyPrinted]
        try (encoder.encode(document) + Data("\n".utf8)).write(to: url)
    }
}

// MARK: Neutral JSON forms of the parsed values

extension JSONValue {
    /// The members that are not `nil`.
    static func members(_ values: [String: JSONValue?]) -> JSONValue {
        .object(values.compactMapValues { $0 })
    }

    /// Unix time; whole seconds as an integer, which is how they read back.
    static func seconds(_ date: Date?) -> JSONValue? {
        guard let seconds = date?.timeIntervalSince1970 else { return nil }
        return Int(exactly: seconds).map(JSONValue.int) ?? .double(seconds)
    }
}

extension AskError {
    var vector: JSONValue {
        switch self {
        case .usageLimit(let resetsAt): .members(["code": .string(code), "resetsAt": .seconds(resetsAt)])
        case .other(let message): ["code": .string(code), "detail": .string(message)]
        default: ["code": .string(code)]
        }
    }
}

extension AskModel {
    var vector: JSONValue {
        .members([
            "id": .string(id), "displayName": .string(displayName), "description": description.map(JSONValue.string),
            "efforts": .array(efforts.map { .string($0.rawValue) }), "defaultEffort": defaultEffort.map { .string($0.rawValue) },
            "supportsFast": .bool(supportsFast), "isDefault": .bool(isDefault),
        ])
    }
}

extension ClaudeMessage {
    var vector: JSONValue {
        switch self {
        case .textDelta(let text): ["kind": "textDelta", "text": .string(text)]
        case .activity: ["kind": "activity"]
        case .toolResult: ["kind": "toolResult"]
        case .assistantError(let code, let status):
            .members(["kind": "assistantError", "code": .string(code), "status": status.map(JSONValue.int)])
        case .rateLimit(let limit):
            .members([
                "kind": "rateLimit", "status": .string(limit.status), "resetsAt": .seconds(limit.resetsAt),
                "usingOverage": .bool(limit.usingOverage), "blocksRequests": .bool(limit.blocksRequests),
            ])
        case .apiRetry(let attempt, let status):
            .members(["kind": "apiRetry", "attempt": attempt.map(JSONValue.int), "status": status.map(JSONValue.int)])
        case .result(let result):
            .members([
                "kind": "result", "isError": .bool(result.isError), "text": result.text.map(JSONValue.string),
                "terminalReason": result.terminalReason.map(JSONValue.string), "apiErrorStatus": result.apiErrorStatus.map(JSONValue.int),
                "wasAborted": .bool(result.wasAborted),
            ])
        case .controlResponse(let id, let success, let response, let error):
            .members([
                "kind": "controlResponse", "id": .string(id), "success": .bool(success), "response": response,
                "error": error.map(JSONValue.string),
            ])
        case .ignored: ["kind": "ignored"]
        }
    }
}

extension CodexTurnError {
    var vector: JSONValue { .members(["message": .string(message), "info": info.map(JSONValue.string)]) }
}

extension CodexMessage {
    var vector: JSONValue {
        func turn(_ kind: JSONValue, _ threadID: String?, _ turnID: String?, _ fields: [String: JSONValue?] = [:]) -> JSONValue {
            let ids: [String: JSONValue?] = ["kind": kind, "threadId": threadID.map(JSONValue.string), "turnId": turnID.map(JSONValue.string)]
            return .members(ids.merging(fields) { first, _ in first })
        }
        return switch self {
        case .response(let id, let result, let error):
            .members(["kind": "response", "id": .int(id), "result": result, "error": error.map(JSONValue.string)])
        case .serverRequest(let id, let method): ["kind": "serverRequest", "id": id, "method": .string(method)]
        case .agentDelta(let threadID, let turnID, let delta): turn("agentDelta", threadID, turnID, ["delta": .string(delta)])
        case .activity(let threadID, let turnID): turn("activity", threadID, turnID)
        case .agentMessage(let threadID, let turnID, let text): turn("agentMessage", threadID, turnID, ["text": .string(text)])
        case .turnCompleted(let threadID, let turnID, let status, let error):
            turn("turnCompleted", threadID, turnID, ["status": .string(status), "error": error?.vector])
        case .error(let threadID, let turnID, let error, let willRetry):
            turn("error", threadID, turnID, ["error": error.vector, "willRetry": .bool(willRetry)])
        case .rateLimits(let limits):
            .members(["kind": "rateLimits", "reached": .int(limits.reachedResets.count), "resetsAt": .seconds(limits.resetsAt)])
        case .ignored: ["kind": "ignored"]
        }
    }
}
