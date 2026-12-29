<script lang="ts">
	import { getDependencyGraph } from '#lib/api/adminApi.js';
	import { Button } from '#lib/components/ui/button/index.js';
	import { untrack } from 'svelte';

	/* The configurations that reference the entity of an editor. Loads by itself once it is shown. */
	let {
		headerId,
		editRoute,
		refreshKey = ''
	}: {
		headerId: string;
		editRoute: (gid: string) => string;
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
			failed = true;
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
		untrack(() => void load());
	});
</script>

{#if failed}
	<p role="alert" class="text-sm text-destructive">Could not find the usages.</p>
	<Button variant="outline" size="sm" class="self-start" onclick={load}>Try again</Button>
{:else if !loaded}
	<p role="status" class="text-sm text-muted-foreground">Finding usages…</p>
{:else if usages.length === 0}
	<span class="text-sm text-muted-foreground">No usages</span>
{:else}
	<span class="flex max-h-72 flex-col gap-1.5 overflow-y-auto">
		{#each usages as usage (usage.fromId)}
			<a
				class="text-sm break-all text-link underline underline-offset-3"
				href={editRoute(usage.fromId)}
			>
				{usage.fromName}
			</a>
		{/each}
	</span>
{/if}
