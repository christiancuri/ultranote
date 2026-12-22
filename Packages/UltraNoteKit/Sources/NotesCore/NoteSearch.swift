import Foundation

/// In-memory search over the loaded notes.
public enum NoteSearch {
    /// Notes that match every whitespace-separated term of `query`, ignoring case and
    /// diacritics (`acao` finds `Ação`). A plain term matches the title, the body or a tag; a
    /// `#tag` term matches tags only (a tag containing it). An empty query returns `notes`.
    public static func filter(_ notes: [Note], query: String) -> [Note] {
        let terms = query.split(whereSeparator: \.isWhitespace).map(String.init)
        guard !terms.isEmpty else { return notes }
        return notes.filter { note in
            terms.allSatisfy { term in
                if term.hasPrefix("#"), term.count > 1 {
                    let tag = String(term.drop { $0 == "#" })
                    return tag.isEmpty || note.tags.contains { contains($0, tag) }
                }
                return contains(note.title, term) || contains(note.body, term) || note.tags.contains { contains($0, term) }
            }
        }
    }

    static func contains(_ text: String, _ term: String) -> Bool {
        text.range(of: term, options: [.caseInsensitive, .diacriticInsensitive]) != nil
    }
}
