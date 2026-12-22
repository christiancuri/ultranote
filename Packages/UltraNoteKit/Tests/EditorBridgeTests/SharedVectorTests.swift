import EditorBridge
import Foundation
import Testing

/// Cases of `shared/vectors/bridge`, read by the Windows app's tests too: a behavior changed on
/// one side only fails on the other.
@Suite("Shared bridge vectors")
struct SharedVectorTests {
    /// The files are read from the repository: they live outside the package, so they cannot be
    /// a resource of this target.
    private static func load<T: Decodable>(_ name: String, as type: T.Type) throws -> T {
        let repository = (0..<5).reduce(URL(filePath: #filePath)) { url, _ in url.deletingLastPathComponent() }
        return try JSONDecoder().decode(type, from: Data(contentsOf: repository.appending(path: "shared/vectors/bridge/\(name).json")))
    }

    // MARK: - Messages

    private struct Messages: Decodable {
        struct Case: Decodable {
            let name: String
            let json: String
            let decoded: JSONValue?
            let error: String?
            let detail: String?
        }

        let cases: [Case]
    }

    @Test("messages decode the same on both systems")
    func messages() throws {
        for item in try Self.load("messages", as: Messages.self).cases {
            do {
                let message = try BridgeCodec.decode(item.json)
                let encoded = try JSONDecoder().decode(JSONValue.self, from: Data(BridgeCodec.encode(message).utf8))
                #expect(encoded == item.decoded, "\(item.name)")
            } catch let error as BridgeCodecError {
                let (kind, detail) = switch error {
                case .malformed(let detail): ("malformed", detail)
                case .unsupportedVersion(let version): ("unsupportedVersion", String(version))
                case .unknownType(let type): ("unknownType", type)
                }
                #expect(kind == item.error, "\(item.name)")
                if let expected = item.detail { #expect(detail == expected, "\(item.name)") }
            }
        }
    }

    // MARK: - Calls

    private struct Calls: Decodable {
        struct Case: Decodable {
            let function: String
            let with: JSONValue?
            let argument: JSONValue?
            let returnsValue: Bool
        }

        let cases: [Case]
    }

    @Test("calls carry the same arguments on both systems")
    func calls() throws {
        for item in try Self.load("calls", as: Calls.self).cases {
            let call = try #require(Self.call(item.function, item.with ?? .null), "\(item.function)")
            #expect(call.function == item.function)
            #expect(call.argument == item.argument, "\(item.function)")
            #expect(call.returnsValue == item.returnsValue, "\(item.function)")
        }
    }

    private static func call(_ function: String, _ input: JSONValue) -> EditorCall? {
        func text(_ key: String) -> String { input[key]?.stringValue ?? "" }
        switch function {
        case "setNote": return .setNote(noteId: text("noteId"), markdown: text("markdown"))
        case "getMarkdown": return input["hold"] == .bool(true) ? .getMarkdownAndHold : .getMarkdown
        case "releaseHold": return .releaseHold
        case "getText": return .getText
        case "debugInfo": return .debugInfo
        case "runCommand": return .runCommand(EditorCommand(rawValue: text("name")))
        case "setAppearance":
            guard let theme = EditorTheme(rawValue: text("theme")) else { return nil }
            return .setAppearance(EditorAppearance(
                theme: theme, accent: input["accent"]?.stringValue, fontSize: input["fontSize"]?.doubleValue, locale: input["locale"]?.stringValue
            ))
        case "renderExport": return .renderExport(markdown: text("markdown"))
        case "insertImage":
            let point = input["x"]?.doubleValue.flatMap { x in input["y"]?.doubleValue.map { CGPoint(x: x, y: $0) } }
            return .insertImage(path: text("path"), at: point)
        case "aiEvent":
            guard let type = AIEventType(rawValue: text("type")) else { return nil }
            let error = input["error"].map {
                AIEventError(
                    code: $0["code"]?.stringValue ?? "", message: $0["message"]?.stringValue ?? "",
                    canOpenSettings: $0["canOpenSettings"]?.boolValue ?? false
                )
            }
            return .aiEvent(AIEvent(requestId: text("requestId"), type: type, text: input["text"]?.stringValue, error: error))
        case "setAIState": return .setAIState(AIState(enabled: input["enabled"]?.boolValue ?? true, providerName: text("providerName")))
        default: return nil
        }
    }

    // MARK: - Resources

    private struct Resources: Decodable {
        struct Resolved: Decodable {
            let url: String
            let root: String
            let path: String
        }

        struct Refused: Decodable {
            let url: String
            let error: String
            let withoutAttachments: Bool?
        }

        struct FileType: Decodable {
            let path: String
            let contentType: String
        }

        let resolved: [Resolved]
        let refused: [Refused]
        let types: [FileType]
    }

    @Test("URLs map to the same files on both systems")
    func resources() throws {
        let vectors = try Self.load("resources", as: Resources.self)
        let roots = [
            "editor": URL(filePath: "/bundle/editor", directoryHint: .isDirectory),
            "attachments": URL(filePath: "/notes/attachments", directoryHint: .isDirectory),
        ]
        let editor = try #require(roots["editor"])
        let resolver = EditorResourceResolver(editorRoot: editor, attachmentsRoot: roots["attachments"])
        for item in vectors.resolved {
            let resource = try resolver.resolve(#require(URL(string: item.url)))
            let root = try #require(roots[item.root])
            #expect(resource.fileURL.path(percentEncoded: false) == root.path(percentEncoded: false) + item.path, "\(item.url)")
        }
        for item in vectors.refused {
            // Foundation refuses a few of these outright.
            guard let url = URL(string: item.url) else { continue }
            let expected: EditorResourceError = switch item.error {
            case "unsupportedURL": .unsupportedURL
            case "forbidden": .forbidden
            default: .notFound
            }
            #expect(throws: expected, "\(item.url)") {
                try (item.withoutAttachments == true ? resolver.with(attachmentsRoot: nil) : resolver).resolve(url)
            }
        }
        for item in vectors.types {
            #expect(try resolver.resolve(#require(URL(string: "app://editor/\(item.path)"))).contentType == item.contentType, "\(item.path)")
        }
    }

    // MARK: - Navigation

    private struct Navigation: Decodable {
        struct Case: Decodable {
            let url: String?
            let link: Bool
            let decision: String
        }

        struct Link: Decodable {
            let url: String
            let opens: Bool
        }

        let navigations: [Case]
        let openLink: [Link]
    }

    @Test("navigations are decided the same on both systems")
    func navigation() throws {
        let vectors = try Self.load("navigation", as: Navigation.self)
        for item in vectors.navigations {
            let decision = switch NavigationPolicy.decide(url: item.url.flatMap { URL(string: $0) }, isLinkActivation: item.link) {
            case .allow: "allow"
            case .openExternally: "openExternally"
            case .cancel: "cancel"
            }
            #expect(decision == item.decision, "\(item.url ?? "no URL")")
        }
        for item in vectors.openLink {
            #expect((NavigationPolicy.externalURL(from: item.url) != nil) == item.opens, "\(item.url)")
        }
    }

    // MARK: - Preferences

    private struct Preferences: Decodable {
        struct Case: Decodable {
            let name: String
            let stored: [String: JSONValue]
            let read: JSONValue
        }

        struct Language: Decodable {
            let choice: String
            let preferred: [String]
            let shown: String
        }

        let preferences: [Case]
        let languages: [Language]
    }

    @Test("preferences and languages are read the same on both systems")
    func preferences() throws {
        let vectors = try Self.load("preferences", as: Preferences.self)
        for item in vectors.preferences {
            let suite = "ultranote-tests-\(UUID().uuidString)"
            let defaults = try #require(UserDefaults(suiteName: suite))
            defer { defaults.removePersistentDomain(forName: suite) }
            for (key, value) in item.stored { defaults.set(value.foundationObject, forKey: key) }
            let read = EditorPreferences(defaults: defaults)
            let expected = EditorPreferences(
                theme: try #require(EditorTheme(rawValue: item.read["theme"]?.stringValue ?? "")),
                fontSize: try #require(item.read["fontSize"]?.doubleValue),
                language: try #require(AppLanguage(rawValue: item.read["language"]?.stringValue ?? "")),
                trashRetentionDays: item.read["trashRetentionDays"]?.doubleValue.map { Int($0) }
            )
            #expect(read == expected, "\(item.name)")
        }
        for item in vectors.languages {
            let choice = try #require(AppLanguage(rawValue: item.choice))
            #expect(choice.resolved(preferredLanguages: item.preferred).rawValue == item.shown)
        }
    }
}
