<script lang="ts">
	import { Checkbox } from '#lib/components/ui/checkbox/index.js';
	import { Input } from '#lib/components/ui/input/index.js';
	import * as Tabs from '#lib/components/ui/tabs/index.js';
	import JsonEditor from '#lib/editor/JsonEditor.svelte';
	import type { EntityDescriptor } from '#lib/entities/descriptor.js';
	import {
		bandGroup,
		bandTitle,
		byGroupThenName,
		GROUP_CLASS,
		type ColorGroup
	} from '#lib/environments/colorGroups.js';
	import type { NamedItem, Section } from '#lib/model/types.js';
	import type { ParsedRef } from '#lib/refs/refGrammar.js';
	import type { SectionTests } from '#lib/tests/sectionTests.svelte.js';
	import { cn } from '#lib/utils.js';
	import CopyIcon from '@lucide/svelte/icons/copy';
	import Trash2Icon from '@lucide/svelte/icons/trash-2';
	import Undo2Icon from '@lucide/svelte/icons/undo-2';
	import EnvironmentChip from './EnvironmentChip.svelte';
	import SectionHistoryPanel from './SectionHistoryPanel.svelte';
	import SectionItemsPicker from './SectionItemsPicker.svelte';
	import SectionTestPanel from './SectionTestPanel.svelte';

	/*
	 * The selected section. The page mounts one instance per section (`{#key section.id}`): the JSON
	 * editor keeps an undo history, which must not reach into another section.
	 */
	let {
		section = $bindable(),
		position,
		count,
		descriptor,
		allApplications,
		allEnvironments,
		groupOf,
		encryptionForced,
		canUndo,
		showHistory,
		writeCount,
		tests,
		tab = $bindable(),
		onUndo,
		onDuplicate,
		onToggleDelete,
		onRefClick,
		getNameSuggestions,
		getPathSuggestions,
		getSecretNameSuggestions
	}: {
		section: Section;
		position: number;
		count: number;
		descriptor: EntityDescriptor;
		allApplications: NamedItem[] | null;
		allEnvironments: NamedItem[] | null;
		groupOf: (environmentId: string) => ColorGroup;
		/** The header (or the settings) encrypts every section. */
		encryptionForced: boolean;
		canUndo: boolean;
		showHistory: boolean;
		writeCount: number;
		tests: SectionTests;
		tab: string;
		onUndo: () => void;
		onDuplicate: () => void;
		onToggleDelete: () => void;
		onRefClick: (ref: ParsedRef, newTab: boolean) => void;
		getNameSuggestions: (filter: string) => string[];
		getPathSuggestions: (configName: string, filter: string) => string[];
		getSecretNameSuggestions: (filter: string) => string[];
	} = $props();

	const environments = $derived(
		section.environments
			.map((e) => ({ id: e.id, name: e.name, group: groupOf(e.id) }))
			.toSorted(byGroupThenName)
	);
	const applications = $derived(
		section.applications.toSorted((a, b) => a.name.localeCompare(b.name))
	);
	const groups = $derived(environments.map((e) => e.group));
	const title = $derived(bandTitle(groups));
	const positionText = $derived(`Section ${position} of ${count}`);

	const bandButton =
		'inline-flex min-h-9 items-center gap-1.5 rounded-sm px-2 text-[13px] font-semibold whitespace-nowrap outline-none hover:bg-current/10 focus-visible:ring-2 focus-visible:ring-current disabled:pointer-events-none disabled:opacity-50';
	const tabTrigger =
		'h-[34px] flex-none rounded-sm border-0 px-3 text-[13.5px] font-semibold text-foreground dark:text-foreground data-[state=active]:bg-muted data-[state=active]:shadow-none dark:data-[state=active]:bg-muted';
</script>

<div
	data-testid="section-band"
	data-color-group={bandGroup(groups)}
	class={cn(
		'flex flex-wrap items-center justify-between gap-x-4 gap-y-2 px-4 py-3.5 md:px-6',
		GROUP_CLASS[bandGroup(groups)]
	)}
