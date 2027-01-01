import { act, cleanup, render, screen } from '@testing-library/react'
import { MemoryRouter, Route, Routes } from 'react-router-dom'
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import OpenChatListener from './OpenChatListener.tsx'

describe('OpenChatListener', () => {
  let worker: EventTarget & { startMessages: () => void }

  beforeEach(() => {
    worker = Object.assign(new EventTarget(), { startMessages: vi.fn() })
    Object.defineProperty(navigator, 'serviceWorker', { value: worker, configurable: true })
  })

  afterEach(() => {
    cleanup()
    Reflect.deleteProperty(navigator, 'serviceWorker')
  })

  function renderApp() {
    render(
      <MemoryRouter initialEntries={['/']}>
        <OpenChatListener />
        <Routes>
          <Route path="/" element={<p>home</p>} />
          <Route path="/c/:conversationId" element={<p>chat</p>} />
        </Routes>
      </MemoryRouter>,
    )
  }

  const post = (data: unknown) => act(() => void worker.dispatchEvent(new MessageEvent('message', { data })))

  it('the open-chat message navigates', async () => {
    renderApp()

    post({ type: 'open-chat', url: '/c/C1' })

    expect(await screen.findByText('chat')).toBeDefined()
  })

  it('ignores a url that leaves the app', () => {
    renderApp()

    post({ type: 'open-chat', url: '//test.test/c/C1' })

    expect(screen.getByText('home')).toBeDefined()
  })
})
