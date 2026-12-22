import Foundation
@testable import NotesCore
import Testing

struct FrontMatterTests {
    @Test(arguments: [
        "---\ntags: [a, b]\n---\n# Title\n",
        "---\r\ntags: [a, b]\r\n---\r\n# Title\r\n",
        "---\ntitle: x\n---",
        "# No front matter\n---\nlater: rule\n---\n",
        "---\nThis is prose, not YAML\n---\nbody",
        "---\nunclosed: yes\n# Title",
        "",
    ])
    func splitIsByteExact(markdown: String) {
        let (header, body) = FrontMatter.split(markdown)
        #expect(header + body == markdown)
    }

    @Test func splitFindsTheBlock() {
        let (header, body) = FrontMatter.split("---\ntags: [a]\nauthor: me\n---\n# Title\n\nText")
        #expect(header == "---\ntags: [a]\nauthor: me\n---\n")
        #expect(body == "# Title\n\nText")
    }

    @Test func thematicBreakAndProseAreNotFrontMatter() {
        let text = "---\nJust a line of prose here.\n---\n"
        #expect(FrontMatter.split(text).header.isEmpty)
        #expect(FrontMatter.split("---\nunclosed: 1\nbody").header.isEmpty)
        #expect(FrontMatter.split("--- \n").header.isEmpty, "no closing line")
    }

    @Test(arguments: [
        ("---\ntags: [work, ideas]\n---\n", ["work", "ideas"]),
        ("---\ntags: [\"a, b\", 'it''s', \"#c\"]\n---\n", ["a, b", "it's", "c"]),
        ("---\ntags:\n  - one\n  - \"two\"\nother: 1\n---\n", ["one", "two"]),
        ("---\ntags:\n- one\n- two\n---\n", ["one", "two"]),
        ("---\ntags: solo\n---\n", ["solo"]),
        ("---\ntags: a, b, A\n---\n", ["a", "b"]),
        ("---\ntags: [broken\n---\n", []),
        ("---\nother: [x]\n---\n", []),
        ("no front matter", []),
    ])
    func tags(markdown: String, expected: [String]) {
        #expect(FrontMatter.tags(in: markdown) == expected)
    }

    @Test func settingTagsKeepsOtherKeysVerbatim() {
        let original = "---\ntitle:   Kept  \ntags: [old]\n# comment\nlist:\n  - x\n---\n# Body\n"
        let updated = FrontMatter.settingTags(["new", "two words", "a:b"], in: original)
        #expect(updated == "---\ntitle:   Kept  \ntags: [new, two words, \"a:b\"]\n# comment\nlist:\n  - x\n---\n# Body\n")
        #expect(FrontMatter.tags(in: updated) == ["new", "two words", "a:b"])
    }

    @Test func settingTagsReplacesABlockList() {
        let original = "---\ntags:\n  - a\n  - b\nauthor: me\n---\nbody"
        #expect(FrontMatter.settingTags(["c"], in: original) == "---\ntags: [c]\nauthor: me\n---\nbody")
    }

    @Test func addingAndRemovingTheBlock() {
        let added = FrontMatter.settingTags(["#x", "x", " y "], in: "# Body\n")
        #expect(added == "---\ntags: [x, y]\n---\n# Body\n")
        #expect(FrontMatter.settingTags([], in: added) == "# Body\n")
        // Other keys keep the block alive.
        #expect(FrontMatter.settingTags([], in: "---\ntags: [a]\nk: v\n---\nb") == "---\nk: v\n---\nb")
    }

    @Test func settingTheSameTagsOnABodyStartingWithARuleKeepsTheRule() {
        let text = "---\nNot YAML at all\n---\n"
        #expect(FrontMatter.settingTags(["t"], in: text) == "---\ntags: [t]\n---\n" + text)
    }
}
