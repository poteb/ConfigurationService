<script lang="ts">
	import { Input } from '#lib/components/ui/input/index.js';
	import { filterByName, type UncoveredItem } from '#lib/model/coverage.js';

	/** The applications and environments that no section covers: counts, and the names on request. */
	let {
		applications,
		environments
	}: {
		/** null: the list of all applications (or environments) could not be loaded. */
		applications: UncoveredItem[] | null;
		environments: UncoveredItem[] | null;
	} = $props();

	let open = $state(false);
	let filter = $state('');

	const total = $derived((applications?.length ?? 0) + (environments?.length ?? 0));

	const count = (names: UncoveredItem[] | null, one: string, many: string) =>
		names === null ? `${many}: not available` : `${names.length} ${names.length === 1 ? one : many}`;
</script>

<span>{count(applications, 'application', 'applications')}</span>
<span>{count(environments, 'environment', 'environments')}</span>
{#if total > 0}
	<button
		type="button"
		aria-expanded={open}
		aria-controls="uncovered-list"
		class="self-start rounded-sm py-0.5 text-link underline underline-offset-3 outline-none focus-visible:ring-2 focus-visible:ring-ring"
		onclick={() => (open = !open)}>{open ? 'Hide the list' : 'Show what is missing'}</button
	>
	{#if open}
		<div id="uncovered-list" class="flex flex-col gap-2.5 rounded-sm bg-muted p-3 text-[13px]">
			<Input bind:value={filter} placeholder={`Filter ${total} names`} aria-label="Filter what is missing" />
			{#each [{ label: 'Environments', names: environments }, { label: 'Applications', names: applications }] as list (list.label)}
				{#if list.names && list.names.length > 0}
					{@const shown = filterByName(list.names, filter)}
					<div>
						<h4 class="font-semibold">{list.label}</h4>
						<ul class="max-h-48 overflow-y-auto" aria-label={`${list.label} not covered`}>
							{#each shown as item (item.id)}
								<li class="break-all">{item.name}</li>
							{:else}
								<li class="text-muted-foreground">No match</li>
							{/each}
						</ul>
					</div>
				{/if}
			{/each}
		</div>
	{/if}
{/if}
