<script lang="ts">
	import {
		deleteEnvironment,
		getEnvironments,
		postEnvironment,
		setAgentsMayWrite,
		setColorGroup
	} from '#lib/api/adminApi.js';
	import { isAdmin } from '#lib/auth/session.svelte.js';
	import EnvironmentChip from '#lib/components/EnvironmentChip.svelte';
	import ConfirmDialog from '#lib/components/dialogs/ConfirmDialog.svelte';
	import NameTablePage from '#lib/components/NameTablePage.svelte';
	import { Checkbox } from '#lib/components/ui/checkbox/index.js';
	import * as Select from '#lib/components/ui/select/index.js';
	import * as Table from '#lib/components/ui/table/index.js';
	import { COLOR_GROUPS, toColorGroup, type ColorGroup } from '#lib/environments/colorGroups.js';
	import { createPageState } from '#lib/pageState.svelte.js';
	import { rowState } from '#lib/rows/editRows.js';
	import { toast } from 'svelte-sonner';

	const admin = isAdmin();
	// The errors of the two saves below show in the top bar of the table page.
	const page = createPageState();

	// "Agents may write" per saved environment id. It is not part of the table's
	// unsaved changes: an Admin toggle is saved at once through its own endpoint.
	let agentsMayWrite = $state<Record<string, boolean>>({});
	let pending = $state<Record<string, boolean>>({});

	// The color group per saved environment id: saved at once too, by any user.
	let colorGroups = $state<Record<string, ColorGroup>>({});
	let colorPending = $state<Record<string, boolean>>({});

	let confirmOpen = $state(false);
	let confirmTarget = $state<{ id: string; name: string } | null>(null);

	const fetchAll = async () => {
		const result = await getEnvironments();
		if (!result.ok) return result;
		const environments = result.value.environments ?? [];
		agentsMayWrite = Object.fromEntries(
			environments.map((e) => [e.id ?? '', e.agentsMayWrite === true])
		);
		colorGroups = Object.fromEntries(
			environments.map((e) => [e.id ?? '', toColorGroup(e.colorGroup)])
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
		page.error = '';
		pending[id] = true;
		const result = await setAgentsMayWrite(id, value);
		pending[id] = false;
		if (!result.ok) {
			page.error = result.error.message;
			return;
		}
		agentsMayWrite[id] = value;
		toast.success(`"Agents may write" turned ${value ? 'on' : 'off'}`);
	}

	async function saveColorGroup(id: string, value: ColorGroup) {
		if (value === colorGroups[id]) return;
		page.error = '';
		colorPending[id] = true;
		const result = await setColorGroup(id, value);
		colorPending[id] = false;
		if (!result.ok) {
			page.error = result.error.message;
			return;
		}
		colorGroups[id] = value;
		toast.success(`Color group set to ${value}`);
	}
</script>

<svelte:head><title>Environments</title></svelte:head>

<NameTablePage
	title="Environments"
	entity="environment"
	{page}
	{fetchAll}
	saveOne={(row) => postEnvironment({ id: row.id, name: row.name })}
	deleteOne={(id) => deleteEnvironment(id)}
>
	{#snippet extraHead()}
		<Table.Head>Color group</Table.Head>
		<Table.Head>Agents may write</Table.Head>
	{/snippet}
	{#snippet extraCell(row, savedName)}
		{@const saved = savedName !== undefined}
		{@const on = agentsMayWrite[row.id] === true}
		<!-- The toggle names the row in its confirm, so a rename must be saved or discarded first. -->
		{@const unsaved = saved && rowState(row, { name: savedName }) === 'changed'}
		<Table.Cell>
			<div class="flex items-center gap-2" data-testid={`color-group-${row.id}`}>
				<Select.Root
					type="single"
					disabled={!saved || unsaved || row.isDeleted || colorPending[row.id] === true}
					bind:value={() => colorGroups[row.id] ?? 'None', (v: string) => saveColorGroup(row.id, toColorGroup(v))}
				>
					<Select.Trigger
						class="w-36"
						aria-label={`Color group: ${row.name}`}
						title={!saved
							? 'Save the environment first'
							: unsaved
								? 'Save or discard your changes first'
								: undefined}
					>
						{colorGroups[row.id] ?? 'None'}
					</Select.Trigger>
					<Select.Content>
						{#each COLOR_GROUPS as group (group)}
							<Select.Item value={group}>{group}</Select.Item>
						{/each}
					</Select.Content>
				</Select.Root>
				{#if row.name}<EnvironmentChip name={row.name} group={colorGroups[row.id] ?? 'None'} />{/if}
			</div>
		</Table.Cell>
		<Table.Cell>
			<div class="flex items-center gap-2" data-testid={`agents-may-write-${row.name}`}>
				{#if admin}
					<span
						class="inline-flex"
						title={unsaved ? 'Save or discard your changes first' : undefined}
						data-testid={`agents-may-write-control-${row.id}`}
					>
						<Checkbox
							aria-label={`Agents may write: ${row.name}`}
							disabled={!saved || unsaved || row.isDeleted || pending[row.id] === true}
							bind:checked={() => on, (v: boolean) => requestToggle(row, v === true)}
						/>
					</span>
				{/if}
				<span class={on ? '' : 'text-muted-foreground'}>{on ? 'Yes' : 'No'}</span>
			</div>
		</Table.Cell>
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
