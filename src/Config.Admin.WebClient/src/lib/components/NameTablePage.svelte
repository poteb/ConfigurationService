<script lang="ts">
	import type { ApiResult } from '#lib/api/client.js';
	import AdminPage from '#lib/components/AdminPage.svelte';
	import ConfirmDialog from '#lib/components/dialogs/ConfirmDialog.svelte';
	import UsagesDialog from '#lib/components/dialogs/UsagesDialog.svelte';
	import RowState from '#lib/components/RowState.svelte';
	import { Button } from '#lib/components/ui/button/index.js';
	import { Input } from '#lib/components/ui/input/index.js';
	import * as Table from '#lib/components/ui/table/index.js';
	import { createPageState, type PageState } from '#lib/pageState.svelte.js';
	import { plural, writeOrder } from '#lib/rows/editRows.js';
	import { createRowTable, nameFieldId } from '#lib/rows/rowTable.svelte.js';
	import { createUsages } from '#lib/usages.svelte.js';
	import { cn } from '#lib/utils.js';
	import { toast } from 'svelte-sonner';
	import type { Snippet } from 'svelte';

	type Row = { id: string; name: string; isDeleted: boolean };

	let {
		title,
		entity,
		page = createPageState(),
		fetchAll,
		saveOne,
		deleteOne,
		extraHead,
		extraCell
	}: {
		title: string;
		/** "application" or "environment". */
		entity: string;
		/** Given by a page that has writes of its own, so that their errors show in the top bar too. */
		page?: PageState;
		fetchAll: () => Promise<ApiResult<Row[]>>;
		saveOne: (row: Row) => Promise<ApiResult<void>>;
		deleteOne: (id: string) => Promise<ApiResult<void>>;
		/** Optional extra columns after Name: the `Table.Head` cells, and the `Table.Cell` cells of a row. */
		extraHead?: Snippet;
		/** With the stored name of the row; undefined for a row that is not stored yet. */
		extraCell?: Snippet<[Row, string | undefined]>;
	} = $props();

	const table = createRowTable<Row>();
	const usages = createUsages();
	let saving = $state(false);
	let deleteOpen = $state(false);
	let usagesOpen = $state(false);
	let usagesOf = $state({ id: '', name: '' });

	const deleted = $derived(table.changed.filter((row) => row.isDeleted));
	const writes = $derived(
		writeOrder(
			table.changed.filter((row) => !row.isDeleted),
			table.savedRow
		)
	);

	const load = () =>
		page.run(async () => {
			const result = await fetchAll();
			if (!result.ok) return result.error.message;
			table.setSaved(result.value);
			return '';
		});

	async function reload() {
		// The page does not wait for the usages. A save does not need them again: the edges are by id.
		if (await load()) void usages.load();
	}
	void reload();

	function requestSave() {
		if (!table.canSave || saving) return;
		if (!writes) {
			page.error =
				'Two or more rows swap their names. Give one of them another name and save. Then give it the name that you want, and save again.';
			return;
		}
		if (deleted.length > 0) deleteOpen = true;
		else void save();
	}

	/** Only the changed rows. The deletes go first, so a new row can take the name of a deleted one. */
	async function save() {
		saving = true;
		page.error = '';
		const pending = [...deleted, ...(writes ?? [])];
		let done = 0;
		for (const row of pending) {
			const result = row.isDeleted
				? await deleteOne(row.id)
				: await saveOne({ ...row, name: row.name.trim() });
			if (!result.ok) {
				page.error = `${done > 0 ? `Saved ${done} of ${pending.length} changes. ` : ''}${result.error.message}`;
				saving = false;
				return;
			}
			table.markWritten(row.id);
			done++;
		}
		toast.success(`${title} saved`);
		await load();
		saving = false;
	}

	const MAX_NAMES = 10;
	const deleteMessage = $derived.by(() => {
		const names = deleted.slice(0, MAX_NAMES).map((row) => {
			const count = usages.of(row.id).length;
			const name = table.savedRow(row.id)?.name ?? row.name;
			return count > 0 ? `${name} (${plural(count, 'configuration')})` : name;
		});
		if (deleted.length > MAX_NAMES) names.push(`${deleted.length - MAX_NAMES} more`);
		return (
			`${names.join(', ')}. Configurations and secrets lose ${deleted.length === 1 ? 'it' : 'them'}. ` +
			'This cannot be undone. ' +
			(usages.state !== 'ready'
				? 'The number of configurations that use a row is not known now.'
				: deleted.some((row) => usages.of(row.id).length > 0)
					? 'The number of configurations does not include secrets.'
					: '')
		);
	});

	function deletedNote(id: string): string {
		const count = usages.of(id).length;
		if (count === 0) return '';
		return count === 1 ? '1 configuration loses it' : `${count} configurations lose it`;
	}
