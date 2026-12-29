<script lang="ts">
	import { toast } from 'svelte-sonner';
	import { Button } from '#lib/components/ui/button/index.js';
	import { Input } from '#lib/components/ui/input/index.js';
	import { Label } from '#lib/components/ui/label/index.js';
	import { Badge } from '#lib/components/ui/badge/index.js';
	import AdminPage from '#lib/components/AdminPage.svelte';
	import ConfirmDialog from '#lib/components/dialogs/ConfirmDialog.svelte';
	import DateTime from '#lib/components/DateTime.svelte';
	import { Checkbox } from '#lib/components/ui/checkbox/index.js';
	import * as Dialog from '#lib/components/ui/dialog/index.js';
	import * as Table from '#lib/components/ui/table/index.js';
	import {
		changeRole,
		createInvite,
		createResetLink,
		deleteUser,
		getUsers,
		restoreUser,
		revokeInvite,
		type InviteInfo,
		type UserInfo
	} from '#lib/api/authApi.js';
	import { getSession } from '#lib/auth/session.svelte.js';
	import { createPageState } from '#lib/pageState.svelte.js';
	import { plural } from '#lib/rows/editRows.js';

	const page = createPageState();
	let users = $state<UserInfo[]>([]);
	let invites = $state<InviteInfo[]>([]);
	let showDeleted = $state(false);

	// Invite dialog
	let inviteOpen = $state(false);
	let inviteUsername = $state('');
	let inviteRole = $state('User');
	let inviteError = $state('');

	// Link dialog (shows a copyable invite/reset link)
	let linkOpen = $state(false);
	let linkTitle = $state('');
	let linkUrl = $state('');

	// The question before a delete or a revoke
	let askOpen = $state(false);
	let ask = $state.raw({ title: '', message: '', confirmLabel: '', onConfirm: () => {} });

	function confirmFirst(question: typeof ask) {
		ask = question;
		askOpen = true;
	}

	const visibleUsers = $derived(showDeleted ? users : users.filter((u) => !u.deleted));
	const quietRed = 'text-state-bad hover:text-state-bad';
	const me = $derived(getSession()?.username?.toLowerCase());

	const status = $derived(
		plural(visibleUsers.length, 'user') +
			(invites.length > 0 ? `, ${plural(invites.length, 'pending invite')}` : '')
	);

	const reload = () =>
		page.run(getUsers, (value) => {
			users = value.users ?? [];
			invites = value.invites ?? [];
		});
	void reload();

	function redeemUrl(token: string): string {
		return `${location.origin}/redeem#token=${encodeURIComponent(token)}`;
	}

	async function copyLink() {
		try {
			await navigator.clipboard.writeText(linkUrl);
			toast.success('Link copied to clipboard');
		} catch {
			toast.error('Could not copy to clipboard');
		}
	}

	async function submitInvite(event: SubmitEvent) {
		event.preventDefault();
		inviteError = '';
		const result = await createInvite(inviteUsername.trim(), inviteRole);
		if (!result.ok) {
			inviteError = result.error.message;
			return;
		}
		inviteOpen = false;
		inviteUsername = '';
		linkTitle = 'Invite link';
		linkUrl = redeemUrl(result.value.token);
		linkOpen = true;
		await reload();
	}

	async function onResetLink(user: UserInfo) {
		const result = await createResetLink(user.username);
		if (!result.ok) {
			toast.error(result.error.message);
			return;
		}
		linkTitle = `Reset link for ${user.username}`;
		linkUrl = redeemUrl(result.value.token);
		linkOpen = true;
	}

	async function onChangeRole(user: UserInfo, select: HTMLSelectElement) {
		const role = select.value;
		if (role === user.role) return;
		const result = await changeRole(user.username, role);
		if (!result.ok) {
			toast.error(result.error.message);
			// The stored role did not change, so the page does not set the select back by itself.
			select.value = users.find((u) => u.id === user.id)?.role ?? user.role;
		} else {
			// Now, and not only by the reload, which can fail. By id: a reload during the call replaces the rows.
			for (const row of users) if (row.id === user.id) row.role = role;
			toast.success(`${user.username} is now ${role}`);
		}
		await reload();
	}

	function askDelete(user: UserInfo, permanent: boolean) {
		confirmFirst({
			title: permanent ? 'Delete permanently' : 'Delete user',
			message: permanent
				? `Permanently delete ${user.username}? This frees the username and cannot be undone.`
				: `Delete ${user.username}? The user can be restored later.`,
			confirmLabel: permanent ? 'Delete permanently' : 'Delete',
			onConfirm: () => onDelete(user, permanent)
		});
	}

	async function onDelete(user: UserInfo, permanent: boolean) {
		const result = await deleteUser(user.username, permanent);
		if (!result.ok) toast.error(result.error.message);
		await reload();
	}

	async function onRestore(user: UserInfo) {
		const result = await restoreUser(user.username);
		if (!result.ok) toast.error(result.error.message);
		else toast.success(`${user.username} restored`);
		await reload();
	}

	function askRevoke(invite: InviteInfo) {
		confirmFirst({
			title: 'Revoke invite',
			message: `Revoke the invite of ${invite.username}? The invite link stops working at once.`,
			confirmLabel: 'Revoke',
			onConfirm: () => onRevokeInvite(invite)
		});
	}

	async function onRevokeInvite(invite: InviteInfo) {
		const result = await revokeInvite(invite.username);
		if (!result.ok) toast.error(result.error.message);
		await reload();
	}
</script>

<svelte:head><title>Users</title></svelte:head>

