import Foundation

/// The bytes of a note file as text, and back.
///
/// Read: UTF-16 after its byte order mark, else UTF-8 (a mark is dropped), else Windows-1252,
/// which accepts any bytes. Written: UTF-16 with the same mark when the replaced file has one,
/// else UTF-8, with a mark when the replaced file has one.
enum NoteEncoding {
    private static let utf8Mark = Data([0xEF, 0xBB, 0xBF])
    private static let littleEndianMark = Data([0xFF, 0xFE])
    private static let bigEndianMark = Data([0xFE, 0xFF])

    static func text(of data: Data) -> String {
        if data.starts(with: littleEndianMark) { return utf16(data.dropFirst(2)) { UInt16($1) << 8 | UInt16($0) } }
        if data.starts(with: bigEndianMark) { return utf16(data.dropFirst(2)) { UInt16($0) << 8 | UInt16($1) } }
        if let text = String(bytes: data.starts(with: utf8Mark) ? data.dropFirst(3) : data, encoding: .utf8) { return text }
        return String(String.UnicodeScalarView(data.map(windows1252)))
    }

    static func data(of text: String, replacing old: Data?) -> Data {
        if let old, old.starts(with: littleEndianMark) {
            return littleEndianMark + Data(text.utf16.flatMap { [UInt8($0 & 0xFF), UInt8($0 >> 8)] })
        }
        if let old, old.starts(with: bigEndianMark) {
            return bigEndianMark + Data(text.utf16.flatMap { [UInt8($0 >> 8), UInt8($0 & 0xFF)] })
        }
        return (old?.starts(with: utf8Mark) == true ? utf8Mark : Data()) + Data(text.utf8)
    }

    /// Unpaired surrogates and a last odd byte read as U+FFFD.
    private static func utf16(_ data: Data, unit: (UInt8, UInt8) -> UInt16) -> String {
        let bytes = Array(data)
        let units = stride(from: 0, to: bytes.count - 1, by: 2).map { unit(bytes[$0], bytes[$0 + 1]) }
        return String(decoding: units, as: UTF16.self) + (bytes.count.isMultiple(of: 2) ? "" : "\u{FFFD}")
    }

    /// 0x80–0x9F. The five bytes the encoding leaves undefined are the control characters with
    /// the same number.
    private static let highControls: [UInt16] = [
        0x20AC, 0x0081, 0x201A, 0x0192, 0x201E, 0x2026, 0x2020, 0x2021, 0x02C6, 0x2030, 0x0160, 0x2039, 0x0152, 0x008D, 0x017D, 0x008F,
        0x0090, 0x2018, 0x2019, 0x201C, 0x201D, 0x2022, 0x2013, 0x2014, 0x02DC, 0x2122, 0x0161, 0x203A, 0x0153, 0x009D, 0x017E, 0x0178,
    ]

    private static func windows1252(_ byte: UInt8) -> Unicode.Scalar {
        guard (0x80...0x9F).contains(byte) else { return Unicode.Scalar(byte) }
        return Unicode.Scalar(highControls[Int(byte) - 0x80]) ?? Unicode.Scalar(byte)
    }
}
