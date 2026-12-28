<script lang="ts">
	import { getDependencyGraph } from '#lib/api/adminApi.js';
	import { Button } from '#lib/components/ui/button/index.js';
	import { setPageError } from '#lib/stores/pageError.svelte.js';
	import { untrack } from 'svelte';

	/*
	 * The configurations that reference an entity. `auto`: loads by itself once it is shown (the
	 * editor). Else on a click: the Applications and Environments pages have one panel per row.
	 */
	let {
		headerId,
		editRoute,
		auto = false,
		refreshKey = ''
	}: {
		headerId: string;
		editRoute: (gid: string) => string;
		auto?: boolean;
		/** Loads again when it changes. References are by name, so the editor passes the saved name. */
		refreshKey?: string;
	} = $props();

	let loaded = $state(false);
	let failed = $state(false);
	let usages = $state<{ fromId: string; fromName: string }[]>([]);
	// The answer of an older request is dropped.
	let request = 0;

	async function load() {
		const mine = ++request;
		failed = false;
		const result = await getDependencyGraph();
		if (mine !== request) return;
		if (!result.ok) {
			if (auto) failed = true;
			else setPageError(result.error.message);
			return;
		}
		usages = (result.value.edges ?? [])
			.filter((e) => e.toId === headerId)
			.map((e) => ({ fromId: e.fromId ?? '', fromName: e.fromName ?? '' }));
		loaded = true;
	}

	// Derived: a new header object with the same id must not load again.
	const target = $derived(`${headerId}|${refreshKey}`);
	$effect(() => {
		void target;
		request++;
		loaded = false;
		usages = [];
		if (auto) untrack(() => void load());
	});
</script>

{#if auto && failed}
	<p role="alert" class="text-sm text-destructive">Could not find the usages.</p>
	<Button variant="outline" size="sm" class="self-start" onclick={load}>Try again</Button>
{:else if auto && !loaded}
	<p role="status" class="text-sm text-muted-foreground">Finding usages…</p>
{:else if !loaded}
	<Button variant="outline" size="sm" onclick={load}>Load usages</Button>
{:else if usages.length === 0}
	<span class="text-sm text-muted-foreground">No usages</span>
{:else}
	<span class={auto ? 'flex max-h-72 flex-col gap-1.5 overflow-y-auto' : 'flex flex-wrap gap-3'}>
		{#each usages as usage (usage.fromId)}
			<a
				class={auto
					? 'text-sm break-all text-link underline underline-offset-3'
					: 'text-sm text-primary hover:underline'}
				href={editRoute(usage.fromId)}
			>
				{usage.fromName}
			</a>
		{/each}
	</span>
{/if}
