<script lang="ts">
	import type { ApiResult } from '#lib/api/client.js';
	import { Button } from '#lib/components/ui/button/index.js';
	import { Input } from '#lib/components/ui/input/index.js';
	import * as Table from '#lib/components/ui/table/index.js';
	import * as Tooltip from '#lib/components/ui/tooltip/index.js';
	import UnsavedChangesGuard from '#lib/components/UnsavedChangesGuard.svelte';
	import UsagesPanel from '#lib/components/UsagesPanel.svelte';
	import { createDirtyTracker } from '#lib/dirty.svelte.js';
	import { clearPageError, setPageError } from '#lib/stores/pageError.svelte.js';
	import PlusIcon from '@lucide/svelte/icons/plus';
	import RefreshCwIcon from '@lucide/svelte/icons/refresh-cw';
	import SaveIcon from '@lucide/svelte/icons/save';
	import Trash2Icon from '@lucide/svelte/icons/trash-2';
	import Undo2Icon from '@lucide/svelte/icons/undo-2';
	import { toast } from 'svelte-sonner';
	import type { Snippet } from 'svelte';

	type Row = { id: string; name: string; isDeleted: boolean };

	let {
		title,
		fetchAll,
		saveOne,
		deleteOne,
		extraHead,
		extraCell
	}: {
		title: string;
		fetchAll: () => Promise<ApiResult<Row[]>>;
		saveOne: (row: Row) => Promise<ApiResult<void>>;
		deleteOne: (id: string) => Promise<ApiResult<void>>;
		/** Optional extra column after Name: its header cell content and its row cell content. */
		extraHead?: Snippet;
		extraCell?: Snippet<[Row]>;
	} = $props();

	let rows = $state<Row[]>([]);

	// The baseline is re-snapshotted on every load, which includes the reload
	// after a successful save — so saving also clears the dirty state.
	const tracker = createDirtyTracker(() => $state.snapshot(rows));
	const isDirty = $derived(tracker.isDirty);

	async function load() {
		clearPageError();
		const result = await fetchAll();
		if (result.ok) {
			rows = result.value.toSorted((a, b) => a.name.localeCompare(b.name));
			tracker.reset($state.snapshot(rows));
		} else setPageError(result.error.message);
	}
	const loading = load();

	// Parity with the Blazor pages: save posts every non-deleted row and
	// deletes the marked ones, then reloads.
	async function save() {
		for (const row of rows) {
			const result = row.isDeleted ? await deleteOne(row.id) : await saveOne(row);
			if (!result.ok) {
				setPageError(result.error.message);
				return;
			}
		}
		await load();
		toast.success(`${title} saved`);
	}
</script>

<UnsavedChangesGuard isDirty={() => isDirty} />

<div class="mb-4 flex items-center gap-2">
	<h1 class="mr-4 text-xl font-semibold">{title}</h1>
	<Tooltip.Root>
		<Tooltip.Trigger>
			{#snippet child({ props })}
				<Button {...props} variant="ghost" size="icon" onclick={load} aria-label="Refresh">
					<RefreshCwIcon class="size-4" />
				</Button>
			{/snippet}
		</Tooltip.Trigger>
		<Tooltip.Content>Load from server, will undo changes</Tooltip.Content>
	</Tooltip.Root>
	<Tooltip.Root>
		<Tooltip.Trigger>
			{#snippet child({ props })}
				<Button {...props} variant="ghost" size="icon" onclick={save} aria-label="Save">
					<SaveIcon class="size-4" />
				</Button>
			{/snippet}
		</Tooltip.Trigger>
		<Tooltip.Content>Save changes</Tooltip.Content>
	</Tooltip.Root>
	<Tooltip.Root>
		<Tooltip.Trigger>
			{#snippet child({ props })}
				<Button
					{...props}
					variant="ghost"
					size="icon"
					onclick={() => rows.push({ id: crypto.randomUUID(), name: '', isDeleted: false })}
					aria-label="Add"
				>
					<PlusIcon class="size-4 text-success" />
				</Button>
			{/snippet}
		</Tooltip.Trigger>
		<Tooltip.Content>Add a row</Tooltip.Content>
	</Tooltip.Root>
</div>

{#await loading then}
	<Table.Root class="max-w-3xl">
		<Table.Header>
			<Table.Row>
				<Table.Head class="w-72">Name</Table.Head>
				{#if extraHead}<Table.Head>{@render extraHead()}</Table.Head>{/if}
				<Table.Head>Usages</Table.Head>
				<Table.Head class="w-8"></Table.Head>
			</Table.Row>
		</Table.Header>
		<Table.Body>
			{#each rows as row (row.id)}
				<Table.Row class={row.isDeleted ? 'opacity-50 line-through' : ''}>
					<Table.Cell><Input bind:value={row.name} placeholder="enter name" disabled={row.isDeleted} /></Table.Cell>
					{#if extraCell}<Table.Cell>{@render extraCell(row)}</Table.Cell>{/if}
					<Table.Cell>
						<UsagesPanel headerId={row.id} editRoute={(gid) => `/EditConfiguration/${encodeURIComponent(gid)}`} />
					</Table.Cell>
					<Table.Cell>
						<Button
							variant="ghost"
							size="icon"
							onclick={() => (row.isDeleted = !row.isDeleted)}
							aria-label={row.isDeleted ? 'Undo delete' : 'Mark deleted'}
						>
							{#if row.isDeleted}<Undo2Icon class="size-4" />{:else}<Trash2Icon class="size-4" />{/if}
						</Button>
					</Table.Cell>
				</Table.Row>
			{/each}
		</Table.Body>
	</Table.Root>
{/await}
