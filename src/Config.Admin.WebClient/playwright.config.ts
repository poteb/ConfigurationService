import { defineConfig } from '@playwright/test';

// E2E_PORT: run against an own dev server on that port. Without it, a server that already runs on
// 5071 is used, which can be the dev server of another checkout.
declare const process: { env: Record<string, string | undefined> };
const ownPort = process.env.E2E_PORT;
const port = Number(ownPort ?? 5071);

export default defineConfig({
	testDir: 'e2e',
	timeout: 30_000,
	// The first page of a new dev server is compiled on request, which can take more than 5 s.
	expect: { timeout: 15_000 },
	use: {
		baseURL: `http://localhost:${port}`
	},
	webServer: {
		command: `npm run dev -- --port ${port}`,
		port,
		reuseExistingServer: !ownPort,
		timeout: 120_000
	}
});
