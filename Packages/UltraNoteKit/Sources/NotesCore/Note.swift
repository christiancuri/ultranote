import Foundation

/// One note: a Markdown file in the notes folder or one of its subfolders.
///
/// The identity is the path relative to the notes folder (`Work/Plan.md`; a note at the top
/// level is its bare file name, `Plan.md`). It changes when the title changes and the store
/// renames the file, or when the note moves, so callers that keep a note open follow the id
/// that ``NoteStore`` returns.
public struct Note: Identifiable, Hashable, Sendable {
    /// The relative path, extension included.
    public let id: String
    public let url: URL
    /// The relative folder holding the note, `""` at the top level.
    public let folder: String
    public let title: String
    /// A short plain-text preview of the text after the title.
    public let snippet: String
    public let modified: Date
    /// The whole file, front matter included.
    public let markdown: String
    /// The Markdown without its front matter: what the editor shows and ``NoteStore/save(_:markdown:)`` takes.
    public let body: String
    /// The tags in the front matter.
    public let tags: [String]
    /// Whether a folder with the same name sits next to the file (`Project.md` + `Project/`):
    /// the note is a parent and that folder holds its children.
    public let isParent: Bool

    /// A note at the top level (the id is the file name).
    public init(url: URL, markdown: String, modified: Date) {
        self.init(id: url.lastPathComponent, url: url, markdown: markdown, modified: modified)
    }

    public init(id: String, url: URL, markdown: String, modified: Date, isParent: Bool = false) {
        self.id = id
        self.url = url
        self.markdown = markdown
        self.modified = modified
        self.isParent = isParent
        folder = NotePath.parent(of: id)
        body = FrontMatter.split(markdown).body
        tags = FrontMatter.tags(in: markdown)
        title = NoteText.title(of: body)
        snippet = NoteText.snippet(of: body)
    }

    /// The file name, extension included.
    public var fileName: String { NotePath.name(of: id) }

    /// The relative path of the folder that holds (or would hold) this note's children:
    /// the id without `.md`.
    public var childrenFolder: String { NotePath.stem(of: id) }
}

/// Relative paths inside the notes folder, `/`-separated.
public enum NotePath {
    /// The folder part of `path`, `""` at the top level.
    public static func parent(of path: String) -> String {
        guard let slash = path.lastIndex(of: "/") else { return "" }
        return String(path[..<slash])
    }

    /// The last component.
    public static func name(of path: String) -> String {
        guard let slash = path.lastIndex(of: "/") else { return path }
        return String(path[path.index(after: slash)...])
    }

    /// `path` without a trailing `.md`.
    public static func stem(of path: String) -> String {
        let suffix = "." + NoteFileName.fileExtension
        return path.lowercased().hasSuffix(suffix) ? String(path.dropLast(suffix.count)) : path
    }

    /// `folder/name`, or `name` when `folder` is the top level.
    public static func join(_ folder: String, _ name: String) -> String {
        folder.isEmpty ? name : folder + "/" + name
    }

    /// Whether `path` is `ancestor` or inside it.
    public static func isSameOrInside(_ path: String, _ ancestor: String) -> Bool {
        ancestor.isEmpty || path.lowercased() == ancestor.lowercased() || path.lowercased().hasPrefix(ancestor.lowercased() + "/")
    }
}

/// Title and snippet derivation from Markdown.
public enum NoteText {
    public static let untitled = "Untitled"
    static let snippetLength = 140

    /// The first non-empty line, without its heading, list or quote marker and without inline
    /// Markdown. A note normally starts with its heading, which this picks up. Fence lines
    /// (```` ``` ````) are skipped. `Untitled` when there is no text.
    public static func title(of markdown: String) -> String {
        textLines(of: markdown).first ?? untitled
    }

    /// The text lines after the title, joined by spaces and cut to ~140 characters.
    public static func snippet(of markdown: String) -> String {
        let joined = textLines(of: markdown).dropFirst().joined(separator: " ")
        guard joined.count > snippetLength else { return joined }
        return String(joined.prefix(snippetLength)).trimmingCharacters(in: .whitespaces) + "…"
    }

    /// Non-empty lines, cleaned up, in order.
    static func textLines(of markdown: String) -> [String] {
        markdown.split(whereSeparator: \.isNewline).compactMap { line in
            let cleaned = clean(String(line))
            return cleaned.isEmpty ? nil : cleaned
        }
    }

    /// Strips block markers (`#`, `-`, `1.`, `>`, `- [ ]`, fences, table rules) and inline
    /// markup (emphasis, code, links, images) from one line.
    static func clean(_ line: String) -> String {
        var text = line.trimmingCharacters(in: .whitespaces)
        if text.hasPrefix("```") || text.hasPrefix("~~~") { return "" }
        for pattern in blockPatterns {
            text = text.replacingOccurrences(of: pattern, with: "", options: .regularExpression)
        }
        // Images first (`![alt](src)` → `alt`), then links (`[text](url)` → `text`).
        text = text.replacingOccurrences(of: #"!?\[([^\]]*)\]\([^)]*\)"#, with: "$1", options: .regularExpression)
        for marker in ["**", "__", "~~", "`"] {
            text = text.replacingOccurrences(of: marker, with: "")
        }
        if text.hasPrefix("|") {
            // Table rows: cells separated by spaces; the `---` rule becomes empty.
            text = text.split(separator: "|").map { $0.trimmingCharacters(in: .whitespaces) }
                .filter { !$0.isEmpty && $0.contains(where: { $0 != "-" && $0 != ":" }) }
                .joined(separator: " ")
        }
        if text.allSatisfy({ $0 == "-" || $0 == "*" || $0 == "_" || $0 == " " }) { return "" }
        return text.trimmingCharacters(in: .whitespaces)
    }

    private static let blockPatterns = [
        #"^(>\s*)+"#,
        #"^#{1,6}(\s+|$)"#,
        #"\s+#+\s*$"#,
        #"^([-*+]|\d+[.)])\s+"#,
        #"^\[[ xX]\]\s*"#,
    ]
}
