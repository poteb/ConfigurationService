import type { Page } from '@playwright/test';

const APP = { id: 'app-1', name: 'DemoApp' };
const ENV = { id: 'env-1', name: 'Test' };

const namedItems = (items: { id: string; name: string }[]) =>
	JSON.stringify(items.map((i) => ({ Id: i.id, Name: i.name, IsDeleted: false, IsSelected: false })));

export function makeFixtures() {
	return {
		configurations: [
			{
				id: 'cfg-database',
				name: 'Database',
				createdUtc: '2026-01-01T00:00:00Z',
				updateUtc: '2026-01-01T00:00:00Z',
				deleted: false,
				isActive: true,
				isJsonEncrypted: false,
				configurations: [
					{
						headerId: 'cfg-database',
						id: 'sec-1',
						json: '{"Host":"db01"}',
						createdUtc: '2026-01-01T00:00:00Z',
						isActive: true,
						deleted: false,
						isJsonEncrypted: false,
						applications: namedItems([APP]),
						environments: namedItems([ENV])
					}
				]
			},
			{
				id: 'cfg-appsettings',
				name: 'AppSettings',
				createdUtc: '2026-01-01T00:00:00Z',
				updateUtc: '2026-01-01T00:00:00Z',
				deleted: false,
				isActive: true,
				isJsonEncrypted: false,
				configurations: [
					{
						headerId: 'cfg-appsettings',
						id: 'sec-2',
						json: '{"Conn":"$ref:Database#Host"}',
						createdUtc: '2026-01-01T00:00:00Z',
						isActive: true,
						deleted: false,
						isJsonEncrypted: false,
						applications: namedItems([APP]),
						environments: namedItems([ENV])
					}
				]
			}
		],
		secrets: [
			{
				id: 'secret-1',
				name: 'DbPassword',
				createdUtc: '2026-01-01T00:00:00Z',
				updateUtc: '2026-01-01T00:00:00Z',
				deleted: false,
				isActive: true,
				secrets: [
					{
						headerId: 'secret-1',
						id: 'ssec-1',
						value: 'hunter2',
						valueType: '',
						createdUtc: '2026-01-01T00:00:00Z',
						isActive: true,
						deleted: false,
						applications: namedItems([APP]),
						environments: namedItems([ENV])
					}
				]
			}
		],
		savedConfigurations: [] as unknown[],
		savedSecrets: [] as unknown[],
		/** When set, POST Configurations fails with these error messages. */
		saveErrors: null as string[] | null,
		/** Users created via guest first-user or invite redemption. */
		createdUsers: [] as unknown[],
		/** `mcpEnabled` in GET api/auth/provider (shows the Access tokens page). */
		mcpEnabled: false,
		/** The session user's own Personal Access Tokens (GET api/tokens). */
		tokens: [] as MockToken[],
		/** Other users' tokens, shown in GET api/tokens/all next to the own ones. */
		otherUsersTokens: [] as MockAdminToken[],
		/** Token values the mock API has returned, in order. */
		issuedTokenValues: [] as string[],
		/** GET Environments. */
		environments: [{ id: 'env-1', name: 'Test', agentsMayWrite: false }] as MockEnvironment[],
		/** Bodies of PUT Environments/{id}/agents-may-write, with the id. */
		agentsMayWriteRequests: [] as { id: string; body: unknown }[],
		/** GET Configurations/{id}/revisions (any id); null answers 404. */
		revisions: null as MockRevisions | null,
		/** How many times GET Configurations/{id}/revisions was called. */
		revisionsRequests: 0,
		/** POST Configurations/{id}/revert/preview answer. */
		revertPreview: { status: 200, body: {} as unknown },
		/** Bodies of POST Configurations/{id}/revert/preview, with the id. */
		revertPreviewRequests: [] as { id: string; body: unknown }[],
		/** POST Configurations/revert/apply answer. */
		revertApply: { status: 200, body: { version: 5 } as unknown },
		/** Bodies of POST Configurations/revert/apply. */
		revertApplyRequests: [] as unknown[],
		/** GET api/users. */
		users: { users: [] as MockUser[], invites: [] as MockInvite[] },
		/** POST Configurations/history (section History, any section) answer, as `history`. */
		sectionHistory: [] as MockSectionHistoryEntry[]
	};
}

export type MockUser = {
	id: string;
	username: string;
	role: string;
	deleted: boolean;
	isGuest: boolean;
	createdUtc: string;
	lastLoginUtc: string | null;
};

export type MockInvite = { username: string; role: string; createdBy: string; expiresUtc: string };

export type MockSectionHistoryEntry = {
	createdUtc: string;
	json: string;
	applications: string;
	environments: string;
	/** DARK-50: the author and the change note of the state the entry holds. */
	updatedBy?: string | null;
	changeNote?: string | null;
	/** Other section fields (headerId, id, flags) as the API sends them. */
	[key: string]: unknown;
};

export type MockEnvironment = { id: string; name: string; agentsMayWrite: boolean };

