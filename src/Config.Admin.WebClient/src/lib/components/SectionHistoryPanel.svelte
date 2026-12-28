<script lang="ts">
	import { getConfigurationHistory } from '#lib/api/adminApi.js';
	import * as Accordion from '#lib/components/ui/accordion/index.js';
	import { Button } from '#lib/components/ui/button/index.js';
	import DateTime from '#lib/components/DateTime.svelte';
	import JsonEditor from '#lib/editor/JsonEditor.svelte';
	import { namedItemsFromString } from '#lib/model/mappers.js';
	import type { Section } from '#lib/model/types.js';
	import { authorLabel } from '#lib/revert/preview.js';
	import { untrack } from 'svelte';

	/** Loads when its tab is opened (`active`) the first time, and again after a save or a revert. */
	let {
		section,
		active,
		writeCount
	}: { section: Section; active: boolean; writeCount: number } = $props();

	type HistoryEntry = {
		createdUtc: string;
		json: string;
		applications: string;
		environments: string;
		/**
		 * The author of the state this entry holds (same form as the header Version history). Shown in
		 * the one label span of the trigger: the trigger is a justify-between flex box.
		 */
		author: string;
		changeNote: string;
	};
	let entries = $state<HistoryEntry[]>([]);
	let loaded = $state(false);
	let loading = $state(false);
	let error = $state('');
	// The answer of an older request is dropped.
	let request = 0;
	/** The save count at the last load: the history is old after another save. */
	let loadedAt = -1;

	// Parity: page 1, size 10.
	async function load() {
		const mine = ++request;
		loading = true;
		error = '';
		const result = await getConfigurationHistory(section.headerId, section.id, 1, 10);
		if (mine !== request) return;
		loading = false;
		if (!result.ok) {
			error = result.error.message;
			// The old entries can miss the last save, so they must not stay beside the error.
			entries = [];
			loaded = false;
			return;
		}
		entries = (result.value.history ?? []).map((h) => ({
			createdUtc: h.createdUtc ?? '',
			json: h.json ?? '',
			applications: namedItemsFromString(h.applications).map((a) => a.name).join(', '),
			environments: namedItemsFromString(h.environments).map((e) => e.name).join(', '),
			author: authorLabel(h.updatedBy),
			changeNote: h.changeNote?.trim() ?? ''
		}));
		loaded = true;
	}

	$effect(() => {
		if (!active || section.isNew || loadedAt === writeCount) return;
		loadedAt = writeCount;
		untrack(() => void load());
	});
</script>

<div class="rounded-md border">
	<div class="flex items-center gap-2 border-b bg-muted/40 px-2 py-1">
		<Button variant="ghost" size="sm" disabled={loading || section.isNew} onclick={load}>
			{error ? 'Try again' : 'Reload'}
		</Button>
	</div>
	{#if error}
		<p role="alert" class="px-3 py-2 text-sm text-destructive">{error}</p>
	{/if}
	{#if section.isNew}
		<p class="px-3 py-2 text-sm text-muted-foreground">This section is not saved yet.</p>
	{:else if loading && !loaded}
		<p class="px-3 py-2 text-sm text-muted-foreground">Loading…</p>
	{:else if loaded && entries.length === 0}
		<p class="px-3 py-2 text-sm text-muted-foreground">No history.</p>
	{:else if entries.length > 0}
		<Accordion.Root type="multiple" class="px-2">
			{#each entries as entry, i (i)}
				<Accordion.Item value={String(i)} data-testid="section-history-entry">
					<Accordion.Trigger class="py-1 text-sm hover:no-underline">
						<!-- One label item: the trigger is a justify-between flex box (label + chevron). -->
						<span data-testid="section-history-label">
							<DateTime value={entry.createdUtc} />
							{#if entry.environments}&nbsp;· {entry.environments}{/if}
							{#if entry.applications}&nbsp;· {entry.applications}{/if}
							&nbsp;· {entry.author}
						</span>
					</Accordion.Trigger>
					{#if entry.changeNote}
						<p class="pb-1 text-xs whitespace-pre-wrap text-muted-foreground" data-testid="section-history-note">{entry.changeNote}</p>
					{/if}
					<Accordion.Content>
						<JsonEditor value={entry.json} readOnly height="auto" maxHeight="260px" />
					</Accordion.Content>
				</Accordion.Item>
			{/each}
		</Accordion.Root>
	{/if}
</div>
