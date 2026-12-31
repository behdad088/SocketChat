import { cleanup, render, screen } from '@testing-library/react'
import { afterEach, describe, expect, it } from 'vitest'
import EmojiPanel from './EmojiPanel.tsx'

describe('EmojiPanel', () => {
  afterEach(cleanup)

  it('renders the emoji picker with its search box', () => {
    render(<EmojiPanel onPick={() => {}} />)

    expect(screen.getByRole('textbox')).toBeDefined()
  })
})