<AdminPage title="Users" {page} status={page.load === 'ready' ? status : ''} onReload={reload}>
	{#snippet actions()}
		<label class="flex h-9 items-center gap-2 px-2 font-medium">
			<Checkbox bind:checked={showDeleted} /> Show deleted
		</label>
		<Button size="lg" onclick={() => (inviteOpen = true)}>Invite user</Button>
	{/snippet}

	<Table.Root>
		<Table.Header>
			<Table.Row>
				<Table.Head>Username</Table.Head>
				<Table.Head>Role</Table.Head>
				<Table.Head>Last login</Table.Head>
				<Table.Head>Created</Table.Head>
				<Table.Head class="text-right">Actions</Table.Head>
			</Table.Row>
		</Table.Header>
		<Table.Body>
			{#each visibleUsers as user (user.id)}
				<Table.Row class={user.deleted ? 'text-muted-foreground' : ''}>
					<Table.Cell>
						<span class="font-semibold">{user.username}</span>
						{#if user.username.toLowerCase() === me}
							<span class="text-muted-foreground">(you)</span>
						{/if}
						{#if user.isGuest}<Badge variant="secondary" class="ml-2">guest</Badge>{/if}
						{#if user.deleted}
							<div class="mt-1 text-[13px] font-semibold text-state-bad">Deleted</div>
						{/if}
					</Table.Cell>
					<Table.Cell>
						{#if user.deleted || user.isGuest}
							{user.role}
						{:else}
							<select
								class="rounded-md border bg-background px-2 py-1 text-sm"
								value={user.role}
								aria-label={`Role: ${user.username}`}
								onchange={(e) => onChangeRole(user, e.currentTarget)}
							>
								<option value="Admin">Admin</option>
								<option value="User">User</option>
							</select>
						{/if}
					</Table.Cell>
					<Table.Cell><DateTime value={user.lastLoginUtc} /></Table.Cell>
					<Table.Cell><DateTime value={user.createdUtc} /></Table.Cell>
					<Table.Cell class="space-x-1 text-right">
						{#if user.deleted}
							<Button variant="outline" size="sm" class="text-foreground" onclick={() => onRestore(user)}>
								Restore
							</Button>
							<Button variant="ghost" size="sm" class={quietRed} onclick={() => askDelete(user, true)}>
								Delete permanently
							</Button>
						{:else if !user.isGuest}
							<Button variant="outline" size="sm" onclick={() => onResetLink(user)}>
								Reset link
							</Button>
							{#if user.username.toLowerCase() !== me}
								<Button variant="ghost" size="sm" class={quietRed} onclick={() => askDelete(user, false)}>
									Delete
								</Button>
							{/if}
						{/if}
					</Table.Cell>
				</Table.Row>
			{/each}
		</Table.Body>
	</Table.Root>

	{#if invites.length > 0}
		<div class="mt-8 space-y-1">
			<h2 class="text-lg font-bold">Pending invites</h2>
			<Table.Root>
				<Table.Header>
					<Table.Row>
						<Table.Head>Username</Table.Head>
						<Table.Head>Role</Table.Head>
						<Table.Head>Invited by</Table.Head>
						<Table.Head>Expires</Table.Head>
						<Table.Head class="text-right">Actions</Table.Head>
					</Table.Row>
				</Table.Header>
				<Table.Body>
					{#each invites as invite (invite.username)}
						<Table.Row>
							<Table.Cell class="font-semibold">{invite.username}</Table.Cell>
							<Table.Cell>{invite.role}</Table.Cell>
							<Table.Cell>{invite.createdBy}</Table.Cell>
							<Table.Cell><DateTime value={invite.expiresUtc} /></Table.Cell>
							<Table.Cell class="text-right">
								<Button variant="ghost" size="sm" class={quietRed} onclick={() => askRevoke(invite)}>
									Revoke
								</Button>
							</Table.Cell>
						</Table.Row>
					{/each}
				</Table.Body>
			</Table.Root>
		</div>
	{/if}
</AdminPage>

<ConfirmDialog bind:open={askOpen} {...ask} />

<Dialog.Root bind:open={inviteOpen}>
	<Dialog.Content>
		<Dialog.Header><Dialog.Title>Invite user</Dialog.Title></Dialog.Header>
		<form class="space-y-4" onsubmit={submitInvite}>
			<div class="space-y-2">
				<Label for="invite-username">Username</Label>
				<Input id="invite-username" bind:value={inviteUsername} required autofocus />
			</div>
			<div class="space-y-2">
				<Label for="invite-role">Role</Label>
				<select
					id="invite-role"
					class="w-full rounded-md border bg-background px-2 py-2 text-sm"
					bind:value={inviteRole}
				>
					<option value="User">User</option>
					<option value="Admin">Admin</option>
				</select>
			</div>
			{#if inviteError}
				<p class="text-sm text-destructive" role="alert">{inviteError}</p>
			{/if}
			<Dialog.Footer>
				<Button type="submit">Create invite link</Button>
			</Dialog.Footer>
		</form>
	</Dialog.Content>
</Dialog.Root>

<Dialog.Root bind:open={linkOpen}>
	<Dialog.Content>
		<Dialog.Header><Dialog.Title>{linkTitle}</Dialog.Title></Dialog.Header>
		<p class="text-sm text-muted-foreground">
			Share this single-use link with the person yourself — nothing is emailed. It expires
			automatically.
		</p>
		<Input readonly value={linkUrl} onclick={(e) => e.currentTarget.select()} />
		<Dialog.Footer>
			<Button onclick={copyLink}>Copy link</Button>
		</Dialog.Footer>
	</Dialog.Content>
</Dialog.Root>
