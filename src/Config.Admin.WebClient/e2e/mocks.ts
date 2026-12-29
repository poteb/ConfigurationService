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
		/** Requests that fail with a 500, as "GET /ApiKeys" or, for one row, "POST /Environments env-1". */
		failing: new Set<string>(),
		/** The writes to Applications, Environments, ApiKeys, Settings and api/users, in order. */
		writes: [] as { request: string; body?: unknown }[],
		/** The server refuses an empty or a taken name of an application or environment (DARK-67). */
		checkNames: true,
		/** GET Applications, in the order of the server: not sorted. */
		applications: [APP],
		/** GET ApiKeys, in the order of the server: not sorted. */
		apiKeys: [{ name: 'dev', key: 'csk_test' }] as MockApiKey[],
		/** The calls that ask for a key, as "show dev" or "copy dev". */
		keyRequests: [] as string[],
		/** When set, the answer with a key waits for it. */
		keyAnswer: undefined as Promise<void> | undefined,
		/** The calls for one API key answer 200 with no body. */
		emptyKeyAnswers: false,
		/** GET DependencyGraph: who references whom. */
		dependencyEdges: [] as MockEdge[],
		/** When set, GET DependencyGraph fails. */
		dependencyGraphFails: false,
		/** How many times GET DependencyGraph was called. */
		dependencyGraphRequests: 0,
		/** `encryptAllJson` in GET Settings. */
		encryptAllJson: false,
		/** GET Environments. */
		environments: [{ id: 'env-1', name: 'Test', agentsMayWrite: false }] as MockEnvironment[],
		/** Bodies of PUT Environments/{id}/color-group, with the id. */
		colorGroupRequests: [] as { id: string; body: unknown }[],
		/** When set, PUT Environments/{id}/color-group fails. */
		colorGroupFails: false,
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

export type MockApiKey = { name: string; key: string };
type MockApiKeyCall = {
	name: string;
	version?: string;
	key?: string;
	newName?: string | null;
	newKey?: string | null;
};
/** Another text for another name or key, and without the key in it. */
const keyVersion = ({ name, key }: MockApiKey) => {
	let hash = 0;
	for (const char of `${name.length}:${name}${key}`) hash = (Math.imul(hash, 31) + char.charCodeAt(0)) | 0;
	return `v${hash}`;
};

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

export type MockEnvironment = { id: string; name: string; agentsMayWrite: boolean; colorGroup?: string };

export type MockEdge = { fromId: string; toId: string; fromName: string; toName: string };

const WORKBENCH_ENVIRONMENTS: MockEnvironment[] = [
	['Development', 'Development'],
	['Autotest', 'Development'],
	['Build', 'Development'],
	['Test01', 'Test'],
	['Test02', 'Test'],
	['Test03', 'Test'],
	['Staging', 'Staging'],
	['Facility_North', 'Production'],
	['Facility_South', 'Production'],
	['Sandbox', 'None'],
	['Training', 'Unknown to this client']
].map(([name, colorGroup]) => ({ id: `env-${name}`, name, agentsMayWrite: false, colorGroup }));

