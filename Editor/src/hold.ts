/**
 * The edit hold: from the host's last read of a note until it loads the next one,
 * the page refuses every change, so no key lands in text the host will not read
 * again. The editor stays editable: look, focus, caret and scroll do not change.
 *
 * Every edit is a ProseMirror transaction in the end, so a filter refuses them
 * all (keys, IME, undo, commands, Ask AI, images); ProseMirror then puts the DOM
 * back. The DOM events are stopped as well: most edits then never reach the DOM,
 * and a pasted image is not stored for nothing.
 */
import type { Editor } from '@tiptap/core'
import { Plugin, PluginKey } from '@tiptap/pm/state'

/** A hold ends by itself after this long, in case the host never comes back. */
export const HOLD_LIMIT_MS = 10_000

const EDIT_EVENTS = ['beforeinput', 'paste', 'cut', 'drop', 'click'] as const

export interface EditHold {
  readonly held: boolean
  /** Takes in what was typed until now, then refuses edits (again for the whole limit when already held). */
  start(): void
  end(): void
  destroy(): void
}

export function createEditHold(editor: Editor): EditHold {
  let timer: ReturnType<typeof setTimeout> | null = null
  const key = new PluginKey('editHold')
  editor.registerPlugin(new Plugin({ key, filterTransaction: (tr) => timer === null || !tr.docChanged }))

  const refuse = (event: Event): void => {
    if (timer === null || !(event.target instanceof Node) || !editor.view.dom.contains(event.target)) return
    // Of the clicks, only a task's checkbox is an edit.
    if (event.type === 'click' && !(event.target instanceof HTMLInputElement)) return
    event.preventDefault()
    event.stopImmediatePropagation()
  }
  for (const type of EDIT_EVENTS) document.addEventListener(type, refuse, true)

  const end = (): void => {
    if (timer !== null) clearTimeout(timer)
    timer = null
  }

  return {
    get held() {
      return timer !== null
    },
    start() {
      // Typed text reaches the document through a mutation observer: read what it has not delivered yet.
      if (timer === null) {
        const { domObserver } = editor.view as unknown as { domObserver: { forceFlush(): void; flush(): void } }
        domObserver.forceFlush()
        domObserver.flush()
      }
      end()
      timer = setTimeout(end, HOLD_LIMIT_MS)
    },
    end,
    destroy() {
      end()
      for (const type of EDIT_EVENTS) document.removeEventListener(type, refuse, true)
      if (!editor.isDestroyed) editor.unregisterPlugin(key)
    },
  }
}
