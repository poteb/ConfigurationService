<script lang="ts">
	import { Button } from '#lib/components/ui/button/index.js';
	import * as Tooltip from '#lib/components/ui/tooltip/index.js';
	import { plural } from '#lib/rows/editRows.js';
	import { getTestState } from '#lib/stores/testState.svelte.js';

	/** The tests of all sections of one configuration, in the list. */
	let { headerId, onRun }: { headerId: string; onRun: () => void } = $props();

	const state = $derived(getTestState(headerId));
</script>

{#if state.status === 'NotStarted'}
	<Button variant="ghost" size="sm" class="-ml-2.5" onclick={onRun}>Run tests</Button>
{:else if state.status === 'InProgress'}
	<span class="text-muted-foreground">Running…</span>
{:else if state.status === 'Complete'}
	<span class="font-semibold text-state-good">Passed</span>
{:else}
	<Tooltip.Root>
		<Tooltip.Trigger
			class="rounded-sm font-semibold text-state-bad outline-none focus-visible:ring-2 focus-visible:ring-ring"
		>
			{plural(state.problems.length, 'problem')}
		</Tooltip.Trigger>
		<Tooltip.Content>
			<div class="max-w-96 whitespace-pre-line">{state.problems.join('\n')}</div>
		</Tooltip.Content>
	</Tooltip.Root>
{/if}
