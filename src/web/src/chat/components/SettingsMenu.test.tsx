import { cleanup, fireEvent, render, screen } from '@testing-library/react'
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import { chatApi } from '../api/chatApi.ts'
import { setChatApi, useChatStore } from '../store/chatStore.ts'
import { seedChat } from '../../test/chatFixtures.ts'
import SettingsMenu from './SettingsMenu.tsx'

const logout = vi.fn().mockResolvedValue(undefined)

vi.mock('../../auth/AuthContext.tsx', () => ({
  useAuth: () => ({ email: 'test@test.com', logout }),
}))

vi.mock('../../notifications/notifications.ts', () => ({
  isSubscribed: vi.fn().mockResolvedValue(true),
  enableNotifications: vi.fn().mockResolvedValue('enabled'),
  disableNotifications: vi.fn().mockResolvedValue(undefined),
}))

const notifications = await import('../../notifications/notifications.ts')

function openMenu() {
  render(<SettingsMenu />)
  fireEvent.click(screen.getByRole('button', { name: 'Menu' }))
}

describe('SettingsMenu', () => {
  beforeEach(() => {
    seedChat({ readReceipts: true })
    setChatApi({ ...chatApi, updateSettings: vi.fn().mockResolvedValue({ read_receipts: false }) })
  })

  afterEach(() => {
    cleanup()
    setChatApi(chatApi)
    vi.clearAllMocks()
  })

  it('shows and changes read receipts', async () => {
    openMenu()
    const toggle = screen.getByRole('switch', { name: 'Read receipts' })
    expect(toggle.getAttribute('aria-checked')).toBe('true')

    fireEvent.click(toggle)

    await vi.waitFor(() => expect(toggle.getAttribute('aria-checked')).toBe('false'))
    expect(useChatStore.getState().readReceipts).toBe(false)
  })

  it('shows notifications on and turns them off', async () => {
    openMenu()
    const toggle = await screen.findByRole('switch', { name: 'Notifications', checked: true })

    fireEvent.click(toggle)

    await vi.waitFor(() => expect(notifications.disableNotifications).toHaveBeenCalled())
    await vi.waitFor(() => expect(toggle.getAttribute('aria-checked')).toBe('false'))
  })

  it('signs out', () => {
    openMenu()

    fireEvent.click(screen.getByRole('menuitem', { name: 'Sign out' }))

    expect(logout).toHaveBeenCalled()
  })
})
