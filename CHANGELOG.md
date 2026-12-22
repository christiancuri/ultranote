# Changelog

All notable changes to UltraNote. Each `## <version>` section is used as the
GitHub Release notes and the in-app (Sparkle) update notes.

## 0.3.1

This update fixes cases where recent typing could be lost. Updating is recommended.

- **Fixed:** text typed at the very moment you switch notes, create one, or delete one is no longer lost or added to the wrong note.
- **Fixed:** if the open note cannot be saved, quitting now warns you first, and changing the notes folder keeps you where you are.
- **Fixed:** deleting a note keeps its last changes in the Trash.
- **Fixed:** changing a parent note's title and right away opening, moving, tagging or deleting one of its subnotes no longer fails.
- **Fixed:** clicking a note that another app has just deleted no longer leaves you typing in a note that is not saved.
- **Fixed:** half an emoji in pasted text no longer stops a note from saving.
- **Ask AI:** a follow-up includes the note again after the conversation expired or you switched between Claude Code and Codex, and the panel opens normally after switching notes.
- **Better with files from other systems:** UTF-16 and Windows-1252 notes read correctly, tags work in files with Windows line endings, and a note that starts with a divider shows all its text.
- **File names that work everywhere:** new and renamed notes avoid characters Windows does not allow (`What?` becomes `What-.md`). Existing files keep their names until you change the title.

## 0.3.0

- **Folders.** Right-click the sidebar to create folders, and drag notes into them or use **Move to**. They are real folders inside your notes folder, so Finder and other apps see the same structure.
- **Notes inside notes.** **New Subnote** (or dragging a note onto another) groups notes under a parent note, at any depth.
- **Tags.** Right-click a note and choose **Tags…**. Tags are saved in the note's own Markdown file, show up in the sidebar to filter by, and `#tag` in the search field finds them.
- **Trash.** Deleted notes and folders now go to UltraNote's own Trash, where you can restore them to the folder they came from. They are deleted for good after 30 days; choose 7, 30, 60 or 90 days, or never, in Settings.
- **Fixed:** deleting every note no longer leaves the last note's text in the editor.

All of this is optional: without folders or tags, the list looks the same as before.

## 0.2.2

- **Fixed:** deleting the last character of a code block no longer deletes the next code block; deleting an empty code block now removes only that block.
- **Fixed:** ↑ and ↓ move between neighbouring code blocks instead of bouncing between them.

## 0.2.1

- **Writing code is much better.** In a code block, Tab and Shift+Tab indent and outdent (also several lines at once) instead of leaving the editor; Enter keeps the line's indentation and indents after `{`, `(`, `[` or `:`; a closing `}`, `)` or `]` outdents itself; blank lines stay inside the block; ⌘↩ continues below the block; pasted code keeps its line breaks; and autocorrect stays out of your code.
- **Pick a code block's language** from its corner label.
- **Typing ```js and Enter** now starts a code block reliably, also with keyboards where the backtick is a dead key.
- **`/code` finds Code block** first instead of Ask AI.
- **Fixed:** the **Open Settings** button on an Ask AI error now opens Settings › AI.

## 0.2.0

- **Ask AI inside your notes**, answered by the Claude Code or Codex (ChatGPT) app already installed on your Mac, with your own subscription. No API key, no account, no UltraNote server.
  - Type `/` and pick **Ask AI**, select text and click **✦ Ask AI**, or press ⌘J.
  - With a selection: improve writing, fix spelling and grammar, make shorter or longer, summarize, translate or explain. Without one: continue writing, summarize the note, brainstorm ideas or outline.
  - Ask anything in your own words and keep refining the answer in the same panel. The answer streams in; replace the selection, insert it below, copy it or try again (⌘↩ applies it).
- **Settings › AI**: turn AI on or off, choose Claude Code or Codex, the model, effort and Codex fast mode, whether the whole note is sent as context, and custom paths to the command-line tools.

## 0.1.0

First public release.

- **Notes as plain Markdown files** in a folder you choose (`~/Documents/UltraNote` by default). Edits save automatically, and changes made by other apps show up right away.
- **A rich editor** for headings, lists, to-do lists, tables, quotes, code blocks with syntax highlighting, links, images and Mermaid diagrams. Type `/` for the block menu or use Markdown shortcuts as you type.
- **Search** across every note from the sidebar, and **Find** (⌘F) inside the open note.
- **Export** to PDF (paginated or a single long page), PNG, plain text or Markdown, print, or copy the note as Markdown.
- **Light and dark themes**, an adjustable editor font size, and an English or Brazilian Portuguese interface.
- **Automatic updates** through Sparkle: UltraNote checks this repository's GitHub Releases every hour. Turn automatic checks off in Settings, or check any time with **UltraNote › Check for Updates…**.
