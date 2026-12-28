<script lang="ts">
	import { Button } from '#lib/components/ui/button/index.js';
	import * as Table from '#lib/components/ui/table/index.js';
	import * as Tooltip from '#lib/components/ui/tooltip/index.js';
	import { authorLabel } from '#lib/revert/preview.js';
	import type { Revisions } from '#lib/revert/revisions.svelte.js';
	import { replacedNote } from '#lib/revert/times.js';
	import { onMount } from 'svelte';
	import DateTime from './DateTime.svelte';
	import RevertDialog from './dialogs/RevertDialog.svelte';

	/*
	 * Header-level history (spec: Revert → Admin UI): the current state first, then one page of
	 * history entries, newest first, each with "Revert to this version". The time of a row is
	 * when its state was saved (the same save as its author and change note); the replaced time
	 * is in the tooltip of the time. Shown in place of the section editor.
	 */
	let {
		headerId,
		dirty,
		locked,
		revisions,
		onClose,
		onReverted
	}: {
		headerId: string;
		dirty: boolean;
		/** The editor saves or reloads: a second revert now could end in the wrong order. */
		locked: boolean;
		revisions: Revisions;
		onClose: () => void;
		onReverted: () => void | Promise<void>;
	} = $props();

	let dialog: RevertDialog | undefined = $state();
	let heading: HTMLHeadingElement;
	// The button that opens this can be far away (below, on a narrow screen).
	onMount(() => heading.focus());

	// The editor reload starts at once (it locks the editor) and both reloads run together.
	async function reverted() {
		await Promise.all([revisions.load(1), onReverted()]);
	}
</script>

<section aria-label="Version history" class="flex flex-col">
	<div class="flex flex-wrap items-center justify-between gap-2 bg-group-none px-4 py-3.5 text-group-none-ink md:px-6">
		<h2 bind:this={heading} tabindex="-1" class="scroll-mt-40 text-lg font-bold outline-none">Version history</h2>
		<div class="flex gap-1">
			<Button variant="ghost" disabled={revisions.loading} onclick={() => revisions.load()}>Reload</Button>
			<Button variant="ghost" onclick={onClose}>Close version history</Button>
		</div>
	</div>
	<div class="px-4 py-4 md:px-6">
		{#if revisions.error}
			<p role="alert" class="text-sm text-destructive">{revisions.error}</p>
		{/if}
		{#if revisions.loading && !revisions.loaded}
			<p class="text-sm text-muted-foreground">Loading…</p>
		{/if}
		{#if revisions.loaded}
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
				{#if revisions.current}
					<Table.Row data-testid="revision-current">
						<Table.Cell class="font-medium">Current</Table.Cell>
						<Table.Cell><DateTime value={revisions.current.updatedUtc} /></Table.Cell>
						<Table.Cell>{authorLabel(revisions.current.updatedBy)}</Table.Cell>
						<Table.Cell class="whitespace-normal">{revisions.current.changeNote ?? ''}</Table.Cell>
						<Table.Cell class="text-muted-foreground">Version {revisions.current.version ?? 0}</Table.Cell>
					</Table.Row>
				{/if}
				{#each revisions.entries as entry (entry.historyId)}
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
									disabled={!revisions.current || locked}
									onclick={() =>
										dialog?.show(
											entry.historyId ?? 0,
											{ savedUtc: entry.savedUtc, replacedUtc: entry.replacedUtc },
											revisions.current?.version ?? 0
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
		{#if revisions.entries.length === 0 && revisions.page === 1}
			<p class="px-2 py-1 text-xs text-muted-foreground">No earlier versions.</p>
		{/if}
		{#if revisions.page > 1 || revisions.mayHaveOlder}
			<div class="mt-2 flex items-center gap-2 text-sm">
				<Button variant="outline" size="sm" disabled={revisions.loading || revisions.page <= 1} onclick={() => revisions.load(revisions.page - 1)}>
					Newer
				</Button>
				<span class="text-muted-foreground">Page {revisions.page}</span>
				<Button
					variant="outline"
					size="sm"
					disabled={revisions.loading || !revisions.mayHaveOlder}
					onclick={() => revisions.load(revisions.page + 1)}
				>
					Older
				</Button>
			</div>
		{/if}
		{/if}
	</div>
</section>

<RevertDialog bind:this={dialog} {headerId} onApplied={reverted} />
