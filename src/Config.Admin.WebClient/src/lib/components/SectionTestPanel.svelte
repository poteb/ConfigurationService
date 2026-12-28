<script lang="ts">
	import * as Accordion from '#lib/components/ui/accordion/index.js';
	import { Button } from '#lib/components/ui/button/index.js';
	import { Progress } from '#lib/components/ui/progress/index.js';
	import JsonEditor from '#lib/editor/JsonEditor.svelte';
	import type { SectionTestView } from '#lib/tests/sectionTests.svelte.js';

	/** The tests of the selected section. The results are in the page's test store. */
	let { view, onRun }: { view: SectionTestView; onRun: () => void } = $props();

	const results = $derived('results' in view ? view.results : []);
	const busy = $derived(view.state === 'running' || view.state === 'queued');

	// New results open their failures.
	let openPanels = $state<string[]>([]);
	$effect(() => {
		openPanels = results.flatMap((r, i) => (r.problems.length > 0 ? [String(i)] : []));
	});
</script>

<div class="rounded-md border">
	<div class="flex items-center gap-2 border-b bg-muted/40 px-2 py-1">
		<Button variant="ghost" size="sm" disabled={busy || view.state === 'empty'} onclick={onRun}>
			Run section tests
		</Button>
		{#if view.state === 'running'}
			<Progress value={(view.done / view.total) * 100} aria-label="Test progress" class="h-1 w-40" />
			<span class="text-xs text-muted-foreground">{view.done} of {view.total}</span>
		{/if}
	</div>
	{#if results.length === 0}
		<p class="px-3 py-2 text-sm text-muted-foreground">
			{#if view.state === 'empty'}
				Select an environment and an application first.
			{:else if view.state === 'stale'}
				The section was edited after the last run.
			{:else if view.state === 'queued'}
				Waiting for the tests of other sections.
			{:else if view.state === 'not-run'}
				Not run yet. There is one test per application and environment.
			{:else}
				Running…
			{/if}
		</p>
	{:else}
		<Accordion.Root type="multiple" bind:value={openPanels} class="px-3">
			{#each results as result, i (i)}
				<Accordion.Item value={String(i)} data-testid="test-result">
					<Accordion.Trigger class="py-1.5 text-sm font-normal hover:no-underline">
						<span class="flex flex-1 justify-between gap-3 pr-2">
							<span>{result.applicationName} × {result.environmentName}</span>
							{#if result.problems.length === 0}
								<strong class="text-state-good">Passed</strong>
							{:else}
								<strong class="text-state-bad">Failed</strong>
							{/if}
						</span>
					</Accordion.Trigger>
					<Accordion.Content>
						{#if result.problems.length > 0}
							<ul class="mb-2 list-disc pl-5 text-sm text-state-bad">
								{#each result.problems as problem, p (p)}
									<li>{problem}</li>
								{/each}
							</ul>
						{/if}
						<!-- Only when open: closed content stays mounted, and there can be hundreds of results. -->
						{#if result.resolvedJson && openPanels.includes(String(i))}
							<JsonEditor value={result.resolvedJson} readOnly height="auto" maxHeight="260px" />
						{/if}
					</Accordion.Content>
				</Accordion.Item>
			{/each}
		</Accordion.Root>
	{/if}
</div>
