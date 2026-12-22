import Foundation

/// File names that follow a note's title: `<sanitized title>.md`, `<title> 2.md` on collision.
public enum NoteFileName {
    public static let fileExtension = "md"
    /// Marks the copy written on a save conflict: `<name> (conflict).md`.
    public static let conflictMarker = " (conflict)"
    /// In UTF-16 units, which is what both NTFS and APFS count (255 for a whole name).
    static let maxBaseLength = 100

    /// Names Windows reserves for devices, alone or before an extension, in any case.
    private static let reservedNames: Set<String> = {
        let numbers = "123456789¹²³".map(String.init)
        return Set(["CON", "PRN", "AUX", "NUL", "CONIN$", "CONOUT$"] + numbers.flatMap { ["COM\($0)", "LPT\($0)"] })
    }()

    /// The title as a file name base that is valid on macOS and Windows (the Windows app has the
    /// same rule; `shared/vectors/notes/file-names.json` keeps them equal):
    ///
    /// 1. composed (NFC); each of `/ \ : ? * < > " |` becomes `-`; control and format characters
    ///    and line breaks become spaces; whitespace runs become one space;
    /// 2. dots and spaces are stripped from both ends;
    /// 3. a reserved device name gets a `-` (`CON` → `CON-`, `nul.txt` → `nul-.txt`);
    /// 4. at most ``maxBaseLength`` UTF-16 units, never cutting inside a surrogate pair or before a
    ///    combining mark; `Untitled` when nothing is left.
    ///
    /// It applies to new and renamed items only: a file with an older name keeps it.
    public static func base(for title: String) -> String {
        var replaced = String.UnicodeScalarView()
        for scalar in title.precomposedStringWithCanonicalMapping.unicodeScalars {
            if "/\\:?*<>\"|".unicodeScalars.contains(scalar) {
                replaced.append("-")
            } else if CharacterSet.controlCharacters.contains(scalar) || CharacterSet.newlines.contains(scalar) {
                replaced.append(" ")
            } else {
                replaced.append(scalar)
            }
        }
        let collapsed = replaced.split { $0.properties.isWhitespace }.map { String($0) }.joined(separator: " ")
        let base = strippingEnds(capped(avoidingReservedName(strippingEnds(collapsed))))
        return base.isEmpty ? NoteText.untitled : base
    }

    /// `name` with a `-` after a leading reserved device name.
    static func avoidingReservedName(_ name: String) -> String {
        let device = name.prefix { $0 != "." }.trimmingCharacters(in: .whitespaces)
        guard name.hasPrefix(device), reservedNames.contains(device.uppercased()) else { return name }
        return device + "-" + name.dropFirst(device.count)
    }

    private static func strippingEnds(_ text: String) -> String {
        text.trimmingCharacters(in: CharacterSet(charactersIn: ". "))
    }

    private static func capped(_ text: String) -> String {
        guard text.utf16.count > maxBaseLength else { return text }
        let scalars = Array(text.unicodeScalars)
        var length = 0
        var cut = 0
        while length + UTF16.width(scalars[cut]) <= maxBaseLength {
            length += UTF16.width(scalars[cut])
            cut += 1
        }
        // Keep a letter and its marks together: drop both. (All marks: a plain cut.)
        let boundary = scalars[...cut].lastIndex { !extendsPrevious($0) } ?? 0
        var kept = String.UnicodeScalarView()
        kept.append(contentsOf: scalars[..<(boundary > 0 ? boundary : cut)])
        return String(kept)
    }

    /// Combining marks, variation selectors and emoji skin tones.
    private static func extendsPrevious(_ scalar: Unicode.Scalar) -> Bool {
        switch scalar.properties.generalCategory {
        case .nonspacingMark, .spacingMark, .enclosingMark: true
        default: (0x1F3FB...0x1F3FF).contains(scalar.value)
        }
    }

    /// The base a note's file should have for `title`. A conflict copy keeps its marker, so
    /// renaming it after its title still says it is a conflict copy.
    public static func base(for title: String, currentFileName: String) -> String {
        let base = base(for: title)
        let stem = currentFileName.lowercased()
        return stem.contains(conflictMarker) ? base + conflictMarker : base
    }

    /// Whether `fileName` already follows `base`: `base.md` or `base <n>.md` (case-insensitive),
    /// so a note that got a suffix on collision is not renamed back and forth.
    public static func fileName(_ fileName: String, follows base: String) -> Bool {
        let name = fileName.lowercased()
        let lowered = base.lowercased()
        let suffix = "." + fileExtension
        guard name.hasSuffix(suffix) else { return false }
        let stem = String(name.dropLast(suffix.count))
        if stem == lowered { return true }
        guard stem.hasPrefix(lowered + " ") else { return false }
        let number = stem.dropFirst(lowered.count + 1)
        return number.allSatisfy { ("0"..."9").contains($0) } && Int(number).map { $0 >= 2 } == true
    }

    /// `base.md`, or the first `base <n>.md` (n ≥ 2) not in `taken`. `taken` holds lowercased
    /// file names (the default volume is case-insensitive).
    public static func unique(base: String, taken: Set<String>) -> String {
        let first = "\(base).\(fileExtension)"
        if !taken.contains(first.lowercased()) { return first }
        var number = 2
        while taken.contains("\(base) \(number).\(fileExtension)".lowercased()) {
            number += 1
        }
        return "\(base) \(number).\(fileExtension)"
    }

    /// `base`, or the first `base <n>` (n ≥ 2) not in `taken` (lowercased stems). Used where a
    /// note `X.md` and a folder `X/` must both be free, so an unrelated note and folder never
    /// pair up as a parent note by accident.
    public static func uniqueStem(base: String, taken: Set<String>) -> String {
        if !taken.contains(base.lowercased()) { return base }
        var number = 2
        while taken.contains("\(base) \(number)".lowercased()) {
            number += 1
        }
        return "\(base) \(number)"
    }
}
