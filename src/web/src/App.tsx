import { Navigate, Route, Routes } from 'react-router-dom'
import EmailVerificationPage from './auth/pages/EmailVerificationPage.tsx'
import ForgotPasswordPage from './auth/pages/ForgotPasswordPage.tsx'
import LoginPage from './auth/pages/LoginPage.tsx'
import RegisterPage from './auth/pages/RegisterPage.tsx'
import RequireAuth from './auth/RequireAuth.tsx'
import ResetPasswordPage from './auth/pages/ResetPasswordPage.tsx'
import ChatEmptyState from './chat/components/ChatEmptyState.tsx'
import ChatLayout from './chat/components/ChatLayout.tsx'
import Conversation from './chat/components/Conversation.tsx'
import OpenChatListener from './notifications/OpenChatListener.tsx'

function App() {
  return (
    <>
      <OpenChatListener />
      <Routes>
        <Route path="/login" element={<LoginPage />} />
        <Route path="/register" element={<RegisterPage />} />
        <Route path="/forgot-password" element={<ForgotPasswordPage />} />
        <Route path="/email-verification" element={<EmailVerificationPage />} />
        <Route path="/reset-password" element={<ResetPasswordPage />} />
        <Route element={<RequireAuth />}>
          <Route path="/" element={<ChatLayout />}>
            <Route index element={<ChatEmptyState />} />
            <Route path="c/:conversationId" element={<Conversation />} />
          </Route>
        </Route>
        <Route path="*" element={<Navigate to="/" replace />} />
      </Routes>
    </>
  )
}

export default App
