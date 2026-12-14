<script lang="ts">
	import { getRevisions, type RevisionCurrent, type RevisionEntry } from '#lib/api/adminApi.js';
	import { Button } from '#lib/components/ui/button/index.js';
	import * as Table from '#lib/components/ui/table/index.js';
	import * as Tooltip from '#lib/components/ui/tooltip/index.js';
	import { authorLabel } from '#lib/revert/preview.js';
	import { replacedNote } from '#lib/revert/times.js';
	import ChevronDownIcon from '@lucide/svelte/icons/chevron-down';
	import ChevronRightIcon from '@lucide/svelte/icons/chevron-right';
	import { untrack } from 'svelte';
	import DateTime from './DateTime.svelte';
	import RevertDialog from './dialogs/RevertDialog.svelte';

	/*
	 * Header-level history (spec: Revert → Admin UI): the current state first, then one page of
	 * history entries, newest first, each with "Revert to this version". The time of a row is
	 * when its state was saved (the same save as its author and change note); the replaced time
	 * is in the tooltip of the time. Collapsed by default; it loads when it is opened.
	 */
	let {
		headerId,
		dirty,
		savedCount,
		onReverted
	}: {
		headerId: string;
		dirty: boolean;
		/** Changes on every editor save: a loaded list reloads, so its current version stays fresh. */
		savedCount: number;
		onReverted: () => void | Promise<void>;
	} = $props();

	const PAGE_SIZE = 10;

	let open = $state(false);
	let loaded = $state(false);
	let loading = $state(false);
	let error = $state('');
	let page = $state(1);
	let current = $state<RevisionCurrent | null>(null);
	let entries = $state<RevisionEntry[]>([]);
	let dialog: RevertDialog | undefined = $state();

	async function load(toPage = page) {
		loading = true;
		error = '';
		const result = await getRevisions(headerId, toPage, PAGE_SIZE);
		loading = false;
		if (!result.ok) {
			error = result.error.message;
			return;
		}
		page = toPage;
		current = result.value.current ?? null;
		entries = result.value.entries ?? [];
		loaded = true;
	}

	function toggle() {
		open = !open;
		if (open && !loaded) void load(1);
	}

	let seenSavedCount: number | null = null;
	$effect(() => {
		const count = savedCount;
		if (seenSavedCount !== null && count !== seenSavedCount)
			untrack(() => {
				if (loaded) void load(1);
			});
		seenSavedCount = count;
	});

	// The editor reload starts at once (it locks the editor) and both reloads run together.
	async function reverted() {
		await Promise.all([load(1), onReverted()]);
	}
</script>

<section class="rounded-md border" aria-label="Version history">
	<div class="flex items-center gap-2 bg-muted/40 px-2 py-1">
		<Button variant="ghost" size="sm" onclick={toggle} aria-expanded={open}>
			{#if open}<ChevronDownIcon class="size-4" />{:else}<ChevronRightIcon class="size-4" />{/if}
			Version history
		</Button>
		{#if open}
			<Button variant="ghost" size="sm" disabled={loading} onclick={() => load(page)}>Reload</Button>
		{/if}
	</div>

	{#if open}
		<div class="border-t p-2">
			{#if error}
				<p role="alert" class="text-sm text-destructive">{error}</p>
			{/if}
			{#if loading && !loaded}
				<p class="text-sm text-muted-foreground">Loading…</p>
			{/if}
			{#if loaded}
				<Table.Root>
					<Table.Header>
						<Table.Row>
							<Table.Head class="w-28"></Table.Head>
							<Table.Head>Time</Table.Head>
							<Table.Head>Author</Table.Head>
							<Table.Head>Change note</Table.Head>
							<Table.Head class="w-48"></Table.Head>
						</Table.Row>
					</Table.Header>
					<Table.Body>
						{#if current}
							<Table.Row data-testid="revision-current">
								<Table.Cell class="font-medium">Current</Table.Cell>
								<Table.Cell><DateTime value={current.updatedUtc} /></Table.Cell>
								<Table.Cell>{authorLabel(current.updatedBy)}</Table.Cell>
								<Table.Cell class="whitespace-normal">{current.changeNote ?? ''}</Table.Cell>
								<Table.Cell class="text-muted-foreground">Version {current.version ?? 0}</Table.Cell>
							</Table.Row>
						{/if}
						{#each entries as entry (entry.historyId)}
							<Table.Row data-testid="revision-entry">
								<Table.Cell class="text-muted-foreground">Previous</Table.Cell>
								<!-- The saved time; the tooltip has its UTC value and the replaced time (DARK-52). -->
								<Table.Cell>
									{#if entry.savedUtc}
										<DateTime value={entry.savedUtc} note={replacedNote(entry)} />
									{:else if entry.replacedUtc}
										before <DateTime value={entry.replacedUtc} note={replacedNote(entry)} />
									{:else}
										—
									{/if}
								</Table.Cell>
								<Table.Cell>{authorLabel(entry.updatedBy)}</Table.Cell>
								<Table.Cell class="whitespace-normal">{entry.changeNote ?? ''}</Table.Cell>
								<Table.Cell>
									{#if dirty}
										<Tooltip.Root>
											<Tooltip.Trigger>
												{#snippet child({ props })}
													<span {...props}>
														<Button size="sm" variant="outline" disabled>Revert to this version</Button>
													</span>
												{/snippet}
											</Tooltip.Trigger>
											<Tooltip.Content>Save or discard your changes first</Tooltip.Content>
										</Tooltip.Root>
									{:else}
										<Button
											size="sm"
											variant="outline"
											disabled={!current}
											onclick={() =>
												dialog?.show(
													entry.historyId ?? 0,
													{ savedUtc: entry.savedUtc, replacedUtc: entry.replacedUtc },
													current?.version ?? 0
												)}
										>
											Revert to this version
										</Button>
									{/if}
								</Table.Cell>
							</Table.Row>
						{/each}
					</Table.Body>
				</Table.Root>
				{#if entries.length === 0 && page === 1}
					<p class="px-2 py-1 text-xs text-muted-foreground">No earlier versions.</p>
				{/if}
				{#if page > 1 || entries.length === PAGE_SIZE}
					<div class="mt-2 flex items-center gap-2 text-sm">
						<Button variant="outline" size="sm" disabled={loading || page <= 1} onclick={() => load(page - 1)}>
							Newer
						</Button>
						<span class="text-muted-foreground">Page {page}</span>
						<Button
							variant="outline"
							size="sm"
							disabled={loading || entries.length < PAGE_SIZE}
							onclick={() => load(page + 1)}
						>
							Older
						</Button>
					</div>
				{/if}
			{/if}
		</div>
	{/if}
</section>

<RevertDialog bind:this={dialog} {headerId} onApplied={reverted} />
