import { act, cleanup, render, screen } from '@testing-library/react'
import { MemoryRouter } from 'react-router-dom'
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import { activeCall, channelDto, fakeCallController } from '../../test/chatFixtures.ts'
import { setCallController } from '../call/callController.ts'
import { emptyChatData, type ActiveCall } from '../model.ts'
import { useChatStore } from '../store/chatStore.ts'
import { channelLoaded } from '../store/reducers/channels.ts'
import CallReturnBar from './CallReturnBar.tsx'

const START = new Date('2027-01-01T12:00:00Z').getTime()

function seed(call: ActiveCall | null) {
  const state = channelLoaded({ ...emptyChatData, me: 'me' }, channelDto({ conversation_id: 'C1' }))
  useChatStore.setState({ ...state, call })
}

function renderBar() {
  return render(
    <MemoryRouter>
      <CallReturnBar />
    </MemoryRouter>,
  )
}

describe('CallReturnBar', () => {
  beforeEach(() => {
    vi.useFakeTimers()
    vi.setSystemTime(START)
    setCallController(fakeCallController())
  })

  afterEach(() => {
    cleanup()
    setCallController(null)
    useChatStore.getState().reset()
    vi.useRealTimers()
  })

  it('shows nothing without a call', () => {
    seed(null)

    const { container } = renderBar()

    expect(container.innerHTML).toBe('')
  })

  it('shows nothing for a call that is only ringing in', () => {
    seed(activeCall({ direction: 'incoming', phase: 'ringing', bound: false, connectedAt: null }))

    const { container } = renderBar()

    expect(container.innerHTML).toBe('')
  })

  it("links back to the call's chat with the name and status", () => {
    seed(activeCall({ phase: 'calling', connectedAt: null }))

    renderBar()

    const link = screen.getByRole('link')
    expect(link.getAttribute('href')).toBe('/c/C1')
    expect(link.className).toContain('chat-call-return')
    expect(link.textContent).toContain('Test User')
    expect(link.textContent).toContain('Calling…')
    expect(link.textContent).toContain('Return')
  })

  it('counts the connected time', async () => {
    seed(activeCall({ connectedAt: START }))
    renderBar()
    expect(screen.getByRole('link').textContent).toContain('0:00')

    await act(() => vi.advanceTimersByTimeAsync(1_000))

    expect(screen.getByRole('link').textContent).toContain('0:01')
  })

  it('shows the ending, then nothing', () => {
    seed(activeCall({ phase: 'ended', problem: null, outcome: 'declined', durationSeconds: null }))
    const { container } = renderBar()
    expect(screen.getByRole('link').textContent).toContain('Call declined')

    act(() => useChatStore.setState({ call: null }))

    expect(container.innerHTML).toBe('')
  })

  it('hides the phone emoji from screen readers', () => {
    seed(activeCall({ phase: 'calling', connectedAt: null }))
    renderBar()

    const link = screen.getByRole('link')
    expect(link.querySelector('[aria-hidden="true"]')?.textContent).toBe('📞')
    expect(link.textContent).toContain('📞')
    expect(screen.queryByRole('link', { name: /📞/ })).toBeNull()
  })
})
