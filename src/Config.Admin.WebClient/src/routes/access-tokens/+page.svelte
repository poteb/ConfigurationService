<script lang="ts">
	import { Button } from '#lib/components/ui/button/index.js';
	import { Input } from '#lib/components/ui/input/index.js';
	import { Label } from '#lib/components/ui/label/index.js';
	import * as Dialog from '#lib/components/ui/dialog/index.js';
	import * as Table from '#lib/components/ui/table/index.js';
	import * as Tabs from '#lib/components/ui/tabs/index.js';
	import AdminPage from '#lib/components/AdminPage.svelte';
	import LoadFailed from '#lib/components/LoadFailed.svelte';
	import ConfirmDialog from '#lib/components/dialogs/ConfirmDialog.svelte';
	import DateTime from '#lib/components/DateTime.svelte';
	import TokenValueDialog from '#lib/components/dialogs/TokenValueDialog.svelte';
	import {
		createToken,
		listAllTokens,
		listTokens,
		regenerateToken,
		revokeToken,
		type AdminTokenInfo,
		type TokenInfo,
		type TokenScope
	} from '#lib/api/tokensApi.js';
	import {
		DEFAULT_EXPIRY_DAYS,
		MAX_EXPIRY_DAYS,
		README_CONNECT_AGENT_URL,
		claudeMcpAddCommand,
		isExpired,
		validateExpiryDays,
		validateTokenName
	} from '#lib/tokens/tokens.js';
	import { isAdmin } from '#lib/auth/session.svelte.js';
	import { getRuntimeConfig } from '#lib/runtime-config.js';
	import { loadProvider, provider } from '#lib/stores/provider.svelte.js';
	import { createPageState } from '#lib/pageState.svelte.js';

	const admin = isAdmin();
	const mcpCommand = claudeMcpAddCommand(getRuntimeConfig().adminApiUrl);

	// Each tab has its own load, so one that fails does not hide the other.
	const minePage = createPageState();
	const allPage = createPageState();
	let writeError = $state('');
	// A failed first load shows in its tab, all other errors in the top bar.
	const barError = $derived(
		[...new Set([writeError, ...[minePage, allPage].map((p) => (p.load === 'ready' ? p.error : ''))])]
			.filter(Boolean)
			.join('\n')
	);

	let tab = $state('mine');
	let mine = $state<TokenInfo[]>([]);
	let all = $state<AdminTokenInfo[]>([]);
	let now = $state(new Date());

	let valueDialog: TokenValueDialog;

	// Create dialog
	let createOpen = $state(false);
	let createName = $state('');
	let createScope = $state<TokenScope>('read');
	let createDays = $state(DEFAULT_EXPIRY_DAYS);
	let createError = $state('');
	let createBusy = $state(false);

	// Regenerate dialog
	let regenTarget = $state<TokenInfo | null>(null);
	let regenOpen = $state(false);
	let regenDays = $state(DEFAULT_EXPIRY_DAYS);
	let regenError = $state('');
	let regenBusy = $state(false);

	// Revoke confirmation (own or any token)
	let revokeTarget = $state<{ id: string; name: string; owner?: string } | null>(null);
	let revokeOpen = $state(false);

	const loadMine = () =>
		minePage.run(async () => {
			const result = await listTokens();
			if (!result.ok) return result.error.message;
			now = new Date();
			mine = result.value ?? [];
			return '';
		});

	const loadAll = () =>
		allPage.run(async () => {
			const result = await listAllTokens();
			if (!result.ok) return result.error.message;
			all = result.value ?? [];
			return '';
		});

	const reload = () => Promise.all([loadMine(), admin ? loadAll() : null]);

	// Wait for the provider: direct navigation must not call the token API when MCP is off.
	loadProvider().then(() => {
		if (provider.mcpEnabled) void reload();
	});

	function openCreate() {
		createName = '';
		createScope = 'read';
		createDays = DEFAULT_EXPIRY_DAYS;
		createError = '';
		createOpen = true;
	}

	async function submitCreate(event: SubmitEvent) {
		event.preventDefault();
		createError = validateTokenName(createName) ?? validateExpiryDays(createDays) ?? '';
		if (createError) return;
		createBusy = true;
		const result = await createToken({
			name: createName.trim(),
			scope: createScope,
			expiresInDays: createDays
		});
		createBusy = false;
		if (!result.ok) {
			createError =
				result.error.status === 409 ? 'A token with this name exists.' : result.error.message;
			return;
		}
		createOpen = false;
		writeError = '';
		tab = 'mine';
		valueDialog.show(`Token "${result.value.name}" created`, result.value.token);
		await reload();
	}

	function openRegenerate(token: TokenInfo) {
		regenTarget = token;
		regenDays = DEFAULT_EXPIRY_DAYS;
		regenError = '';
		regenOpen = true;
	}

	async function submitRegenerate(event: SubmitEvent) {
		event.preventDefault();
		if (!regenTarget) return;
		regenError = validateExpiryDays(regenDays) ?? '';
		if (regenError) return;
		regenBusy = true;
		const target = regenTarget;
		const result = await regenerateToken(target.id, regenDays);
		regenBusy = false;
		if (!result.ok) {
			regenError = result.error.message;
			return;
		}
		regenOpen = false;
		writeError = '';
		valueDialog.show(`Token "${target.name}" regenerated`, result.value.token);
		await reload();
	}

	function askRevoke(target: { id: string; name: string; owner?: string }) {
		revokeTarget = target;
		revokeOpen = true;
	}

	async function confirmRevoke() {
		if (!revokeTarget) return;
		const result = await revokeToken(revokeTarget.id);
		revokeTarget = null;
		writeError = result.ok ? '' : `The token was not revoked. ${result.error.message}`;
		await reload();
	}

	const revokeMessage = $derived(
		revokeTarget
			? revokeTarget.owner
				? `Revoke the token "${revokeTarget.name}" of ${revokeTarget.owner}? Agents that use it stop working at once.`
				: `Revoke the token "${revokeTarget.name}"? Agents that use it stop working at once.`
			: ''
	);
