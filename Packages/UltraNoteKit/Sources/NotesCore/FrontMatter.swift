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
/// Lenient: an opening `---` without a closing line, or a block that does not look like YAML (a
/// Markdown divider), is not front matter: the whole text is the body and stays visible. The
/// first line after the opening `---`, comments aside, must be a `key:` line; the block can also
/// be empty. A malformed `tags` value reads as no tags and is left as it is until the
/// tags are set.
public enum FrontMatter {
    static let delimiter = "---"
    static let tagsKey = "tags"

    /// The raw front matter block (delimiters and the closing line's newline included, `""`
    /// when there is none) and the rest of the text.
    public static func split(_ markdown: String) -> (header: String, body: String) {
        guard markdown.hasPrefix(delimiter) else { return ("", markdown) }
        let lines = splitLines(markdown)
        guard lines.count > 1, trimmed(lines[0]) == delimiter else { return ("", markdown) }
        for index in 1..<lines.count {
            let line = trimmed(lines[index])
            guard line == delimiter || line == "..." else { continue }
            let inner = lines[1..<index]
            let startsWithKey = inner.first { !$0.hasPrefix("#") }.map(isKeyLine) ?? inner.isEmpty
            guard startsWithKey, inner.allSatisfy(isYAMLLine) else { return ("", markdown) }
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
        let newline = markdown.first(where: \.isNewline) == "\r\n" ? "\r\n" : "\n"
        func text() -> String { ([delimiter] + lines + [delimiter, body]).joined(separator: newline) }
        // Without the tags line, what is left can read as a divider and show up in the note.
        if tags.isEmpty, split(text()).header.isEmpty { lines.insert("\(tagsKey): []", at: insertAt) }
        return text()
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

    /// Lines without their `\n` or `\r\n` (one `Character` in Swift, so both are listed).
    private static func splitLines(_ text: String) -> [Substring] {
        text.split(omittingEmptySubsequences: false) { $0 == "\n" || $0 == "\r\n" }
    }

    private static func trimmed(_ line: Substring) -> String {
        line.trimmingCharacters(in: .whitespaces)
    }

    /// The lines between the delimiters, without `\r`.
    private static func innerLines(of header: String) -> [String] {
        guard !header.isEmpty else { return [] }
        var lines = splitLines(header).map(String.init)
        if lines.last == "" { lines.removeLast() }
        return Array(lines.dropFirst().dropLast())
    }

    /// Blank, comment, indented or list lines, or `key:` lines.
    private static func isYAMLLine(_ line: Substring) -> Bool {
        let text = trimmed(line)
        if text.isEmpty || text.hasPrefix("#") || text.hasPrefix("- ") || text == "-" { return true }
        if line.first == " " || line.first == "\t" { return true }
        return isKeyLine(line)
    }

    private static func isKeyLine(_ line: Substring) -> Bool {
        line.wholeMatch(of: /[A-Za-z0-9_][A-Za-z0-9_ .\-]*:(\s.*)?/) != nil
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
        let value = line[line.index(after: colon)...]
        // A trailing comment (` # …`) is not part of the value.
        var scanner = QuoteScanner()
        var previous: Character = ":"
        for index in value.indices {
            let character = value[index]
            if !scanner.isQuoted(character), character == "#", previous == " " {
                return value[..<index].trimmingCharacters(in: .whitespaces)
            }
            previous = character
        }
        return value.trimmingCharacters(in: .whitespaces)
    }

    /// Splits on commas outside quotes.
    private static func splitFlow(_ text: String) -> [String] {
        var items = [""]
        var scanner = QuoteScanner()
        for character in text {
            if !scanner.isQuoted(character), character == "," {
                items.append("")
            } else {
                items[items.count - 1].append(character)
            }
        }
        return items
    }

    /// Follows the quotes of a flow list. A quote opens only at the start of an item (`don't` has
    /// none), and `\"` inside double quotes does not close them.
    private struct QuoteScanner {
        private var open: Character?
        private var escaped = false
        private var atItemStart = true

        /// Whether `character`, the next one, is a quote mark or inside quotes.
        mutating func isQuoted(_ character: Character) -> Bool {
            if let quote = open {
                if escaped {
                    escaped = false
                } else if character == "\\", quote == "\"" {
                    escaped = true
                } else if character == quote {
                    open = nil
                }
                return true
            }
            if atItemStart, character == "\"" || character == "'" {
                open = character
                atItemStart = false
                return true
            }
            if character == "," || character == "[" {
                atItemStart = true
            } else if character != " ", character != "\t" {
                atItemStart = false
            }
            return false
        }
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
