<script lang="ts">
	import { getApiKeys, saveApiKeys } from '#lib/api/adminApi.js';
	import { generateApiKey } from '#lib/apikeys.js';
	import AdminPage from '#lib/components/AdminPage.svelte';
	import ConfirmDialog from '#lib/components/dialogs/ConfirmDialog.svelte';
	import RowState from '#lib/components/RowState.svelte';
	import { Button } from '#lib/components/ui/button/index.js';
	import { Input } from '#lib/components/ui/input/index.js';
	import * as Table from '#lib/components/ui/table/index.js';
	import { createPageState } from '#lib/pageState.svelte.js';
	import { plural } from '#lib/rows/editRows.js';
	import { createRowTable, nameFieldId } from '#lib/rows/rowTable.svelte.js';
	import { cn } from '#lib/utils.js';
	import { toast } from 'svelte-sonner';

	// The id is only of this page: the API has none.
	type KeyRow = { id: string; name: string; key: string; isDeleted: boolean };
	const newRow = (name: string, key: string): KeyRow => ({
		id: crypto.randomUUID(),
		name,
		key,
		isDeleted: false
	});

	const page = createPageState();
	const table = createRowTable<KeyRow>();
	let saving = $state(false);
	let deleteOpen = $state(false);
	const deleted = $derived(table.changed.filter((row) => row.isDeleted));

	const load = () =>
		page.run(async () => {
			const result = await getApiKeys();
			if (!result.ok) return result.error.message;
			// Not as an empty list: a save would then delete the keys that are stored.
			const keys = result.value.apiKeys?.keys;
			if (!keys) return 'The Admin API sent no list of API keys.';
			table.setSaved(keys.map((k) => newRow(k.name ?? '', k.key ?? '')));
			return '';
		});
	void load();

	function requestSave() {
		if (!table.canSave || saving) return;
		if (deleted.length > 0) deleteOpen = true;
		else void save();
	}

	/**
	 * The API replaces the full list, so every row that stays must be in it. A row that counts as not
	 * changed goes back as it is stored: its field can have an extra space, and that breaks the key.
	 */
	async function save() {
		saving = true;
		page.error = '';
		const changed = new Set(table.changed.map((row) => row.id));
		const keys = table.rows
			.filter((row) => !row.isDeleted)
			.map((row) => {
				if (changed.has(row.id)) return { name: row.name.trim(), key: row.key.trim() };
				const { name, key } = table.savedRow(row.id) ?? row;
				return { name, key };
			});
		const result = await saveApiKeys({ keys });
		if (result.ok) {
			for (const id of changed) table.markWritten(id);
			toast.success('API keys saved');
			await load();
		} else page.error = `The API keys were not saved. ${result.error.message}`;
		saving = false;
	}

	async function copyKey(key: string) {
		try {
			await navigator.clipboard.writeText(key);
			toast.success('Key copied to clipboard');
		} catch {
			toast.error('Could not copy to clipboard');
		}
	}
</script>

<svelte:head><title>API keys</title></svelte:head>

<AdminPage
	title="API keys"
	{page}
	{...table.status}
	dirty={table.dirty}
	locked={saving || page.busy}
	showRefresh
	onReload={load}
	onDiscard={() => {
		table.discard();
		page.error = '';
	}}
>
	{#snippet actions()}
		<Button size="lg" variant="outline" onclick={() => table.add(newRow('', generateApiKey()))}>
			Add API key
		</Button>
		<Button size="lg" disabled={!table.canSave} onclick={requestSave}>
			{saving ? 'Saving…' : 'Save changes'}
		</Button>
	{/snippet}

	<Table.Root class="max-w-[1080px]">
		<Table.Header>
			<Table.Row>
				<Table.Head>Name</Table.Head>
				<Table.Head>Key</Table.Head>
				<Table.Head><span class="sr-only">Actions</span></Table.Head>
			</Table.Row>
		</Table.Header>
		<Table.Body>
			{#each table.rows as row (row.id)}
				{@const saved = table.savedRow(row.id)}
				{@const problem = table.problem(row)}
				<Table.Row class={saved ? '' : 'bg-state-warn/8 hover:bg-state-warn/8'}>
					<Table.Cell class={cn('w-64 min-w-52', !saved && 'pl-3 shadow-[inset_3px_0_var(--state-warn)]')}>
						<Input
							id={nameFieldId(row.id)}
							class={row.isDeleted ? 'line-through' : ''}
							bind:value={row.name}
							placeholder="enter name"
							aria-label="Name"
							maxlength={200}
							disabled={row.isDeleted}
							aria-invalid={problem !== '' && row.name.trim() !== ''}
							aria-describedby={`state-${row.id}`}
						/>
						<RowState id={`state-${row.id}`} {row} {saved} {problem} />
					</Table.Cell>
					<Table.Cell class="min-w-80">
						<Input
							bind:value={row.key}
							placeholder="enter key"
							aria-label="Key"
							class="font-mono md:text-xs"
							disabled={row.isDeleted}
						/>
					</Table.Cell>
					<Table.Cell class="text-right">
						{#if !row.isDeleted}
							<Button variant="ghost" size="sm" onclick={() => copyKey(row.key)}>Copy</Button>
							<Button variant="ghost" size="sm" onclick={() => (row.key = generateApiKey())}>
								Generate new
							</Button>
						{/if}
						<Button
							variant="ghost"
							size="sm"
							class={row.isDeleted ? '' : 'text-state-bad hover:text-state-bad'}
							onclick={() => table.toggleDelete(row)}
						>
							{row.isDeleted ? 'Undo' : saved ? 'Delete' : 'Remove'}
						</Button>
					</Table.Cell>
				</Table.Row>
			{:else}
				<Table.Row>
					<Table.Cell colspan={3} class="text-muted-foreground">There are no API keys.</Table.Cell>
				</Table.Row>
			{/each}
		</Table.Body>
	</Table.Root>
</AdminPage>

<ConfirmDialog
	bind:open={deleteOpen}
	title={`Delete ${plural(deleted.length, 'API key')}?`}
	message={`${deleted.map((row) => table.savedRow(row.id)?.name).join(', ')}. Applications that use ${deleted.length === 1 ? 'this key' : 'these keys'} can no longer get their configuration.`}
	confirmLabel="Save and delete"
	onConfirm={save}
/>