>
	<h2 class="flex flex-col">
		{#if title}
			<span class="text-lg leading-tight font-bold">{title}</span>
			<span class="text-[13.5px]">{positionText}</span>
		{:else}
			<span class="text-lg leading-tight font-bold">{positionText}</span>
		{/if}
	</h2>
	<div class="-mx-2 flex flex-wrap gap-x-1">
		<button type="button" class={bandButton} disabled={!canUndo} onclick={onUndo}>
			<Undo2Icon class="size-4" />Undo section changes
		</button>
		<button type="button" class={bandButton} onclick={onDuplicate}>
			<CopyIcon class="size-4" />Duplicate section
		</button>
		<button type="button" class={bandButton} onclick={onToggleDelete}>
			<Trash2Icon class="size-4" />{section.deleted ? 'Undo section delete' : 'Delete section'}
		</button>
	</div>
</div>

{#if section.deleted}
	<p class="px-4 py-5 text-sm md:px-6" data-testid="section-deleted">
		This section is deleted when you save. "Undo section delete" keeps it.
	</p>
{:else}
	<div class="flex flex-col gap-4 px-4 pt-5 pb-8 md:px-6">
		<div class="flex flex-wrap gap-x-6 gap-y-4">
			<div class="flex flex-[1_1_260px] flex-col gap-1.5" data-testid="section-environments">
				<div class="flex items-center gap-2 text-[13px] text-muted-foreground">
					<span>Environments</span>
					<SectionItemsPicker
						label="environments"
						all={allEnvironments}
						selected={section.environments}
						onChange={(items) => (section.environments = items)}
					/>
				</div>
				<div class="flex flex-wrap gap-1.5">
					{#each environments as environment (environment.id)}
						<EnvironmentChip name={environment.name} group={environment.group} class="px-2.5 py-1" />
					{:else}
						<span class="text-sm text-state-warn">None selected</span>
					{/each}
				</div>
			</div>
			<div class="flex flex-[1_1_260px] flex-col gap-1.5" data-testid="section-applications">
				<div class="flex items-center gap-2 text-[13px] text-muted-foreground">
					<span>Applications</span>
					<SectionItemsPicker
						label="applications"
						all={allApplications}
						selected={section.applications}
						onChange={(items) => (section.applications = items)}
					/>
				</div>
				<div class="flex flex-wrap gap-1.5">
					{#each applications as application (application.id)}
						<span class="rounded-sm bg-secondary px-2.5 py-1 text-[13px] font-medium break-all text-secondary-foreground"
							>{application.name}</span
						>
					{:else}
						<span class="text-sm text-state-warn">None selected</span>
					{/each}
				</div>
			</div>
		</div>

		{#if descriptor.capabilities.jsonEditor}
			<Tabs.Root bind:value={tab} class="gap-3.5">
				<div class="flex flex-wrap items-center justify-between gap-2">
					<Tabs.List class="h-auto gap-1 bg-transparent p-0">
						<Tabs.Trigger value="json" class={tabTrigger}>JSON</Tabs.Trigger>
						{#if descriptor.capabilities.tests}
							<Tabs.Trigger value="tests" class={tabTrigger}>Tests</Tabs.Trigger>
						{/if}
						{#if showHistory}
							<Tabs.Trigger value="history" class={tabTrigger}>History</Tabs.Trigger>
						{/if}
					</Tabs.List>
					{#if descriptor.capabilities.encryption}
						<label
							class="flex min-h-9 items-center gap-2 text-sm"
							title={encryptionForced ? 'The configuration encrypts every section' : undefined}
						>
							<Checkbox bind:checked={section.isJsonEncrypted} disabled={encryptionForced} />
							Encrypt this section
						</label>
					{/if}
				</div>
				<!-- Stays mounted under the other tabs, so its undo history is kept. -->
				<Tabs.Content value="json">
					<JsonEditor
						value={section.json}
						onChange={(v) => (section.json = v)}
						height="max(400px, calc(100dvh - 24rem))"
						{onRefClick}
						{getNameSuggestions}
						{getPathSuggestions}
						{getSecretNameSuggestions}
					/>
				</Tabs.Content>
				{#if descriptor.capabilities.tests}
					<Tabs.Content value="tests">
						<SectionTestPanel view={tests.view(section)} onRun={() => tests.run(section)} />
					</Tabs.Content>
				{/if}
				{#if showHistory}
					<Tabs.Content value="history">
						<SectionHistoryPanel {section} active={tab === 'history'} {writeCount} />
					</Tabs.Content>
				{/if}
			</Tabs.Root>
		{:else}
			<label class="flex flex-col gap-1.5 text-[13px] text-muted-foreground">
				Secret value
				<Input class="text-foreground" bind:value={section.value} />
			</label>
		{/if}
	</div>
{/if}
