import Foundation

/// YAML front matter at the very start of a note:
///
///     ---
///     tags: [work, ideas]
///     author: me
///     ---
///     # Title
///
/// Only `tags` is understood (a flow list `[a, b]`, a block list of `- a` lines, or a single
/// scalar `a, b`). Every other line is kept verbatim. ``split(_:)`` cuts the text without
/// changing a byte, so `header + body` is always the original text.
///
/// Lenient: an opening `---` without a closing line, or a block whose lines do not look like
/// YAML keys (a Markdown thematic break followed by prose, say), is not front matter: the whole
/// text is the body. A malformed `tags` value reads as no tags and is left as it is until the
/// tags are set.
public enum FrontMatter {
    static let delimiter = "---"
    static let tagsKey = "tags"

    /// The raw front matter block (delimiters and the closing line's newline included, `""`
    /// when there is none) and the rest of the text.
    public static func split(_ markdown: String) -> (header: String, body: String) {
        guard markdown.hasPrefix(delimiter) else { return ("", markdown) }
        let lines = markdown.split(separator: "\n", omittingEmptySubsequences: false)
        guard lines.count > 1, trimmed(lines[0]) == delimiter else { return ("", markdown) }
        for index in 1..<lines.count {
            let line = trimmed(lines[index])
            guard line == delimiter || line == "..." else { continue }
            guard lines[1..<index].allSatisfy(isYAMLLine) else { return ("", markdown) }
            // The header runs through this line and its newline, when there is one.
            let end = lines[index].endIndex
            let headerEnd = end < markdown.endIndex ? markdown.index(after: end) : end
            return (String(markdown[..<headerEnd]), String(markdown[headerEnd...]))
        }
        return ("", markdown)
    }

    /// The tags in `markdown`'s front matter, cleaned (see ``normalized(_:)``).
    public static func tags(in markdown: String) -> [String] {
        let lines = innerLines(of: split(markdown).header)
        guard let start = lines.firstIndex(where: isTagsKey) else { return [] }
        let value = valueAfterColon(lines[start])
        if value.isEmpty {
            let items = lines[(start + 1)...].prefix(while: isContinuation).compactMap { line -> String? in
                let text = line.trimmingCharacters(in: .whitespaces)
                guard text.hasPrefix("-") else { return nil }
                return String(text.dropFirst())
            }
            return normalized(items.map(unquote))
        }
        if value.hasPrefix("[") {
            guard value.hasSuffix("]") else { return [] }
            return normalized(splitFlow(String(value.dropFirst().dropLast())).map(unquote))
        }
        return normalized(splitFlow(value).map(unquote))
    }

    /// `markdown` with its tags replaced by `tags`. The other keys stay verbatim; the block is
    /// added when there was none and removed when nothing else is left in it.
    public static func settingTags(_ tags: [String], in markdown: String) -> String {
        let (header, body) = split(markdown)
        let tags = normalized(tags)
        var lines = innerLines(of: header)
        var insertAt = lines.count
        if let start = lines.firstIndex(where: isTagsKey) {
            let end = lines[(start + 1)...].firstIndex { !isContinuation($0) } ?? lines.count
            lines.removeSubrange(start..<end)
            insertAt = start
        }
        if !tags.isEmpty {
            lines.insert("\(tagsKey): [\(tags.map(quoteIfNeeded).joined(separator: ", "))]", at: insertAt)
        }
        guard lines.contains(where: { !$0.trimmingCharacters(in: .whitespaces).isEmpty }) else { return body }
        return ([delimiter] + lines + [delimiter]).joined(separator: "\n") + "\n" + body
    }

    /// Trimmed, without a leading `#`, empty ones dropped, duplicates (ignoring case) dropped,
    /// first spelling kept.
    public static func normalized(_ tags: [String]) -> [String] {
        var seen = Set<String>()
        return tags.compactMap { tag in
            var text = tag.trimmingCharacters(in: .whitespacesAndNewlines)
            while text.hasPrefix("#") { text.removeFirst() }
            text = text.trimmingCharacters(in: .whitespaces)
            guard !text.isEmpty, seen.insert(text.lowercased()).inserted else { return nil }
            return text
        }
    }

    // MARK: - Lines

    private static func trimmed(_ line: Substring) -> String {
        line.trimmingCharacters(in: .whitespaces.union(["\r"]))
    }

    /// The lines between the delimiters, without `\r`.
    private static func innerLines(of header: String) -> [String] {
        guard !header.isEmpty else { return [] }
        var lines = header.split(separator: "\n", omittingEmptySubsequences: false)
            .map { $0.hasSuffix("\r") ? String($0.dropLast()) : String($0) }
        if lines.last == "" { lines.removeLast() }
        return Array(lines.dropFirst().dropLast())
    }

    /// Blank, comment, indented or list lines, or `key:` lines.
    private static func isYAMLLine(_ line: Substring) -> Bool {
        let text = trimmed(line)
        if text.isEmpty || text.hasPrefix("#") || text.hasPrefix("- ") || text == "-" { return true }
        if line.first == " " || line.first == "\t" { return true }
        return line.wholeMatch(of: /[A-Za-z0-9_][A-Za-z0-9_ .\-]*:(\s.*)?\r?/) != nil
    }

    private static func isTagsKey(_ line: String) -> Bool {
        line.wholeMatch(of: /tags\s*:.*/) != nil
    }

    /// Lines that belong to the key above them: indented or `- item` lines.
    private static func isContinuation(_ line: String) -> Bool {
        line.first == " " || line.first == "\t" || line.hasPrefix("-")
    }

    private static func valueAfterColon(_ line: String) -> String {
        guard let colon = line.firstIndex(of: ":") else { return "" }
        var value = String(line[line.index(after: colon)...])
        // A trailing comment (` # …`) is not part of the value.
        if let comment = value.range(of: " #") { value = String(value[..<comment.lowerBound]) }
        return value.trimmingCharacters(in: .whitespaces)
    }

    /// Splits on commas outside quotes.
    private static func splitFlow(_ text: String) -> [String] {
        var items: [String] = []
        var current = ""
        var quote: Character?
        for character in text {
            if let open = quote {
                if character == open { quote = nil }
                current.append(character)
            } else if character == "\"" || character == "'" {
                quote = character
                current.append(character)
            } else if character == "," {
                items.append(current)
                current = ""
            } else {
                current.append(character)
            }
        }
        items.append(current)
        return items
    }

    private static func unquote(_ item: String) -> String {
        let text = item.trimmingCharacters(in: .whitespaces)
        guard text.count >= 2, let first = text.first, first == "\"" || first == "'", text.last == first else { return text }
        let inner = String(text.dropFirst().dropLast())
        return first == "\"" ? inner.replacingOccurrences(of: "\\\"", with: "\"").replacingOccurrences(of: "\\\\", with: "\\")
            : inner.replacingOccurrences(of: "''", with: "'")
    }

    private static func quoteIfNeeded(_ tag: String) -> String {
        let special = CharacterSet(charactersIn: ",[]{}:#\"'&*!|>%@`")
        guard tag.unicodeScalars.contains(where: special.contains) else { return tag }
        return "\"" + tag.replacingOccurrences(of: "\\", with: "\\\\").replacingOccurrences(of: "\"", with: "\\\"") + "\""
    }
}
