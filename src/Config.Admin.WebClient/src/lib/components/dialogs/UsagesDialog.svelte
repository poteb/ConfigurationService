<script lang="ts">
	import * as Dialog from '#lib/components/ui/dialog/index.js';
	import { Input } from '#lib/components/ui/input/index.js';
	import { configurationDescriptor } from '#lib/entities/descriptor.js';
	import { filterByName } from '#lib/model/coverage.js';
	import type { Usage } from '#lib/usages.svelte.js';

	/** The configurations that use one application or environment. */
	let {
		open = $bindable(false),
		name,
		usages
	}: { open?: boolean; name: string; usages: Usage[] } = $props();

	const FILTER_FROM = 9;
	let filter = $state('');
	const shown = $derived(filterByName(usages, filter));

	$effect(() => {
		if (open) filter = '';
	});
</script>

<Dialog.Root bind:open>
	<Dialog.Content class="sm:max-w-md">
		<Dialog.Header>
			<Dialog.Title class="pr-8 break-all">
				{usages.length === 1 ? '1 configuration uses' : `${usages.length} configurations use`}
				{name}
			</Dialog.Title>
		</Dialog.Header>
		{#if usages.length >= FILTER_FROM}
			<Input bind:value={filter} placeholder={`Filter ${usages.length} names`} aria-label="Filter names" />
		{/if}
		<ul class="flex max-h-72 flex-col gap-1.5 overflow-y-auto" aria-label={`Configurations that use ${name}`}>
			{#each shown as usage (usage.id)}
				<li>
					<!-- Closed first: the dialog about unsaved changes must not open under this one. -->
					<a
						class="break-all text-link underline underline-offset-3"
						href={configurationDescriptor.editRoute(usage.id)}
						onclick={() => (open = false)}>{usage.name.trim() || '(no name)'}</a
					>
				</li>
			{:else}
				<li class="text-muted-foreground">No match</li>
			{/each}
		</ul>
	</Dialog.Content>
</Dialog.Root>
