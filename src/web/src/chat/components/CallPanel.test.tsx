import { act, cleanup, fireEvent, render, screen } from '@testing-library/react'
import { MemoryRouter, Route, Routes } from 'react-router-dom'
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import { activeCall, channelDto, fakeCallController } from '../../test/chatFixtures.ts'
import { setCallController, type CallController } from '../call/callController.ts'
import { emptyChatData, type ActiveCall } from '../model.ts'
import { useChatStore } from '../store/chatStore.ts'
import { channelLoaded } from '../store/reducers/channels.ts'
import CallPanel from './CallPanel.tsx'
import ChatMain from './ChatMain.tsx'

const START = new Date('2027-01-01T12:00:00Z').getTime()

function seed(call: ActiveCall | null) {
  const state = channelLoaded({ ...emptyChatData, me: 'me' }, channelDto({ conversation_id: 'C1' }))
  useChatStore.setState({ ...state, call })
}

function renderPanel() {
  return render(
    <MemoryRouter>
      <CallPanel />
    </MemoryRouter>,
  )
}

describe('CallPanel', () => {
  let controller: CallController

  beforeEach(() => {
    vi.useFakeTimers()
    vi.setSystemTime(START)
    controller = fakeCallController()
    setCallController(controller)
  })

  afterEach(() => {
    cleanup()
    setCallController(null)
    useChatStore.getState().reset()
    vi.useRealTimers()
  })

  it('shows nothing without a call', () => {
    seed(null)

    const { container } = renderPanel()

    expect(container.innerHTML).toBe('')
  })

  it('shows nothing for a call that is only ringing in', () => {
    seed(activeCall({ direction: 'incoming', phase: 'ringing', bound: false, connectedAt: null }))

    const { container } = renderPanel()

    expect(container.innerHTML).toBe('')
  })

  it('shows the peer and the status', () => {
    seed(activeCall({ phase: 'calling', connectedAt: null }))

    renderPanel()

    expect(screen.getByText('Calling…')).toBeDefined()
    expect(screen.getByRole('link', { name: 'Test User' }).getAttribute('href')).toBe('/c/C1')
  })

  it('counts the connected time', async () => {
    seed(activeCall({ connectedAt: START }))
    renderPanel()
    expect(screen.getByText('0:00')).toBeDefined()

    await act(() => vi.advanceTimersByTimeAsync(1_000))

    expect(screen.getByText('0:01')).toBeDefined()
  })

  it('keeps the time after a remount', async () => {
    seed(activeCall({ connectedAt: START }))
    const first = renderPanel()
    first.unmount()

    vi.setSystemTime(START + 5_000)
    renderPanel()

    expect(screen.getByText('0:05')).toBeDefined()
  })

  it('announces changes of state but not every tick of the timer', () => {
    seed(activeCall({ connectedAt: START }))

    renderPanel()

    expect(screen.getByText('0:00').closest('[role="status"], [aria-live]:not([aria-live="off"])')).toBeNull()
  })

  it('announces a state', () => {
    seed(activeCall({ phase: 'calling', connectedAt: null }))

    renderPanel()

    expect(screen.getByRole('status').textContent).toBe('Calling…')
  })

  it('mutes and unmutes', () => {
    seed(activeCall({ connectedAt: START }))
    renderPanel()

    fireEvent.click(screen.getByRole('button', { name: 'Mute' }))
    expect(controller.setMuted).toHaveBeenCalledWith(true)

    act(() => useChatStore.setState({ call: activeCall({ connectedAt: START, muted: true }) }))
    fireEvent.click(screen.getByRole('button', { name: 'Unmute' }))
    expect(controller.setMuted).toHaveBeenCalledWith(false)
  })

  it('labels Mute without a pressed state', () => {
    seed(activeCall({ connectedAt: START }))
    renderPanel()
    expect(screen.getByRole('button', { name: 'Mute' }).hasAttribute('aria-pressed')).toBe(false)

    act(() => useChatStore.setState({ call: activeCall({ connectedAt: START, muted: true }) }))
    expect(screen.getByRole('button', { name: 'Unmute' }).hasAttribute('aria-pressed')).toBe(false)
  })

  it('ends the call', () => {
    seed(activeCall({ connectedAt: START }))
    renderPanel()

    fireEvent.click(screen.getByRole('button', { name: 'End' }))

    expect(controller.end).toHaveBeenCalled()
  })

  it('shows the ending without End', () => {
    seed(activeCall({ phase: 'ended', problem: 'mic_denied' }))

    renderPanel()

    expect(screen.getByText("Microphone blocked. Allow it for this site in your browser's settings, then try again."))
      .toBeDefined()
    expect(screen.queryByRole('button', { name: 'End' })).toBeNull()
  })

  it('stays on another chat', () => {
    seed(activeCall({ phase: 'calling', connectedAt: null }))

    render(
      <MemoryRouter initialEntries={['/c/C2']}>
        <Routes>
          <Route element={<ChatMain />}>
            <Route path="/c/:conversationId" element={<p>Chat C2</p>} />
          </Route>
        </Routes>
      </MemoryRouter>,
    )

    expect(screen.getByText('Chat C2')).toBeDefined()
    expect(screen.getByText('Calling…')).toBeDefined()
    expect(screen.getByRole('link').getAttribute('href')).toMatch(/\/c\/C1$/)
  })
})