export type MockRevisions = {
	current: { version: number; updatedUtc: string; updatedBy: string; changeNote: string | null };
	entries: {
		historyId: number;
		savedUtc: string | null;
		replacedUtc: string;
		updatedBy: string;
		changeNote: string | null;
	}[];
};

export type MockToken = {
	id: string;
	name: string;
	scope: string;
	createdUtc: string;
	expiresUtc: string;
	lastUsedUtc: string | null;
};

export type MockAdminToken = { id: string; name: string; owner: string; lastUsedUtc: string | null };

const daysFromNow = (days: number) => new Date(Date.now() + days * 86_400_000).toISOString();

export type Fixtures = ReturnType<typeof makeFixtures>;

const sessionResponse = (username: string, role: string, isGuest: boolean) => ({
	token: 'e2e-token',
	expiresUtc: new Date(Date.now() + 8 * 60 * 60 * 1000).toISOString(),
	username,
	role,
	isGuest
});

/** Puts a valid session in localStorage before the app boots. */
export async function seedSession(
	page: Page,
	{ username = 'anna', role = 'Admin', isGuest = false } = {}
) {
	await page.addInitScript(
		(session) => localStorage.setItem('configservice.session', JSON.stringify(session)),
		sessionResponse(username, role, isGuest)
	);
}

