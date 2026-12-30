import { afterEach, describe, expect, it, vi } from 'vitest'
import { fakeJwt } from '../../test/jwt.ts'
import { watchOtherTabs } from './crossTab.ts'

function storageChange(key: string, newValue: string | null) {
  window.dispatchEvent(new StorageEvent('storage', { key, newValue }))
}

describe('watchOtherTabs', () => {
  const onSignedOut = vi.fn()
  const onUserChanged = vi.fn()
  let stop = () => {}

  afterEach(() => {
    stop()
    vi.clearAllMocks()
  })

  function watch() {
    stop = watchOtherTabs(() => 'u1', { onSignedOut, onUserChanged })
  }

  it('reports a sign-out when another tab clears the tokens', () => {
    watch()
    storageChange('access_token', null)
    expect(onSignedOut).toHaveBeenCalledOnce()
    expect(onUserChanged).not.toHaveBeenCalled()
  })

  it('reports a user change when another tab stores a token for someone else', () => {
    watch()
    storageChange('access_token', fakeJwt({ sub: 'u2' }))
    expect(onUserChanged).toHaveBeenCalledOnce()
    expect(onSignedOut).not.toHaveBeenCalled()
  })

  it('ignores a refreshed token for the same user', () => {
    watch()
    storageChange('access_token', fakeJwt({ sub: 'u1' }))
    expect(onSignedOut).not.toHaveBeenCalled()
    expect(onUserChanged).not.toHaveBeenCalled()
  })

  it('ignores other keys', () => {
    watch()
    storageChange('refresh_token', null)
    expect(onSignedOut).not.toHaveBeenCalled()
  })

  it('stops listening once stopped', () => {
    watch()
    stop()
    storageChange('access_token', null)
    expect(onSignedOut).not.toHaveBeenCalled()
  })
})
