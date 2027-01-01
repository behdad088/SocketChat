import { loadEnv } from 'vite'
import { configDefaults, defineConfig } from 'vitest/config'
import react from '@vitejs/plugin-react'

// https://vite.dev/config/
export default defineConfig(({ mode }) => {
  const env = loadEnv(mode, process.cwd(), '')
  // Identity.API — https://localhost:7063 in docker compose, :5007 via dotnet run
  const identityUrl = env.VITE_IDENTITY_PROXY_TARGET ?? 'https://localhost:7063'
  const identityProxy = {
    target: identityUrl,
    changeOrigin: true,
    // dev certificate is self-signed
    secure: false,
  }

  // Chat.API — https://localhost:7064 in docker compose
  const chatProxy = {
    target: env.VITE_CHAT_PROXY_TARGET ?? 'https://localhost:7064',
    changeOrigin: true,
    secure: false,
  }

  return {
    plugins: [react()],
    server: {
      proxy: {
        '/connect': identityProxy,
        '/api': identityProxy,
        '/v1/chat': chatProxy,
        '/hubs/chat': { ...chatProxy, ws: true },
      },
    },
    test: {
      environment: 'jsdom',
      // Playwright's tests in e2e/ run against the Docker stack with `npm run e2e`.
      exclude: [...configDefaults.exclude, 'e2e/**'],
      // Node 25's built-in localStorage has no methods without --localstorage-file and hides jsdom's.
      execArgv: ['--no-experimental-webstorage'],
    },
  }
})
