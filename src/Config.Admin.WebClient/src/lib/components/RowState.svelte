<script lang="ts">
	import { rowState, stateText, type EditRow, type SavedRow } from '#lib/rows/editRows.js';

	/** What is unsaved in a row, and then why the row blocks the save. */
	let {
		id,
		row,
		saved,
		problem,
		deletedNote = ''
	}: {
		id: string;
		row: EditRow;
		saved: SavedRow | undefined;
		problem: string;
		deletedNote?: string;
	} = $props();

	const state = $derived(rowState(row, saved));
	const text = $derived(
		[stateText(row, saved), problem, state === 'deleted' ? deletedNote : ''].filter(Boolean).join('. ')
	);
	// A row that was just added is not wrong yet.
	const bad = $derived(
		state === 'deleted' || (problem !== '' && !(state === 'new' && row.name.trim() === ''))
	);
</script>

{#if text}
	<div
		{id}
		data-testid="row-state"
		class="mt-1 text-[13px] font-semibold whitespace-normal {bad ? 'text-state-bad' : 'text-state-warn'}"
	>
		{text}
	</div>
{/if}
