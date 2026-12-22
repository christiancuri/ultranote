// @vitest-environment jsdom
/** Platform detection, shortcut labels, and the key checks that differ on Windows. */
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'

import { detectPlatform, hasPrimaryModifier, withPlatformKeys } from './platform'

const WINDOWS =
  'Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/143.0.0.0 Safari/537.36 Edg/143.0.0.0'
const MAC = 'Mozilla/5.0 (Macintosh; Intel Mac OS X 10_15_7) AppleWebKit/605.1.15 (KHTML, like Gecko)'

describe('platform', () => {
  it('is Windows only when the browser says so', () => {
    expect(detectPlatform({ userAgent: WINDOWS })).toBe('windows')
    expect(detectPlatform({ userAgent: '', userAgentData: { platform: 'Windows' } })).toBe('windows')
    expect(detectPlatform({ userAgent: MAC })).toBe('mac')
    expect(detectPlatform({ userAgent: MAC, userAgentData: { platform: 'macOS' } })).toBe('mac')
    expect(detectPlatform(undefined)).toBe('mac')
  })

  it('the primary modifier is ⌘ on macOS and Ctrl on Windows', () => {
    const command = { metaKey: true, ctrlKey: false }
    const control = { metaKey: false, ctrlKey: true }
    expect([hasPrimaryModifier(command, 'mac'), hasPrimaryModifier(control, 'mac')]).toEqual([true, false])
    expect([hasPrimaryModifier(command, 'windows'), hasPrimaryModifier(control, 'windows')]).toEqual([false, true])
  })

  it.each([
    ['Bold (⌘B)', 'Bold (Ctrl+B)'],
    ['Tachado (⌘⇧S)', 'Tachado (Ctrl+Shift+S)'],
    ['⌘↩', 'Ctrl+Enter'],
    ['Add ↓ row', 'Add ↓ row'],
  ])('spells the keys of %j', (text, windows) => {
    expect(withPlatformKeys(text, 'windows')).toBe(windows)
    expect(withPlatformKeys(text, 'mac')).toBe(text)
  })
})

describe.each([
  ['windows', WINDOWS],
  ['mac', MAC],
] as const)('the editor on %s', (platform, userAgent) => {
  beforeEach(() => {
    vi.resetModules()
    vi.spyOn(navigator, 'userAgent', 'get').mockReturnValue(userAgent)
  })
  afterEach(() => {
    vi.restoreAllMocks()
    document.body.replaceChildren()
    delete document.documentElement.dataset.platform
  })

  it('labels name the right keys, in both languages', async () => {
    const { DICTIONARIES, LOCALES, t } = await import('./i18n')
    for (const locale of LOCALES) {
      for (const key of Object.keys(DICTIONARIES[locale]) as (keyof typeof DICTIONARIES.en)[]) {
        const label = t(key, undefined, locale)
        if (platform === 'windows') expect(label).not.toMatch(/[⌘⇧⌥]/)
        else expect(label).toBe(DICTIONARIES[locale][key])
      }
    }
    expect(t('format.bold')).toBe(platform === 'windows' ? 'Bold (Ctrl+B)' : 'Bold (⌘B)')
  })

  it('marks the document for the style sheets', async () => {
    const { markPlatform } = await import('./platform')
    markPlatform()
    expect(document.documentElement.dataset.platform).toBe(platform)
  })

  it('Ctrl+N and Ctrl+P move in the slash menu on macOS only', async () => {
    const { SlashMenuView } = await import('./editor/slash/menuView')
    const { SLASH_ITEMS } = await import('./editor/slash/items')
    Element.prototype.scrollIntoView ??= () => undefined // Not in jsdom.
    const menu = new SlashMenuView(() => undefined)
    menu.update(SLASH_ITEMS.slice(0, 3), null)
    const press = (key: string, ctrlKey = false) => menu.onKeyDown(new KeyboardEvent('keydown', { key, ctrlKey }))
    expect(press('ArrowDown')).toBe(true)
    expect(press('n', true)).toBe(platform === 'mac')
    expect(press('p', true)).toBe(platform === 'mac')
    menu.destroy()
  })
})
