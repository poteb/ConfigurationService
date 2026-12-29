<script lang="ts">
	import {
		addApiKey,
		changeApiKey,
		copyApiKey,
		deleteApiKey,
		getApiKeys,
		showApiKey
	} from '#lib/api/adminApi.js';
	import { fail, ok, type ApiError, type ApiResult } from '#lib/api/client.js';
	import { generateApiKey } from '#lib/apikeys.js';
	import { copyText } from '#lib/clipboard.js';
	import AdminPage from '#lib/components/AdminPage.svelte';
	import ConfirmDialog from '#lib/components/dialogs/ConfirmDialog.svelte';
	import RowState from '#lib/components/RowState.svelte';
	import { Button } from '#lib/components/ui/button/index.js';
	import { Input } from '#lib/components/ui/input/index.js';
	import * as Table from '#lib/components/ui/table/index.js';
	import { createPageState } from '#lib/pageState.svelte.js';
	import { isKeyChanged, isRenamed, plural, writeOrder } from '#lib/rows/editRows.js';
	import { createRowTable, nameFieldId } from '#lib/rows/rowTable.svelte.js';
	import { cn } from '#lib/utils.js';
	import { onDestroy } from 'svelte';
	import { toast } from 'svelte-sonner';

	/**
	 * The id is only of this page: the API has none. A row without a `key` has a stored key that is
	 * hidden: it is not on the page at all. The calls use the stored name and version (`savedRow`),
	 * never the name field: with an unsaved rename, it can hold the name of another key.
	 */
	type KeyRow = { id: string; name: string; key?: string; version?: string; isDeleted: boolean };
	const newRow = (row: Omit<KeyRow, 'id' | 'isDeleted'>): KeyRow => ({
		id: crypto.randomUUID(),
		isDeleted: false,
		...row
	});

	const page = createPageState();
	const table = createRowTable<KeyRow>();
	let saving = $state(false);
	let deleteOpen = $state(false);
	/** The rows that wait for their key from the server. */
	let waiting = $state<string[]>([]);
	/** After a save that was refused or stopped, the page does not know what is stored now. */
	let outdated = false;
	/** The last click on Copy: an answer that comes after a newer click must not go to the clipboard. */
	let copyClick = 0;
	onDestroy(() => copyClick++);

	const deleted = $derived(table.changed.filter((row) => row.isDeleted));
	const kept = $derived(table.changed.filter((row) => !row.isDeleted));
	// Not in `writeOrder`: a row that keeps its name waits for no other row.
	const keyOnly = $derived(kept.filter((row) => !isRenamed(row, table.savedRow(row.id))));
	const named = $derived(
		writeOrder(
			kept.filter((row) => isRenamed(row, table.savedRow(row.id))),
			table.savedRow
		)
	);

	const load = () =>
		page.run(getApiKeys, ({ keys }) => {
			// Not as an empty list. An older Admin API has another answer, with all keys in it.
			if (!Array.isArray(keys)) return 'The Admin API sent no list of API keys.';
			table.setSaved(keys.map((k) => newRow({ name: k.name ?? '', version: k.version ?? '' })));
			outdated = false;
		});
	void load();

	function requestSave() {
		if (!table.canSave || saving) return;
		if (!named) {
			page.error =
				'Two or more rows swap their names. Give one of them another name and save. Then give it the name that you want, and save again.';
			return;
		}
		if (deleted.length > 0) deleteOpen = true;
		else void save();
	}

	const incomplete = <T,>(): ApiResult<T> =>
		fail({ kind: 'invalid-json', message: 'The Admin API sent an incomplete answer.' });

	/** The value is what is stored now; undefined for a delete. */
	async function write(row: KeyRow): Promise<ApiResult<{ name: string; version: string } | void>> {
		const saved = table.savedRow(row.id);
		if (saved && row.isDeleted) return deleteApiKey(saved.name, saved.version ?? '');
		const result = saved
			? await changeApiKey({
					name: saved.name,
					version: saved.version ?? '',
					newName: isRenamed(row, saved) ? row.name.trim() : null,
					newKey: isKeyChanged(row, saved) ? (row.key?.trim() ?? null) : null
				})
			: await addApiKey(row.name.trim(), row.key?.trim() ?? '');
		if (!result.ok) return result;
		const { name, version } = result.value ?? {};
		return name == null || !version ? incomplete() : ok({ name, version });
	}

	/** The server refused this row only. */
	const isRefusal = (error: ApiError) => error.status === 400 || error.status === 409;

	/**
	 * One call for each changed row. The deletes go first, so a new row can take the name of a deleted
	 * one. A refused row does not stop the save: the other keys have nothing to do with it.
	 */
	async function save() {
		saving = true;
		page.error = '';
		const pending = [...deleted, ...keyOnly, ...(named ?? [])];
		const errors: string[] = [];
		let done = 0;
		let conflict = false;
		for (const row of pending) {
			const result = await write(row);
			if (result.ok) {
				// The next write of this row needs the new version, also when the list is not loaded again.
				table.markWritten(row.id, result.value ?? undefined);
				done++;
				continue;
			}
			errors.push(result.error.message);
			if (!isRefusal(result.error)) break;
			conflict ||= result.error.status === 409;
		}
		if (errors.length === 0) {
			toast.success('API keys saved');
			await load();
		} else {
			outdated = true;
			page.error = [
				`Saved ${done} of ${plural(pending.length, 'change')}.`,
				...errors,
				conflict ? 'Discard changes to load the current list.' : ''
			]
				.filter(Boolean)
				.join('\n');
		}
		saving = false;
	}

	/** One request at a time for each row: the server records every request. */
	async function whileWaiting(row: KeyRow, request: (saved: KeyRow) => Promise<void>) {
		const saved = table.savedRow(row.id);
		if (!saved || waiting.includes(row.id)) return;
		waiting.push(row.id);
		try {
			await request(saved);
		} finally {
			waiting = waiting.filter((id) => id !== row.id);
		}
	}

	function keyOf(result: Awaited<ReturnType<typeof showApiKey>>): ApiResult<{ key: string; version: string }> {
		if (!result.ok) return result;
		const { key, version } = result.value ?? {};
		return key == null || !version ? incomplete() : ok({ key, version });
	}

	/**
	 * Whether the answer to a request for the key of a row still belongs to that row. The row can be written,
	 * loaded again, marked for delete or have a new key since the click.
	 */
	function isCurrent(id: string, saved: KeyRow): boolean {
		const now = table.rows.find((r) => r.id === id);
		if (!now || now.isDeleted || now.key !== undefined) return false;
		return table.savedRow(id)?.version === saved.version;
	}

	const showKey = (row: KeyRow) =>
		whileWaiting(row, async (saved) => {
			const result = keyOf(await showApiKey(saved.name));
			if (saving || !isCurrent(row.id, saved)) return;
			if (!result.ok) page.error = result.error.message;
			// With the version: from here, the user edits what is stored now, not what was loaded.
			else table.setStoredKey(row.id, result.value.key, result.value.version);
		});

	const copied = (done: boolean) =>
		done
			? toast.success('Key copied to clipboard')
			: toast.error('Could not copy. Use Show and copy the key by hand.');

	async function copyKey(row: KeyRow) {
		const click = ++copyClick;
		if (row.key !== undefined) {
			copied(await copyText(row.key));
			return;
		}
		await whileWaiting(row, async (saved) => {
			const request = copyApiKey(saved.name).then(keyOf);
			let current = false;
			const key = request.then((result) => {
				// Else the key can be an old one, or it replaces what the user copied after it.
				current = click === copyClick && isCurrent(row.id, saved);
				if (!result.ok || !current) throw new Error('nothing to copy');
				return result.value.key;
			});
			const [done, result] = await Promise.all([copyText(key), request]);
			if (current && !result.ok) page.error = result.error.message;
			else if (current) copied(done);
			// With a newer click, that one has its own message.
			else if (click === copyClick) toast.error('The key was not copied: the row changed. Copy it again.');
		});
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
		if (outdated) void load();
	}}
>
	{#snippet actions()}
		<Button size="lg" variant="outline" onclick={() => table.add(newRow({ name: '', key: generateApiKey() }))}>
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
						{#if row.key === undefined}
							<span class="text-muted-foreground" data-testid="hidden-key">Hidden</span>
						{:else}
							<Input
								bind:value={row.key}
								placeholder="enter key"
								aria-label="Key"
								class="font-mono md:text-xs"
								disabled={row.isDeleted}
							/>
						{/if}
					</Table.Cell>
					<Table.Cell class="text-right">
						{#if !row.isDeleted}
							{#if row.key === undefined}
								<Button
									variant="ghost"
									size="sm"
									disabled={waiting.includes(row.id)}
									onclick={() => showKey(row)}
								>
									Show
								</Button>
							{:else if saved && !isKeyChanged(row, saved)}
								<Button variant="ghost" size="sm" onclick={() => table.setStoredKey(row.id, undefined)}>
									Hide
								</Button>
							{/if}
							<Button
								variant="ghost"
								size="sm"
								disabled={row.key === undefined && waiting.includes(row.id)}
								onclick={() => copyKey(row)}
							>
								Copy
							</Button>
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