/** Intercepts every Admin API call the client makes. */
export async function mockAdminApi(page: Page, fixtures: Fixtures) {
	await page.route('**/localhost:34246/**', async (route) => {
		const url = new URL(route.request().url());
		const method = route.request().method();
		const path = url.pathname;
		const json = (body: unknown, status = 200) =>
			route.fulfill({
				status,
				contentType: 'application/json',
				headers: { 'Access-Control-Allow-Origin': '*', 'Access-Control-Allow-Headers': '*' },
				body: JSON.stringify(body)
			});

		if (method === 'OPTIONS') {
			return route.fulfill({
				status: 204,
				headers: {
					'Access-Control-Allow-Origin': '*',
					'Access-Control-Allow-Methods': 'GET,POST,PUT,DELETE,OPTIONS',
					'Access-Control-Allow-Headers': '*'
				}
			});
		}

		// Auth endpoints
		if (path === '/api/auth/provider')
			return json({ type: 'local', mcpEnabled: fixtures.mcpEnabled });

		// Personal Access Tokens (owner is the seeded session user, "anna").
		if (path === '/api/tokens' && method === 'GET') return json(fixtures.tokens);
		if (path === '/api/tokens/all' && method === 'GET')
			return json([
				...fixtures.tokens.map((t) => ({
					id: t.id,
					name: t.name,
					owner: 'anna',
					lastUsedUtc: t.lastUsedUtc
				})),
				...fixtures.otherUsersTokens
			]);
		if (path === '/api/tokens' && method === 'POST') {
			const body = route.request().postDataJSON() as {
				name: string;
				scope: string;
				expiresInDays: number;
			};
			if (fixtures.tokens.some((t) => t.name.toLowerCase() === body.name.toLowerCase()))
				return json({ errors: ['A token with this name already exists.'] }, 409);
			const id = `tok-${fixtures.tokens.length + 1}-${Date.now()}`;
			const token: MockToken = {
				id,
				name: body.name,
				scope: body.scope,
				createdUtc: new Date().toISOString(),
				expiresUtc: daysFromNow(body.expiresInDays),
				lastUsedUtc: null
			};
			fixtures.tokens.push(token);
			const value = `cpat_created_${fixtures.issuedTokenValues.length + 1}`;
			fixtures.issuedTokenValues.push(value);
			return json({ id, name: token.name, scope: token.scope, expiresUtc: token.expiresUtc, token: value });
		}
		const regenMatch = /^\/api\/tokens\/([^/]+)\/regenerate$/.exec(path);
		if (regenMatch && method === 'POST') {
			const token = fixtures.tokens.find((t) => t.id === regenMatch[1]);
			if (!token) return json({}, 404);
			const body = route.request().postDataJSON() as { expiresInDays: number };
			token.expiresUtc = daysFromNow(body.expiresInDays);
			const value = `cpat_regenerated_${fixtures.issuedTokenValues.length + 1}`;
			fixtures.issuedTokenValues.push(value);
			return json({ expiresUtc: token.expiresUtc, token: value });
		}
		const tokenMatch = /^\/api\/tokens\/([^/]+)$/.exec(path);
		if (tokenMatch && method === 'DELETE') {
			const id = tokenMatch[1];
			const before = fixtures.tokens.length + fixtures.otherUsersTokens.length;
			fixtures.tokens = fixtures.tokens.filter((t) => t.id !== id);
			fixtures.otherUsersTokens = fixtures.otherUsersTokens.filter((t) => t.id !== id);
			const after = fixtures.tokens.length + fixtures.otherUsersTokens.length;
			return before === after ? json({}, 404) : json({});
		}

		if (path === '/api/auth/login' && method === 'POST') {
			const body = route.request().postDataJSON() as { username: string; password: string };
			if (body.username === 'guest' && body.password === 'guest')
				return json(sessionResponse('guest', 'Admin', true));
			if (body.password === 'wrong') return json(null, 401);
			return json(sessionResponse(body.username, 'Admin', false));
		}
		if (path === '/api/auth/redeem' && method === 'POST') {
			const body = route.request().postDataJSON() as { token: string };
			if (body.token !== 'valid-invite')
				return json({ errors: ['The link is invalid or has expired.'] }, 400);
			return json(sessionResponse('invitee', 'User', false));
		}
		if (path === '/api/auth/logout' && method === 'POST') return json({});
		if (path === '/api/users' && method === 'POST') {
			const body = route.request().postDataJSON() as { username: string };
			fixtures.createdUsers.push(body);
			return json(sessionResponse(body.username, 'Admin', false));
		}
		if (path === '/api/users' && method === 'GET') return json(fixtures.users);

		if (path === '/Configurations' && method === 'GET')
			return json({ configurations: fixtures.configurations });
		if (path.startsWith('/Configurations/delete/') && method === 'POST') return json({}, 200);
		if (path === '/Configurations' && method === 'POST') {
			if (fixtures.saveErrors) return json({ errors: fixtures.saveErrors }, 400);
			fixtures.savedConfigurations.push(route.request().postDataJSON());
			return json({});
		}
		if (path === '/Configurations/headerhistory' && method === 'POST')
			return json({ headers: [] });
		if (path === '/Configurations/history' && method === 'POST')
			return json({ history: fixtures.sectionHistory });
		if (path === '/Configurations/revert/apply' && method === 'POST') {
			fixtures.revertApplyRequests.push(route.request().postDataJSON());
			return json(fixtures.revertApply.body, fixtures.revertApply.status);
		}
		const revisionsMatch = /^\/Configurations\/([^/]+)\/revisions$/.exec(path);
		if (revisionsMatch && method === 'GET') {
			fixtures.revisionsRequests++;
			return fixtures.revisions ? json(fixtures.revisions) : json({}, 404);
		}
		const previewMatch = /^\/Configurations\/([^/]+)\/revert\/preview$/.exec(path);
		if (previewMatch && method === 'POST') {
			fixtures.revertPreviewRequests.push({
				id: previewMatch[1],
				body: route.request().postDataJSON()
			});
			return json(fixtures.revertPreview.body, fixtures.revertPreview.status);
		}
		const configMatch = /^\/Configurations\/([^/]+)$/.exec(path);
		if (configMatch && method === 'GET') {
			const found = fixtures.configurations.find((c) => c.id === configMatch[1]);
			return found ? json({ configuration: found }) : json({}, 404);
		}

		if (path === '/Secrets' && method === 'GET') return json({ secrets: fixtures.secrets });
		if (path === '/Secrets' && method === 'POST') {
			fixtures.savedSecrets.push(route.request().postDataJSON());
			return json({});
		}
		if (path === '/Secrets' && method === 'DELETE') return json({});
		const secretMatch = /^\/Secrets\/([^/]+)$/.exec(path);
		if (secretMatch && method === 'GET') {
			const found = fixtures.secrets.find((s) => s.id === secretMatch[1]);
			return found ? json({ secret: found }) : json({}, 404);
		}

		if (path === '/Applications') return json({ applications: [{ id: 'app-1', name: 'DemoApp' }] });
		if (path === '/Environments' && method === 'GET')
			return json({ environments: fixtures.environments });
		if (path === '/Environments') return json({});
		const agentsMatch = /^\/Environments\/([^/]+)\/agents-may-write$/.exec(path);
		if (agentsMatch && method === 'PUT') {
			const body = route.request().postDataJSON() as { value: boolean };
			fixtures.agentsMayWriteRequests.push({ id: agentsMatch[1], body });
			const env = fixtures.environments.find((e) => e.id === agentsMatch[1]);
			if (!env) return json({}, 404);
			env.agentsMayWrite = body.value;
			return route.fulfill({
				status: 200,
				headers: { 'Access-Control-Allow-Origin': '*', 'Access-Control-Allow-Headers': '*' },
				body: ''
			});
		}
		if (path === '/Settings' && method === 'GET')
			return json({ settings: { encryptAllJson: false } });
		if (path === '/Settings' && method === 'POST') return json({});
		if (path === '/ApiKeys' && method === 'GET')
			return json({ apiKeys: { keys: [{ name: 'dev', key: 'csk_test' }] } });
		if (path === '/ApiKeys' && method === 'POST') return json({});
		if (path === '/DependencyGraph') return json({ vertices: [], edges: [] });
		if (path === '/Configuration' && method === 'POST') {
			return json({
				outputJson: Buffer.from('{"resolved":true}').toString('base64'),
				application: 'app-1',
				environment: 'env-1',
				problems: []
			});
		}

		return json({ error: `unmocked ${method} ${path}` }, 500);
	});
}