/** A configuration and a secret with 5 sections, all color groups and many uncovered applications. */
export function workbenchFixtures() {
	const fixtures = makeFixtures();
	const apps = ['OrderApi', 'TrackingApi', 'RouteService', 'NotificationService'];
	fixtures.applications = [
		...apps,
		...Array.from({ length: 43 }, (_, i) => `Service${String(i + 1).padStart(2, '0')}`)
	].map((name) => ({ id: `app-${name}`, name }));
	fixtures.environments = structuredClone(WORKBENCH_ENVIRONMENTS);
	const items = (prefix: string, names: string[]) =>
		namedItems(names.map((name) => ({ id: `${prefix}-${name}`, name })));
	const json = (host: string, extra = {}) =>
		JSON.stringify(
			{ Host: host, Port: 5671, Password: '$refs:DbPassword#', Retry: '$ref:AppSettings#Conn', ...extra },
			null,
			2
		);
	const sections = [
		{ environments: ['Development', 'Autotest', 'Build'], applications: apps, json: json('mq-dev') },
		{ environments: ['Test01', 'Test02', 'Test03'], applications: apps, json: json('mq-test') },
		{ environments: ['Staging'], applications: apps.slice(0, 2), json: json('mq-staging') },
		{
			environments: ['Staging', 'Test01'],
			applications: apps.slice(2),
			json: json('mq-both', { Extra: '$ref:MissingConfig#' })
		},
		{ environments: ['Facility_North', 'Facility_South'], applications: ['RouteService'], json: json('mq-prod') }
	].map((s, i) => ({
		id: `sec-${i + 1}`,
		json: s.json,
		value: `value-${i + 1}`,
		valueType: '',
		createdUtc: '2026-11-11T10:15:00Z',
		isActive: true,
		deleted: false,
		isJsonEncrypted: false,
		applications: items('app', s.applications),
		environments: items('env', s.environments)
	}));
	const header = {
		createdUtc: '2026-11-11T10:15:00Z',
		updateUtc: '2026-12-18T13:02:00Z',
		deleted: false,
		isActive: true
	};
	fixtures.configurations.push({
		...header,
		id: 'cfg-broker',
		name: 'MessageBroker',
		isJsonEncrypted: false,
		configurations: sections.map((s) => ({ ...s, headerId: 'cfg-broker' }))
	});
	fixtures.secrets.push({
		...header,
		id: 'secret-broker',
		name: 'BrokerPassword',
		secrets: sections.map((s) => ({ ...s, headerId: 'secret-broker' }))
	});
	fixtures.secrets.push({ ...header, id: 'secret-unused', name: 'UnusedSecret', secrets: [] });
	for (const configuration of fixtures.configurations)
		if (configuration.id !== 'cfg-broker')
			configuration.configurations[0].json = '{"Password":"$refs:BrokerPassword#"}';
	// As the server: one edge per configuration and target, and for a secret as the JSON above says.
	fixtures.dependencyEdges = [
		...['OrderPipeline', 'TrackingIngest', 'RouteSync'].map((name) => ({
			fromId: `cfg-${name}`,
			fromName: name,
			toId: 'cfg-broker',
			toName: 'MessageBroker'
		})),
		{ fromId: 'cfg-broker', fromName: 'MessageBroker', toId: 'secret-1', toName: 'DbPassword' },
		{ fromId: 'cfg-database', fromName: 'Database', toId: 'secret-broker', toName: 'BrokerPassword' },
		{ fromId: 'cfg-appsettings', fromName: 'AppSettings', toId: 'secret-broker', toName: 'BrokerPassword' }
	];
	fixtures.revisions = {
		current: { version: 14, updatedUtc: '2026-12-18T13:02:00Z', updatedBy: 'anna', changeNote: null },
		entries: []
	};
	return fixtures;
}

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

		if (fixtures.failing.has(`${method} ${path}`)) return json({ detail: 'failed' }, 500);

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
		// As UsersController.cs: the rules, and the order by name.
		if (path.startsWith('/api/users/')) {
			const { users, invites } = fixtures.users;
			const refuse = (message: string) => json({ errors: [message] }, 400);
			const same = (a: string, b: string) => a.toLowerCase() === b.toLowerCase();
			const body = route.request().postDataJSON() as { username: string; role: string } | null;
			fixtures.writes.push({ request: `${method} ${path}${url.search}`, body: body ?? undefined });
			const validRole = body?.role === 'Admin' || body?.role === 'User';
			const link = () => json({ token: 'link-token', expiresUtc: daysFromNow(7) });
			if (path === '/api/users/invites' && method === 'POST' && body) {
				if (!validRole) return refuse('Role must be Admin or User.');
				const existing = users.find((u) => same(u.username, body.username));
				if (existing)
					return refuse(
						existing.deleted
							? 'That username belongs to a deleted user. Restore it instead.'
							: 'That username is already taken.'
					);
				fixtures.users.invites = [
					...invites.filter((i) => !same(i.username, body.username)),
					{ username: body.username, role: body.role, createdBy: 'anna', expiresUtc: daysFromNow(7) }
				].toSorted((a, b) => a.username.localeCompare(b.username));
				return link();
			}
			const parts = path.split('/').slice(3).map(decodeURIComponent);
			if (parts[0] === 'invites' && method === 'DELETE') {
				fixtures.users.invites = invites.filter((i) => !same(i.username, parts[1]));
				return json({});
			}
			const user = users.find((u) => same(u.username, parts[0]));
			const lastAdmin =
				user?.role === 'Admin' &&
				users.filter((u) => u.role === 'Admin' && !u.deleted).length === 1;
			if (parts[1] === 'restore' && method === 'POST') {
				if (!user?.deleted) return refuse('No deleted user with that username.');
				user.deleted = false;
				return json({});
			}
			const isReset = parts[1] === 'reset' && method === 'POST';
			if (isReset || (parts[1] === 'role' && method === 'PUT')) {
				if (!isReset && !validRole) return refuse('Role must be Admin or User.');
				if (!user || user.deleted || user.isGuest) return refuse('No active user with that username.');
				if (isReset) return link();
				if (lastAdmin && body?.role !== 'Admin') return refuse('Cannot demote the last admin.');
				user.role = body?.role ?? user.role;
				return json({});
			}
			if (parts.length === 1 && method === 'DELETE') {
				if (!user || user.isGuest) return refuse('No user with that username.');
				if (url.searchParams.get('permanent') === 'true') {
					if (!user.deleted)
						return refuse('Only an already deleted user can be permanently deleted.');
					fixtures.users.users = users.filter((u) => u !== user);
					return json({});
				}
				if (same(user.username, 'anna')) return refuse('You cannot delete yourself.');
				if (user.deleted) return refuse('The user is already deleted.');
				if (lastAdmin) return refuse('Cannot delete the last admin.');
				user.deleted = true;
				return json({});
			}
		}

		if (path === '/Configurations' && method === 'GET')
			return json({ configurations: fixtures.configurations });
		if (path.startsWith('/Configurations/delete/') && method === 'POST') return json({}, 200);
		if (path === '/Configurations' && method === 'POST') {
			if (fixtures.saveErrors) return json({ errors: fixtures.saveErrors }, 400);
			const saved = route.request().postDataJSON() as Fixtures['configurations'][number];
			fixtures.savedConfigurations.push(saved);
			const at = fixtures.configurations.findIndex((c) => c.id === saved.id);
			// As the server: a section that is not in the request stays as it is.
			if (at >= 0)
				fixtures.configurations[at] = {
					...saved,
					configurations: [
						...saved.configurations,
						...fixtures.configurations[at].configurations.filter(
							(old) => !saved.configurations.some((s) => s.id === old.id)
						)
					]
				};
			else fixtures.configurations.push(saved);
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

		if (path === '/Applications' && method === 'GET')
			return json({ applications: fixtures.applications });
		if (path === '/Environments' && method === 'GET')
			return json({ environments: fixtures.environments });
		// As the server: an upsert by id that writes the name only; a delete of an unknown id is also OK.
		// The name rule is that of EntityNames.cs (DARK-67). Before DARK-67 the server checks nothing.
		if (path === '/Applications' || path === '/Environments') {
			const sent = method === 'POST' ? (route.request().postDataJSON() as { id: string; name: string }) : null;
			const id = sent?.id ?? url.searchParams.get('id') ?? '';
			const request = `${method} ${path} ${id}`;
			if (fixtures.failing.has(request)) return json({ detail: 'failed' }, 500);
			fixtures.writes.push({ request, body: sent ?? undefined });
			const list: { id: string; name: string }[] =
				path === '/Applications' ? fixtures.applications : fixtures.environments;
			const at = list.findIndex((item) => item.id === id);
			if (sent && fixtures.checkNames && list[at]?.name !== sent.name) {
				sent.name = sent.name.trim();
				// As StringComparison.InvariantCultureIgnoreCase, as far as JavaScript can.
				const comparable = (name: string) =>
					name.replace(/\p{Default_Ignorable_Code_Point}/gu, '').normalize('NFC').trim().toUpperCase();
				if (comparable(sent.name) === '') return json({ errors: ['The name must not be empty.'] }, 400);
				const same = (name: string) => comparable(name) === comparable(sent.name);
				const other = list.find((item) => item.id !== id && same(item.name));
				const entity = path === '/Applications' ? 'An application' : 'An environment';
				if (other) return json({ errors: [`${entity} named "${other.name}" already exists.`] }, 409);
			}
			if (!sent) {
				if (at >= 0) list.splice(at, 1);
			} else if (at >= 0) list[at].name = sent.name;
			else if (path === '/Applications') fixtures.applications.push({ id, name: sent.name });
			else
				fixtures.environments.push({ id, name: sent.name, agentsMayWrite: false, colorGroup: 'None' });
			return json({});
		}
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
		const colorGroupMatch = /^\/Environments\/([^/]+)\/color-group$/.exec(path);
		if (colorGroupMatch && method === 'PUT') {
			const body = route.request().postDataJSON() as { value: string };
			fixtures.colorGroupRequests.push({ id: colorGroupMatch[1], body });
			if (fixtures.colorGroupFails) return json({ detail: 'Failed to change the color group.' }, 500);
			const env = fixtures.environments.find((e) => e.id === colorGroupMatch[1]);
			if (!env) return json({}, 404);
			env.colorGroup = body.value;
			return json({});
		}
		if (path === '/Settings' && method === 'GET')
			return json({ settings: { encryptAllJson: fixtures.encryptAllJson } });
		if (path === '/Settings' && method === 'POST') {
			const body = route.request().postDataJSON() as { encryptAllJson: boolean };
			fixtures.writes.push({ request: 'POST /Settings', body });
			fixtures.encryptAllJson = body.encryptAllJson;
			return json({});
		}
		// As the server: names and versions in the list, one call for each key, a refusal for an old version.
		if (path === '/ApiKeys' && method === 'GET')
			return json({ keys: fixtures.apiKeys.map((k) => ({ name: k.name, version: keyVersion(k) })) });
		const keyCall = /^\/ApiKeys\/(show|copy|add|change|delete)$/.exec(path)?.[1];
		if (keyCall && method === 'POST') {
			const body = route.request().postDataJSON() as MockApiKeyCall;
			const row = fixtures.apiKeys.find((k) => k.name === body.name);
			const refused = (status: number, message: string) => json({ errors: [message] }, status);
			const changed = `The API key "${body.name}" was changed or deleted after you loaded it.`;
			if (keyCall === 'show' || keyCall === 'copy') {
				fixtures.keyRequests.push(`${keyCall} ${body.name}`);
				// The key at the time of the request, also when the answer is late.
				const answer = row && { key: row.key, version: keyVersion(row) };
				await fixtures.keyAnswer;
				if (fixtures.emptyKeyAnswers) return json(undefined);
				if (!answer) return refused(404, `The API key "${body.name}" does not exist any more.`);
				return json(answer);
			}
			fixtures.writes.push({ request: `POST ${path}`, body });
			if (keyCall !== 'add' && (!row || keyVersion(row) !== body.version)) return refused(409, changed);
			if (keyCall === 'delete') {
				fixtures.apiKeys = fixtures.apiKeys.filter((k) => k !== row);
				return json(undefined);
			}
			// Only a new or changed name is trimmed and checked; a name or key that is not sent stays.
			let name = keyCall === 'add' ? body.name : (body.newName ?? body.name);
			if (keyCall === 'add' || name !== body.name) {
				name = name.trim();
				if (name === '') return refused(400, 'The name must not be empty.');
				if (name.length > 200) return refused(400, 'The name is too long (at most 200 characters).');
				const same = (k: MockApiKey) => k.name.trim().toUpperCase() === name.toUpperCase();
				const other = fixtures.apiKeys.find((k) => k !== row && same(k));
				if (keyCall === 'add' && row) return refused(409, `An API key named "${row.name}" already exists.`);
				if (other) return refused(409, `An API key named "${other.name}" already exists.`);
			}
			const key = keyCall === 'add' ? body.key : body.newKey;
			if (key != null && key.trim() === '') return refused(400, 'The key must not be empty.');
			if (key != null && Buffer.byteLength(key.trim()) > 367) return refused(400, 'The key is too long.');
			if (keyCall === 'change' && key == null && name === body.name)
				return refused(400, 'There is nothing to change.');
			// The answer only: the write is done.
			const answerOf = (row: MockApiKey) =>
				json(fixtures.emptyKeyAnswers ? undefined : { name: row.name, version: keyVersion(row) });
			const stored = { name, key: key?.trim() ?? row?.key ?? '' };
			if (keyCall === 'add') fixtures.apiKeys.push(stored);
			else fixtures.apiKeys = fixtures.apiKeys.map((k) => (k === row ? stored : k));
			return answerOf(stored);
		}
		if (path === '/DependencyGraph') {
			fixtures.dependencyGraphRequests++;
			if (fixtures.dependencyGraphFails) return json({ detail: 'graph failed' }, 500);
			return json({ vertices: [], edges: fixtures.dependencyEdges });
		}
		if (path === '/Configuration' && method === 'POST') {
			const { inputJson } = route.request().postDataJSON() as { inputJson: string };
			const input = Buffer.from(inputJson, 'base64').toString();
			return json({
				outputJson: Buffer.from('{"resolved":true}').toString('base64'),
				application: 'app-1',
				environment: 'env-1',
				problems: input.includes('MissingConfig') ? ['Reference not found: MissingConfig'] : []
			});
		}

		return json({ error: `unmocked ${method} ${path}` }, 500);
	});
}
