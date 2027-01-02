import { afterEach, describe, expect, it, vi } from 'vitest'
import { createCallNotifier } from './callNotifications.ts'

function stubRegistration(permission: NotificationPermission, notifications: { data: unknown; close(): void }[] = []) {
  const registration = {
    showNotification: vi.fn().mockResolvedValue(undefined),
    getNotifications: vi.fn().mockResolvedValue(notifications),
  }
  vi.stubGlobal('navigator', { serviceWorker: { getRegistration: vi.fn().mockResolvedValue(registration) } })
  vi.stubGlobal('Notification', { permission })
  return registration
}

describe('createCallNotifier', () => {
  afterEach(() => {
    vi.unstubAllGlobals()
  })

  it('shows a call notification through the registration', async () => {
    const registration = stubRegistration('granted')

    createCallNotifier().incoming('C1', 'Test User')

    await vi.waitFor(() =>
      expect(registration.showNotification).toHaveBeenCalledWith('Test User', {
        body: 'Incoming voice call',
        tag: 'C1',
        data: { type: 'call', conversation_id: 'C1' },
        requireInteraction: true,
      }),
    )
  })

  it('shows nothing without permission', async () => {
    const registration = stubRegistration('default')

    createCallNotifier().incoming('C1', 'Test User')
    await new Promise((resolve) => setTimeout(resolve, 0))

    expect(registration.showNotification).not.toHaveBeenCalled()
  })

  it('closes only call notifications with the tag', async () => {
    const call = { data: { type: 'call', conversation_id: 'C1' }, close: vi.fn() }
    const message = { data: { type: 'message', conversation_id: 'C1' }, close: vi.fn() }
    const registration = stubRegistration('granted', [call, message])

    createCallNotifier().close('C1')

    await vi.waitFor(() => expect(call.close).toHaveBeenCalled())
    expect(registration.getNotifications).toHaveBeenCalledWith({ tag: 'C1' })
    expect(message.close).not.toHaveBeenCalled()
  })

  it('closes a notification that was still opening', async () => {
    const opened = { data: { type: 'call', conversation_id: 'C1' }, close: vi.fn() }
    let shown = false
    let finishShow: () => void = () => {}
    const registration = stubRegistration('granted')
    registration.showNotification.mockImplementation(
      () => new Promise<undefined>((resolve) => (finishShow = () => ((shown = true), resolve(undefined)))),
    )
    registration.getNotifications.mockImplementation(async () => (shown ? [opened] : []))
    const notifier = createCallNotifier()

    notifier.incoming('C1', 'Test User')
    notifier.close('C1')
    await vi.waitFor(() => expect(registration.showNotification).toHaveBeenCalled())
    finishShow()

    await vi.waitFor(() => expect(opened.close).toHaveBeenCalled())
  })
})
