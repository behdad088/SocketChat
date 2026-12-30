import { useAuth } from '../auth/AuthContext.tsx'
import EnableNotificationsButton from '../notifications/EnableNotificationsButton.tsx'

function HomePage() {
  const { email, logout } = useAuth()

  return (
    <div>
      <h1>Hello World</h1>
      {email && <p>Signed in as {email}</p>}
      <EnableNotificationsButton />
      <button type="button" onClick={() => void logout()}>
        Sign out
      </button>
    </div>
  )
}

export default HomePage
