#if DEBUG
import Foundation
import NotesCore

/// Debug automation for folders, parent notes and tags. Arguments with two parts use `|`.
/// - `newFolder` — `<name>` at the top level, or `<parent>|<name>`.
/// - `renameFolder` — `<path>|<new name>`.
/// - `moveNote` — `<note id>|<folder>` (`""` after the bar: the top level).
/// - `moveFolder` — `<path>|<destination>`.
/// - `drop` — `<row id>|<target row id>` as a sidebar drag and drop (empty target: the top level).
/// - `newChild` — a new note under the note `<id>`.
/// - `setTags` — `<note id>|a,b` (nothing after the bar clears them).
/// - `filterTag` — filters the sidebar by `<tag>`; empty stops.
/// - `trashFolder` — moves the folder `<path>` to the Trash (no confirmation).
/// - `expand` / `collapse` — a tree row id.
extension DebugAutomation {
    static func runFolders(_ command: String, argument: String, model: AppModel) -> Bool {
        let notes = model.notes
        let parts = argument.split(separator: "|", maxSplits: 1, omittingEmptySubsequences: false).map(String.init)
        let first = parts.first ?? ""
        let second = parts.count > 1 ? parts[1] : ""
        switch command {
        case "newFolder":
            if parts.count > 1 { notes.newFolder(named: second, in: first) } else { notes.newFolder(named: first) }
        case "renameFolder":
            notes.renameFolder(first, to: second)
        case "moveNote":
            notes.moveNote(first, toFolder: second)
        case "moveFolder":
            notes.moveFolder(first, into: second)
        case "drop":
            notes.drop(first, onto: second.isEmpty ? nil : second)
        case "newChild":
            notes.newChild(of: argument)
        case "setTags":
            notes.setTags(second.split(separator: ",").map(String.init), for: first)
        case "filterTag":
            notes.tagFilter = argument.isEmpty ? nil : argument
        case "trashFolder":
            notes.requestFolderDeletion(argument)
            notes.confirmFolderDeletion()
        case "expand":
            notes.expanded.insert(argument)
        case "collapse":
            notes.expanded.remove(argument)
        default:
            return false
        }
        return true
    }

    /// The sidebar tree as nested `{ id, children? }`.
    static func treeState(_ nodes: [NoteTreeNode]) -> [[String: Any]] {
        nodes.map { node in
            var entry: [String: Any] = ["id": node.id]
            if let children = node.children { entry["children"] = treeState(children) }
            return entry
        }
    }
}
#endif