</script>

<svelte:head><title>Access tokens</title></svelte:head>

<AdminPage
	title="Access tokens"
	page={{ load: provider.loaded ? 'ready' : 'loading', busy: minePage.busy || allPage.busy, error: barError }}
	onReload={reload}
>
	{#snippet actions()}
		{#if provider.loaded && provider.mcpEnabled}
			<Button size="lg" onclick={openCreate}>Create token</Button>
		{/if}
	{/snippet}

	{#if !provider.mcpEnabled}
		<p class="text-muted-foreground">Agent access is not enabled on this server.</p>
	{:else}
		<div class="mb-5 space-y-2 rounded-sm bg-muted p-4">
			<h2 class="font-semibold">Connect an AI agent</h2>
			<p>Create a token, then add the server to Claude Code with the token in the header:</p>
			<pre class="overflow-x-auto rounded-sm font-mono text-xs"><code>{mcpCommand}</code></pre>
			<p class="text-muted-foreground">
				See the README:
				<a
					href={README_CONNECT_AGENT_URL}
					target="_blank"
					rel="noopener noreferrer"
					class="text-link underline underline-offset-3">Connect an AI agent</a
				>.
			</p>
		</div>

		<Tabs.Root bind:value={tab}>
			<Tabs.List>
				<Tabs.Trigger value="mine">My tokens</Tabs.Trigger>
				{#if admin}
					<Tabs.Trigger value="all">All users</Tabs.Trigger>
				{/if}
			</Tabs.List>

			<Tabs.Content value="mine" class="space-y-4">
				{#if minePage.load === 'failed'}
					<LoadFailed message={minePage.error} onRetry={loadMine} />
				{:else if minePage.load === 'loading'}
					<p class="text-muted-foreground">Loading…</p>
				{:else if mine.length === 0}
					<p class="text-muted-foreground">You have no access tokens.</p>
				{:else}
					<Table.Root>
						<Table.Header>
							<Table.Row>
								<Table.Head>Name</Table.Head>
								<Table.Head>Scope</Table.Head>
								<Table.Head>Expires</Table.Head>
								<Table.Head>Last used</Table.Head>
								<Table.Head class="text-right">Actions</Table.Head>
							</Table.Row>
						</Table.Header>
						<Table.Body>
							{#each mine as token (token.id)}
								<Table.Row>
									<Table.Cell class="font-semibold">{token.name}</Table.Cell>
									<Table.Cell>{token.scope}</Table.Cell>
									<Table.Cell>
										<DateTime value={token.expiresUtc} />
										{#if isExpired(token.expiresUtc, now)}
											<span class="ml-2 font-semibold text-state-bad">Expired</span>
										{/if}
									</Table.Cell>
									<Table.Cell><DateTime value={token.lastUsedUtc} empty="never" /></Table.Cell>
									<Table.Cell class="space-x-1 text-right">
										<Button variant="outline" size="sm" onclick={() => openRegenerate(token)}>
											Regenerate
										</Button>
										<Button
											variant="ghost"
											size="sm"
											class="text-state-bad hover:text-state-bad"
											onclick={() => askRevoke({ id: token.id, name: token.name })}
										>
											Revoke
										</Button>
									</Table.Cell>
								</Table.Row>
							{/each}
						</Table.Body>
					</Table.Root>
				{/if}
			</Tabs.Content>

			{#if admin}
				<Tabs.Content value="all" class="space-y-4">
					{#if allPage.load === 'failed'}
						<LoadFailed message={allPage.error} onRetry={loadAll} />
					{:else if allPage.load === 'loading'}
						<p class="text-muted-foreground">Loading…</p>
					{:else if all.length === 0}
						<p class="text-muted-foreground">No user has an access token.</p>
					{:else}
						<Table.Root>
							<Table.Header>
								<Table.Row>
									<Table.Head>Name</Table.Head>
									<Table.Head>Owner</Table.Head>
									<Table.Head>Last used</Table.Head>
									<Table.Head class="text-right">Actions</Table.Head>
								</Table.Row>
							</Table.Header>
							<Table.Body>
								{#each all as token (token.id)}
									<Table.Row>
										<Table.Cell class="font-semibold">{token.name}</Table.Cell>
										<Table.Cell>{token.owner}</Table.Cell>
										<Table.Cell><DateTime value={token.lastUsedUtc} empty="never" /></Table.Cell>
										<Table.Cell class="text-right">
											<Button
												variant="ghost"
												size="sm"
												class="text-state-bad hover:text-state-bad"
												onclick={() =>
													askRevoke({ id: token.id, name: token.name, owner: token.owner })}
											>
												Revoke
											</Button>
										</Table.Cell>
									</Table.Row>
								{/each}
							</Table.Body>
						</Table.Root>
					{/if}
				</Tabs.Content>
			{/if}
		</Tabs.Root>
	{/if}
</AdminPage>

<Dialog.Root bind:open={createOpen}>
	<Dialog.Content>
		<Dialog.Header><Dialog.Title>Create access token</Dialog.Title></Dialog.Header>
		<form class="space-y-4" onsubmit={submitCreate}>
			<div class="space-y-2">
				<Label for="token-name">Name</Label>
				<Input id="token-name" bind:value={createName} maxlength={50} required autofocus />
				<p class="text-xs text-muted-foreground">Letters, digits, and . - _ (at most 50).</p>
			</div>
			<div class="space-y-2">
				<Label for="token-scope">Scope</Label>
				<select
					id="token-scope"
					class="w-full rounded-md border bg-background px-2 py-2 text-sm"
					bind:value={createScope}
				>
					<option value="read">read</option>
					<option value="read+write">read+write</option>
				</select>
			</div>
			<div class="space-y-2">
				<Label for="token-days">Expires in (days)</Label>
				<Input
					id="token-days"
					type="number"
					min={1}
					max={MAX_EXPIRY_DAYS}
					bind:value={createDays}
					required
				/>
			</div>
			{#if createError}
				<p class="text-sm text-destructive" role="alert">{createError}</p>
			{/if}
			<Dialog.Footer>
				<Button type="submit" disabled={createBusy}>{createBusy ? 'Creating…' : 'Create'}</Button>
			</Dialog.Footer>
		</form>
	</Dialog.Content>
</Dialog.Root>

<Dialog.Root bind:open={regenOpen}>
	<Dialog.Content>
		<Dialog.Header>
			<Dialog.Title>Regenerate "{regenTarget?.name}"</Dialog.Title>
			<Dialog.Description>
				The current value stops working at once. Pending proposed changes of this token are
				dropped.
			</Dialog.Description>
		</Dialog.Header>
		<form class="space-y-4" onsubmit={submitRegenerate}>
			<div class="space-y-2">
				<Label for="regen-days">Expires in (days)</Label>
				<Input
					id="regen-days"
					type="number"
					min={1}
					max={MAX_EXPIRY_DAYS}
					bind:value={regenDays}
					required
				/>
			</div>
			{#if regenError}
				<p class="text-sm text-destructive" role="alert">{regenError}</p>
			{/if}
			<Dialog.Footer>
				<Button type="submit" disabled={regenBusy}>
					{regenBusy ? 'Regenerating…' : 'Regenerate'}
				</Button>
			</Dialog.Footer>
		</form>
	</Dialog.Content>
</Dialog.Root>

<ConfirmDialog
	bind:open={revokeOpen}
	title="Revoke token"
	message={revokeMessage}
	confirmLabel="Revoke"
	onConfirm={confirmRevoke}
	onCancel={() => (revokeTarget = null)}
/>

<TokenValueDialog bind:this={valueDialog} />
