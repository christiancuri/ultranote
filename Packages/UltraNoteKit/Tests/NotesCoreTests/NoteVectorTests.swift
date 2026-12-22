import Foundation
@testable import NotesCore
import Testing

/// The cases in `shared/vectors/notes/`, which the Windows app's tests read too.
@Suite("Shared vectors")
struct NoteVectorTests {
    private static func load<T: Decodable>(_ name: String, as type: T.Type) throws -> T {
        let root = (0..<5).reduce(URL(filePath: #filePath)) { url, _ in url.deletingLastPathComponent() }
        return try JSONDecoder().decode(type, from: Data(contentsOf: root.appending(path: "shared/vectors/notes/\(name).json")))
    }

    /// Swift compares canonically equivalent strings as equal; the vectors are exact.
    private func expectSame(_ actual: String, _ expected: String, _ input: String, location: SourceLocation = #_sourceLocation) {
        #expect(Array(actual.unicodeScalars) == Array(expected.unicodeScalars), "input: \(input.debugDescription)", sourceLocation: location)
    }

    private struct TextVectors: Decodable {
        struct Case: Decodable { let markdown, title, snippet: String }
        let cases: [Case]
    }

    @Test func titlesAndSnippets() throws {
        for item in try Self.load("text", as: TextVectors.self).cases {
            expectSame(NoteText.title(of: item.markdown), item.title, item.markdown)
            expectSame(NoteText.snippet(of: item.markdown), item.snippet, item.markdown)
        }
    }

    private struct NameVectors: Decodable {
        struct Base: Decodable { let title, base: String }
        struct Current: Decodable { let title, current, base: String }
        struct Follows: Decodable { let fileName, base: String; let follows: Bool }
        struct Unique: Decodable { let base: String; let taken: [String]; let fileName: String }
        struct UniqueStem: Decodable { let base: String; let taken: [String]; let stem: String }
        struct Path: Decodable { let path, parent, name, stem: String }
        let base: [Base]
        let baseForCurrent: [Current]
        let follows: [Follows]
        let unique: [Unique]
        let uniqueStem: [UniqueStem]
        let paths: [Path]
    }

    @Test func fileNames() throws {
        let vectors = try Self.load("file-names", as: NameVectors.self)
        for item in vectors.base {
            expectSame(NoteFileName.base(for: item.title), item.base, item.title)
            expectSame(NoteFileName.base(for: item.base), item.base, "again: " + item.base)
            #expect(item.base.utf16.count <= NoteFileName.maxBaseLength)
        }
        for item in vectors.baseForCurrent {
            expectSame(NoteFileName.base(for: item.title, currentFileName: item.current), item.base, item.title)
        }
        for item in vectors.follows {
            #expect(NoteFileName.fileName(item.fileName, follows: item.base) == item.follows, "\(item.fileName) / \(item.base)")
        }
        for item in vectors.unique {
            expectSame(NoteFileName.unique(base: item.base, taken: Set(item.taken)), item.fileName, item.base)
        }
        for item in vectors.uniqueStem {
            expectSame(NoteFileName.uniqueStem(base: item.base, taken: Set(item.taken)), item.stem, item.base)
        }
        for item in vectors.paths {
            #expect(NotePath.parent(of: item.path) == item.parent)
            #expect(NotePath.name(of: item.path) == item.name)
            #expect(NotePath.stem(of: item.path) == item.stem)
        }
    }

    private struct FrontMatterVectors: Decodable {
        struct Split: Decodable { let markdown, header, body: String }
        struct Tags: Decodable { let markdown: String; let tags: [String] }
        struct Setting: Decodable { let markdown: String; let tags: [String]; let result: String }
        let split: [Split]
        let tags: [Tags]
        let settingTags: [Setting]
    }

    @Test func frontMatter() throws {
        let vectors = try Self.load("front-matter", as: FrontMatterVectors.self)
        for item in vectors.split {
            let (header, body) = FrontMatter.split(item.markdown)
            expectSame(header, item.header, item.markdown)
            expectSame(body, item.body, item.markdown)
        }
        for item in vectors.tags {
            #expect(FrontMatter.tags(in: item.markdown) == item.tags, "\(item.markdown.debugDescription)")
        }
        for item in vectors.settingTags {
            let result = FrontMatter.settingTags(item.tags, in: item.markdown)
            expectSame(result, item.result, item.markdown)
            #expect(FrontMatter.tags(in: result) == FrontMatter.normalized(item.tags), "\(result.debugDescription)")
            // Tags never change the body, nor does setting them again.
            let body = FrontMatter.split(item.markdown).body
            expectSame(FrontMatter.split(result).body, body, result)
            expectSame(FrontMatter.split(FrontMatter.settingTags(["again"], in: result)).body, body, result)
        }
    }

    private struct EncodingVectors: Decodable {
        struct Case: Decodable { let name, bytes, text, edit, edited: String }
        let cases: [Case]
    }

    @Test func encodings() async throws {
        func data(_ hex: String) -> Data { Data(hex.split(separator: " ").compactMap { UInt8($0, radix: 16) }) }
        let folder = try TemporaryFolder()
        defer { folder.remove() }
        let file = folder.url.appending(path: "N.md")
        let store = NoteStore(folder: folder.url)
        for item in try Self.load("encodings", as: EncodingVectors.self).cases {
            expectSame(NoteEncoding.text(of: data(item.bytes)), item.text, item.name)
            #expect(NoteEncoding.data(of: item.edit, replacing: data(item.bytes)) == data(item.edited), "\(item.name)")
            // Through the store: a save without a change keeps the bytes.
            try data(item.bytes).write(to: file)
            let note = try await store.open("N.md")
            _ = try await store.save("N.md", markdown: note.body)
            #expect(try Data(contentsOf: file) == data(item.bytes), "\(item.name)")
        }
    }

    private struct SearchVectors: Decodable {
        struct Item: Decodable { let id, markdown: String }
        struct Query: Decodable { let query: String; let ids: [String] }
        let notes: [Item]
        let queries: [Query]
    }

    @Test func search() throws {
        let vectors = try Self.load("search", as: SearchVectors.self)
        let notes = vectors.notes.map { Note(id: $0.id, url: URL(filePath: "/n/\($0.id)"), markdown: $0.markdown, modified: .distantPast) }
        for item in vectors.queries {
            #expect(NoteSearch.filter(notes, query: item.query).map(\.id) == item.ids, "query: \(item.query.debugDescription)")
        }
    }

    private struct TreeVectors: Decodable {
        struct Item: Decodable {
            let id: String
            let tags: [String]?

            var note: Note {
                let markdown = FrontMatter.settingTags(tags ?? [], in: "# N\n")
                return Note(id: id, url: URL(filePath: "/n/\(id)"), markdown: markdown, modified: .distantPast)
            }
        }
        struct Tree: Decodable { let notes: [Item]; let folders, rows: [String] }
        struct Tags: Decodable { let notes: [Item]; let tags: [String] }
        struct Tagged: Decodable { let notes: [Item]; let tag: String; let ids: [String] }
        struct Remap: Decodable { let id, from, to, result: String }
        let trees: [Tree]
        let tags: [Tags]
        let tagged: [Tagged]
        let remap: [Remap]
    }

    @Test func tree() throws {
        func rows(_ nodes: [NoteTreeNode], _ indent: String = "") -> [String] {
            nodes.flatMap { [indent + $0.id] + rows($0.children ?? [], indent + "  ") }
        }
        let vectors = try Self.load("tree", as: TreeVectors.self)
        for item in vectors.trees {
            #expect(rows(NoteTree.build(notes: item.notes.map(\.note), folders: item.folders)) == item.rows)
        }
        for item in vectors.tags { #expect(NoteTree.tags(in: item.notes.map(\.note)) == item.tags) }
        for item in vectors.tagged { #expect(NoteTree.notes(item.notes.map(\.note), taggedWith: item.tag).map(\.id) == item.ids) }
        for item in vectors.remap { #expect(NoteTree.remap(item.id, from: item.from, to: item.to) == item.result) }
    }

    private struct TrashVectors: Decodable {
        struct Entry: Decodable { let deletedAt: Double; let random, name: String }
        struct Deleted: Decodable { let name: String; let seconds: Double? }
        struct Origin: Decodable { let text, folder: String }
        let entryNames: [Entry]
        let deletionDates: [Deleted]
        let origins: [Origin]
    }

    @Test func trash() async throws {
        let vectors = try Self.load("trash", as: TrashVectors.self)
        for item in vectors.entryNames {
            #expect(NoteStore.entryName(deletedAt: Date(timeIntervalSince1970: item.deletedAt), random: item.random) == item.name)
        }
        for item in vectors.deletionDates {
            #expect(NoteStore.deletionDate(ofEntry: item.name)?.timeIntervalSince1970 == item.seconds, "\(item.name)")
        }
        let store = NoteStore(folder: URL(filePath: "/n"))
        for item in vectors.origins {
            let folder = (try? await store.validFolder(NoteStore.originFolder(item.text))) ?? ""
            expectSame(folder, item.folder, item.text)
        }
    }
}