</script>

<AdminPage
	{title}
	{page}
	{...table.status}
	dirty={table.dirty}
	locked={saving || page.busy}
	showRefresh
	onReload={reload}
	onDiscard={() => {
		table.discard();
		page.error = '';
	}}
>
	{#snippet actions()}
		<Button
			size="lg"
			variant="outline"
			onclick={() => table.add({ id: crypto.randomUUID(), name: '', isDeleted: false })}
		>
			Add {entity}
		</Button>
		<Button size="lg" disabled={!table.canSave} onclick={requestSave}>
			{saving ? 'Saving…' : 'Save changes'}
		</Button>
	{/snippet}

	{#if usages.state === 'failed'}
		<div class="mb-3 flex flex-wrap items-center gap-3">
			<p role="alert" class="text-state-bad">Could not find the usages.</p>
			<Button variant="outline" size="sm" onclick={() => usages.load()}>Try again</Button>
		</div>
	{/if}
	<Table.Root class="max-w-[1080px]">
		<Table.Header>
			<Table.Row>
				<Table.Head>Name</Table.Head>
				{@render extraHead?.()}
				<Table.Head>Used by</Table.Head>
				<Table.Head><span class="sr-only">Actions</span></Table.Head>
			</Table.Row>
		</Table.Header>
		<Table.Body>
			{#each table.rows as row (row.id)}
				{@const saved = table.savedRow(row.id)}
				{@const problem = table.problem(row)}
				{@const count = usages.of(row.id).length}
				<Table.Row class={saved ? '' : 'bg-state-warn/8 hover:bg-state-warn/8'}>
					<Table.Cell class={cn('min-w-56', !saved && 'pl-3 shadow-[inset_3px_0_var(--state-warn)]')}>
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
						<RowState id={`state-${row.id}`} {row} {saved} {problem} deletedNote={deletedNote(row.id)} />
					</Table.Cell>
					{@render extraCell?.(row, saved?.name)}
					<Table.Cell data-testid="used-by">
						{#if count > 0}
							<button
								type="button"
								class="rounded-sm text-link underline underline-offset-3 outline-none focus-visible:ring-2 focus-visible:ring-ring"
								onclick={() => {
									usagesOf = { id: row.id, name: saved?.name ?? row.name };
									usagesOpen = true;
								}}>{plural(count, 'configuration')}</button
							>
						{:else}
							<span class="text-muted-foreground">
								{#if !saved || usages.state === 'ready'}No configurations{:else if usages.state === 'loading'}Finding
									usages…{:else}Not available{/if}
							</span>
						{/if}
					</Table.Cell>
					<Table.Cell class="text-right">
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
					<Table.Cell colspan={9} class="text-muted-foreground">There are no {entity}s.</Table.Cell>
				</Table.Row>
			{/each}
		</Table.Body>
	</Table.Root>
</AdminPage>

<UsagesDialog bind:open={usagesOpen} name={usagesOf.name} usages={usages.of(usagesOf.id)} />

<ConfirmDialog
	bind:open={deleteOpen}
	title={`Delete ${plural(deleted.length, entity)}?`}
	message={deleteMessage}
	confirmLabel="Save and delete"
	onConfirm={save}
/>
