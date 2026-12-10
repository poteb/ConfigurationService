<script lang="ts">
	import {
		deleteEnvironment,
		getEnvironments,
		postEnvironment,
		setAgentsMayWrite
	} from '#lib/api/adminApi.js';
	import { isAdmin } from '#lib/auth/session.svelte.js';
	import ConfirmDialog from '#lib/components/dialogs/ConfirmDialog.svelte';
	import NameTablePage from '#lib/components/NameTablePage.svelte';
	import { Badge } from '#lib/components/ui/badge/index.js';
	import { Checkbox } from '#lib/components/ui/checkbox/index.js';
	import { clearPageError, setPageError } from '#lib/stores/pageError.svelte.js';
	import { toast } from 'svelte-sonner';

	const admin = isAdmin();

	// "Agents may write" per saved environment id. It is not part of the table's
	// unsaved changes: an Admin toggle is saved at once through its own endpoint.
	let agentsMayWrite = $state<Record<string, boolean>>({});
	let pending = $state<Record<string, boolean>>({});

	let confirmOpen = $state(false);
	let confirmTarget = $state<{ id: string; name: string } | null>(null);

	const fetchAll = async () => {
		const result = await getEnvironments();
		if (!result.ok) return result;
		const environments = result.value.environments ?? [];
		agentsMayWrite = Object.fromEntries(
			environments.map((e) => [e.id ?? '', e.agentsMayWrite === true])
		);
		return {
			ok: true as const,
			value: environments.map((e) => ({
				id: e.id ?? '',
				name: e.name ?? '',
				isDeleted: false
			}))
		};
	};

	function requestToggle(row: { id: string; name: string }, value: boolean) {
		if (value) {
			confirmTarget = { id: row.id, name: row.name };
			confirmOpen = true;
		} else {
			void save(row.id, false);
		}
	}

	async function save(id: string, value: boolean) {
		clearPageError();
		pending[id] = true;
		const result = await setAgentsMayWrite(id, value);
		pending[id] = false;
		if (!result.ok) {
			setPageError(result.error.message);
			return;
		}
		agentsMayWrite[id] = value;
		toast.success(`"Agents may write" turned ${value ? 'on' : 'off'}`);
	}
</script>

<svelte:head><title>Environments</title></svelte:head>

<NameTablePage
	title="Environments"
	{fetchAll}
	saveOne={(row) => postEnvironment({ id: row.id, name: row.name })}
	deleteOne={(id) => deleteEnvironment(id)}
>
	{#snippet extraHead()}Agents may write{/snippet}
	{#snippet extraCell(row)}
		{@const saved = row.id in agentsMayWrite}
		{@const on = agentsMayWrite[row.id] === true}
		<div class="flex items-center gap-2" data-testid={`agents-may-write-${row.name}`}>
			{#if admin}
				<Checkbox
					aria-label={`Agents may write: ${row.name}`}
					disabled={!saved || row.isDeleted || pending[row.id] === true}
					bind:checked={() => on, (v: boolean) => requestToggle(row, v === true)}
				/>
			{/if}
			<Badge variant={on ? 'default' : 'outline'}>{on ? 'Yes' : 'No'}</Badge>
		</div>
	{/snippet}
</NameTablePage>

<ConfirmDialog
	bind:open={confirmOpen}
	title={`Let agents write to "${confirmTarget?.name ?? ''}"?`}
	message="Agents with a read+write token can then change configurations that affect this environment."
	confirmLabel="Turn on"
	onConfirm={() => {
		if (confirmTarget) void save(confirmTarget.id, true);
	}}
/>
