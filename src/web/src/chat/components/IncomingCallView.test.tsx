import { act, cleanup, fireEvent, render, screen } from '@testing-library/react'
import { MemoryRouter, useLocation } from 'react-router-dom'
import { afterEach, beforeEach, describe, expect, it } from 'vitest'
import { activeCall, channelDto, fakeCallController } from '../../test/chatFixtures.ts'
import { setCallController, type CallController } from '../call/callController.ts'
import { emptyChatData, type ActiveCall } from '../model.ts'
import { useChatStore } from '../store/chatStore.ts'
import { channelLoaded } from '../store/reducers/channels.ts'
import IncomingCallView from './IncomingCallView.tsx'

const ringing: Partial<ActiveCall> = { direction: 'incoming', phase: 'ringing', bound: false, connectedAt: null }

function seed(call: ActiveCall, withChannel = true) {
  const base = { ...emptyChatData, me: 'me' }
  const state = withChannel ? channelLoaded(base, channelDto({ conversation_id: 'C1' })) : base
  useChatStore.setState({ ...state, call })
}

function Location() {
  return <p data-testid="location">{useLocation().pathname}</p>
}

function renderView() {
  return render(
    <MemoryRouter>
      <IncomingCallView />
      <Location />
    </MemoryRouter>,
  )
}

describe('IncomingCallView', () => {
  let controller: CallController

  beforeEach(() => {
    controller = fakeCallController()
    setCallController(controller)
  })

  afterEach(() => {
    cleanup()
    setCallController(null)
    useChatStore.getState().reset()
  })

  it("shows an incoming call with the caller's name", () => {
    seed(activeCall(ringing))

    renderView()

    const dialog = screen.getByRole('dialog', { name: 'Incoming voice call' })
    expect(dialog.textContent).toContain('Test User')
    expect(dialog.textContent).toContain('Incoming voice call…')
  })

  it('accepts once', () => {
    seed(activeCall(ringing))
    renderView()

    fireEvent.click(screen.getByRole('button', { name: 'Accept' }))
    fireEvent.click(screen.getByRole('button', { name: 'Accept' }))

    expect(controller.accept).toHaveBeenCalledTimes(1)
    expect((screen.getByRole('button', { name: 'Accept' }) as HTMLButtonElement).disabled).toBe(true)
  })

  it('still declines after accept is pressed', () => {
    seed(activeCall(ringing))
    renderView()
    const accept = () => screen.getByRole('button', { name: 'Accept' }) as HTMLButtonElement
    const decline = () => screen.getByRole('button', { name: 'Decline' }) as HTMLButtonElement

    fireEvent.click(accept())
    expect(accept().disabled).toBe(true)
    expect(decline().disabled).toBe(false)

    fireEvent.click(decline())
    expect(controller.decline).toHaveBeenCalledTimes(1)
    expect(accept().disabled).toBe(true)
    expect(decline().disabled).toBe(true)
  })

  it('declines', () => {
    seed(activeCall(ringing))
    renderView()

    fireEvent.click(screen.getByRole('button', { name: 'Decline' }))

    expect(controller.decline).toHaveBeenCalled()
  })

  it('hides once this tab answers', () => {
    seed(activeCall({ ...ringing, bound: true, phase: 'connecting' }))

    renderView()

    expect(screen.queryByRole('dialog')).toBeNull()
  })

  it('names an unknown caller', () => {
    seed(activeCall(ringing), false)

    renderView()

    expect(screen.getByRole('dialog').textContent).toContain('Unknown caller')
  })

  it("opens the call's chat on accept, so the call stays on screen", () => {
    seed(activeCall(ringing))
    renderView()

    fireEvent.click(screen.getByRole('button', { name: 'Accept' }))

    expect(screen.getByTestId('location').textContent).toBe('/c/C1')
  })

  it('answers again when the same call rings again', () => {
    const call = activeCall(ringing)
    seed(call)
    renderView()
    fireEvent.click(screen.getByRole('button', { name: 'Decline' }))

    act(() => useChatStore.setState({ call: null }))
    act(() => useChatStore.setState({ call }))

    expect((screen.getByRole('button', { name: 'Accept' }) as HTMLButtonElement).disabled).toBe(false)
    expect((screen.getByRole('button', { name: 'Decline' }) as HTMLButtonElement).disabled).toBe(false)
  })

  it("keeps Tab on the dialog's buttons", () => {
    seed(activeCall(ringing))
    renderView()
    const dialog = screen.getByRole('dialog')
    const accept = screen.getByRole('button', { name: 'Accept' })
    const decline = screen.getByRole('button', { name: 'Decline' })
    expect(document.activeElement).toBe(accept)

    fireEvent.keyDown(dialog, { key: 'Tab' })
    expect(document.activeElement).toBe(decline)

    fireEvent.keyDown(dialog, { key: 'Tab', shiftKey: true })
    expect(document.activeElement).toBe(accept)
  })

  it('moves focus to Decline when Accept is pressed', () => {
    seed(activeCall(ringing))
    renderView()

    fireEvent.click(screen.getByRole('button', { name: 'Accept' }))

    expect(document.activeElement).toBe(screen.getByRole('button', { name: 'Decline' }))
  })

  it('returns focus when the call stops ringing', () => {
    seed(activeCall(ringing))
    useChatStore.setState({ call: null })
    render(
      <MemoryRouter>
        <button type="button">Outside</button>
        <IncomingCallView />
      </MemoryRouter>,
    )
    const outside = screen.getByRole('button', { name: 'Outside' })
    outside.focus()

    act(() => useChatStore.setState({ call: activeCall(ringing) }))
    expect(document.activeElement).toBe(screen.getByRole('button', { name: 'Accept' }))

    act(() => useChatStore.setState({ call: null }))
    expect(document.activeElement).toBe(outside)
  })

  it('does nothing on Escape', () => {
    seed(activeCall(ringing))
    renderView()

    fireEvent.keyDown(screen.getByRole('dialog'), { key: 'Escape' })

    expect(controller.accept).not.toHaveBeenCalled()
    expect(controller.decline).not.toHaveBeenCalled()
    expect(screen.getByRole('dialog')).toBeDefined()
  })
})
