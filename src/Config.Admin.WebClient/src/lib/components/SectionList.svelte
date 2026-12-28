<script lang="ts">
	import { Button } from '#lib/components/ui/button/index.js';
	import { validateJson } from '#lib/editor/format.js';
	import type { EntityDescriptor } from '#lib/entities/descriptor.js';
	import { byGroupThenName, type ColorGroup } from '#lib/environments/colorGroups.js';
	import type { Section } from '#lib/model/types.js';
	import type { SectionTests } from '#lib/tests/sectionTests.svelte.js';
	import { cn } from '#lib/utils.js';
	import ArrowDownUpIcon from '@lucide/svelte/icons/arrow-down-up';
	import PlayIcon from '@lucide/svelte/icons/play';
	import PlusIcon from '@lucide/svelte/icons/plus';
	import EnvironmentChip from './EnvironmentChip.svelte';

	let {
		sections,
		selectedId,
		descriptor,
		groupOf,
		isChanged,
		tests,
		onSelect,
		onAdd,
		onReorder,
		onTestAll
	}: {
		sections: Section[];
		/** Empty while the version history is open. */
		selectedId: string;
		descriptor: EntityDescriptor;
		groupOf: (environmentId: string) => ColorGroup;
		isChanged: (section: Section) => boolean;
		tests: SectionTests;
		onSelect: (id: string) => void;
		onAdd: () => void;
		onReorder: () => void;
		onTestAll: () => void;
	} = $props();

	const MAX_CHIPS = 8;

	type State = { text: string; tone: string };
	const good = 'text-state-good';
	const warn = 'text-state-warn';
	const bad = 'text-state-bad';
	const muted = 'text-muted-foreground';

	function stateOf(section: Section): State | null {
		const changed = isChanged(section);
		if (section.deleted) return { text: 'Deleted on save', tone: bad };
		if (descriptor.capabilities.jsonEditor) {
			const { status } = validateJson(section.json);
			if (status === 'invalid') return { text: 'Invalid JSON', tone: bad };
			if (status === 'empty') return { text: 'Empty JSON', tone: bad };
		}
		if (!descriptor.capabilities.tests) return changed ? { text: 'Edited', tone: warn } : null;
		const view = tests.view(section);
		switch (view.state) {
			case 'running':
				return { text: `Running ${view.done} of ${view.total} tests`, tone: muted };
			case 'queued':
				return { text: 'Tests waiting', tone: muted };
			case 'passed':
				return { text: `${view.total} of ${view.total} tests passed`, tone: good };
			case 'failed':
				return { text: `${view.failed} of ${view.total} tests failed`, tone: bad };
			case 'empty':
				return { text: 'Covers no application and environment', tone: warn };
			default:
				return changed || view.state === 'stale'
					? { text: 'Edited, tests not run', tone: warn }
					: { text: 'Tests not run', tone: muted };
		}
	}
</script>

<div class="flex items-center justify-between px-1">
	<h2 class="text-lg font-bold">Sections</h2>
	<div class="flex">
		<Button
			variant="ghost"
			size="icon"
			aria-label="Reorder sections"
			title="Reorder sections"
			disabled={sections.filter((s) => !s.deleted).length <= 1}
			onclick={onReorder}><ArrowDownUpIcon /></Button
		>
		<Button variant="ghost" size="icon" aria-label="Add section" title="Add section" onclick={onAdd}>
			<PlusIcon />
		</Button>
	</div>
</div>

<ol class="flex flex-col gap-1.5">
	{#each sections as section, i (section.id)}
		{@const environments = section.environments
			.map((e) => ({ id: e.id, name: e.name, group: groupOf(e.id) }))
			.toSorted(byGroupThenName)}
		{@const applications = section.applications.map((a) => a.name).toSorted().join(', ')}
		{@const state = stateOf(section)}
		<li>
			<button
				type="button"
				data-testid="section-card"
				aria-current={section.id === selectedId ? 'true' : undefined}
				onclick={() => onSelect(section.id)}
				class={cn(
					'flex w-full flex-col items-start gap-1.5 rounded-sm border border-transparent px-3 py-2.5 text-left text-[13.5px] outline-none hover:bg-muted/60 focus-visible:ring-2 focus-visible:ring-ring',
					section.id === selectedId && 'border-ring bg-muted hover:bg-muted'
				)}
			>
				<span class={cn('flex flex-wrap items-center gap-1', section.deleted && 'line-through opacity-60')}>
					<strong class="min-w-4 text-[15px]"><span class="sr-only">Section </span>{i + 1}</strong>
					{#each environments.slice(0, MAX_CHIPS) as environment (environment.id)}
						<EnvironmentChip name={environment.name} group={environment.group} />
					{:else}
						<span class="text-muted-foreground">No environments</span>
					{/each}
					{#if environments.length > MAX_CHIPS}
						<span
							class="text-muted-foreground"
							title={environments.slice(MAX_CHIPS).map((e) => e.name).join(', ')}
							>+{environments.length - MAX_CHIPS}</span
						>
					{/if}
				</span>
				<span
					class={cn('line-clamp-2', section.deleted && 'line-through opacity-60')}
					title={applications || undefined}>{applications || 'No applications'}</span
				>
				{#if state}
					<span class="font-semibold {state.tone}" data-testid="section-state">{state.text}</span>
				{/if}
			</button>
		</li>
	{/each}
</ol>

{#if descriptor.capabilities.tests}
	<div class="px-1">
		<Button size="lg" variant="outline" disabled={tests.busy || sections.length === 0} onclick={onTestAll}>
			<PlayIcon />Test all sections
		</Button>
	</div>
{/if}
