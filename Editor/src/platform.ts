/**
 * The system the editor runs on, detected once from the browser (the host does
 * not pass it). Anything that is not Windows keeps the macOS behavior.
 */
export type Platform = 'mac' | 'windows'

interface NavigatorLike {
  userAgent: string
  userAgentData?: { platform?: string }
}

export function detectPlatform(source: NavigatorLike | undefined): Platform {
  const name = source?.userAgentData?.platform || source?.userAgent || ''
  return name.includes('Windows') ? 'windows' : 'mac'
}

export const PLATFORM: Platform = detectPlatform(typeof navigator === 'undefined' ? undefined : navigator)

/** ⌘ on macOS, Ctrl on Windows: the modifier of app shortcuts (`Mod` in the editor's keymaps). */
export function hasPrimaryModifier(event: { metaKey: boolean; ctrlKey: boolean }, platform: Platform = PLATFORM): boolean {
  return platform === 'windows' ? event.ctrlKey : event.metaKey
}

const KEY_NAMES: Record<string, string> = { '⌘': 'Ctrl', '⇧': 'Shift', '⌥': 'Alt', '↩': 'Enter' }

/** Text with macOS key symbols, written for `platform`: `Bold (⌘B)` is `Bold (Ctrl+B)` on Windows. */
export function withPlatformKeys(text: string, platform: Platform = PLATFORM): string {
  if (platform !== 'windows') return text
  return text.replace(/[⌘⇧⌥]+(?:[A-Z0-9]|↩)/g, (keys) => [...keys].map((key) => KEY_NAMES[key] ?? key).join('+'))
}

/** Tells the style sheets the platform (`html[data-platform]`). Call once at startup. */
export function markPlatform(): void {
  document.documentElement.dataset.platform = PLATFORM
}
