import {
  createContext,
  useCallback,
  useContext,
  useEffect,
  useMemo,
  useRef,
  useState,
  type ReactNode,
} from 'react'
import { endSessionInThisTab, onSessionExpired } from './api/authFetch.ts'
import { watchOtherTabs } from './api/crossTab.ts'
import { login as requestLogin, revoke } from './api/identityApi.ts'
import {
  clearTokens,
  loadEmail,
  loadTokens,
  saveEmail,
  saveTokens,
} from './api/tokenStore.ts'
import { userIdFromToken } from './api/tokenClaims.ts'
import {
  disableNotifications,
  unsubscribeLocally,
} from '../notifications/notifications.ts'
import { useChatStore } from '../chat/store/chatStore.ts'

interface AuthContextValue {
  isAuthenticated: boolean
  email: string | null
  userId: string | null
  login: (email: string, password: string) => Promise<void>
  logout: () => Promise<void>
}

function currentUserId(): string | null {
  const tokens = loadTokens()
  return tokens ? userIdFromToken(tokens.accessToken) : null
}

const AuthContext = createContext<AuthContextValue | null>(null)

export function AuthProvider({ children }: { children: ReactNode }) {
  const [email, setEmail] = useState<string | null>(() =>
    loadTokens() ? loadEmail() : null,
  )
  const [userId, setUserId] = useState<string | null>(() =>
    currentUserId(),
  )
  const isAuthenticated = userId !== null
  const userIdRef = useRef(userId)
  useEffect(() => {
    userIdRef.current = userId
  }, [userId])

  useEffect(
    () =>
      onSessionExpired(() => {
        // Whoever signs in next on this browser must not see this user's messages.
        void unsubscribeLocally()
        useChatStore.getState().reset()
        setUserId(null)
        setEmail(null)
      }),
    [],
  )

  useEffect(
    () =>
      // Not read from localStorage: by the time the event fires it holds the other tab's token.
      watchOtherTabs(() => userIdRef.current, {
        onSignedOut: endSessionInThisTab,
        // A fresh page load starts every store and connection as the new user.
        onUserChanged: () => window.location.assign('/'),
      }),
    [],
  )

  const login = useCallback(async (userEmail: string, password: string) => {
    const tokens = await requestLogin(userEmail, password)
    saveTokens(tokens)
    saveEmail(userEmail)
    setEmail(userEmail)
    setUserId(userIdFromToken(tokens.accessToken))
  }, [])

  const logout = useCallback(async () => {
    // Needs the access token, so it runs before the tokens are cleared.
    await disableNotifications()
    useChatStore.getState().reset()
    const tokens = loadTokens()
    clearTokens()
    setUserId(null)
    setEmail(null)
    if (tokens) await revoke(tokens.refreshToken)
  }, [])

  const value = useMemo(
    () => ({ isAuthenticated, email, userId, login, logout }),
    [isAuthenticated, email, userId, login, logout],
  )

  return <AuthContext.Provider value={value}>{children}</AuthContext.Provider>
}

export function useAuth(): AuthContextValue {
  const context = useContext(AuthContext)
  if (!context) throw new Error('useAuth must be used within AuthProvider')
  return context
}
