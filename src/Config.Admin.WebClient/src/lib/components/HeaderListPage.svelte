<script lang="ts">
	import { goto } from '$app/navigation';
	import { page } from '$app/state';
	import { getApplications, getEnvironments } from '#lib/api/adminApi.js';
	import AdminPage from '#lib/components/AdminPage.svelte';
	import { Button } from '#lib/components/ui/button/index.js';
	import { Input } from '#lib/components/ui/input/index.js';
	import * as Select from '#lib/components/ui/select/index.js';
	import * as Table from '#lib/components/ui/table/index.js';
	import type { EntityDescriptor } from '#lib/entities/descriptor.js';
	import { byGroupThenName, toColorGroup, type ColorGroup } from '#lib/environments/colorGroups.js';
	import type { Header } from '#lib/model/types.js';
	import { createPageState } from '#lib/pageState.svelte.js';
	import { runAllHeaderTests, runHeaderTests } from '#lib/tests/testRunner.js';
	import { onDestroy } from 'svelte';
	import EnvironmentChip from './EnvironmentChip.svelte';
	import HeaderTestStatus from './HeaderTestStatus.svelte';

	let { descriptor }: { descriptor: EntityDescriptor } = $props();

	const MAX_CHIPS = 8;

	const pageState = createPageState();
	let headers = $state.raw<Header[]>([]);
	let applications = $state<string[]>([]);
	let environments = $state<string[]>([]);
	let groups = $state.raw(new Map<string, ColorGroup>());
	let sortAscending = $state(true);
	const abort = new AbortController();
	onDestroy(() => abort.abort());

	// Filters live in the URL: /?app=…&env=…&search=… (names, encoded).
	// Unknown app/env values are ignored rather than filtering to nothing.
	const rawAppFilter = $derived(page.url.searchParams.get('app') ?? '');
	const rawEnvFilter = $derived(page.url.searchParams.get('env') ?? '');
	const appFilter = $derived(applications.includes(rawAppFilter) ? rawAppFilter : '');
	const envFilter = $derived(environments.includes(rawEnvFilter) ? rawEnvFilter : '');
	const searchFilter = $derived(page.url.searchParams.get('search') ?? '');

	function setFilter(key: 'app' | 'env' | 'search', value: string) {
		const url = new URL(page.url.href);
		if (value) url.searchParams.set(key, value);
		else url.searchParams.delete(key);
		goto(url, { replace: true, reset: false });
	}

	function resetFilters() {
		const url = new URL(page.url.href);
		url.search = '';
		goto(url, { replace: true, reset: false });
	}

	const namesOf = (items: { name?: string | null }[] | null | undefined) =>
		(items ?? [])
			.map((item) => item.name ?? '')
			.filter(Boolean)
			.sort();

	async function load() {
		// The list is the page. Without the two others only the filters and the colors are missing.
		const others = Promise.all([getApplications(), getEnvironments()]);
		const list = async () => {
			const headersResult = await descriptor.api.list();
			await others;
			return headersResult;
		};
		if (!(await pageState.run(list, (value) => void (headers = value)))) return;
		const [appsResult, envsResult] = await others;
		const missing: string[] = [];
		const reason = (result: typeof appsResult | typeof envsResult) =>
			result.ok ? 'The Admin API sent an empty answer.' : result.error.message;
		if (appsResult.ok && appsResult.value?.applications)
			applications = namesOf(appsResult.value.applications);
		else missing.push(`Could not load the applications. ${reason(appsResult)}`);
		if (envsResult.ok && envsResult.value?.environments) {
			const items = envsResult.value.environments;
			environments = namesOf(items);
			groups = new Map(items.map((e) => [e.id ?? '', toColorGroup(e.colorGroup)]));
		} else missing.push(`Could not load the environments and their colors. ${reason(envsResult)}`);
		pageState.error = missing.join('\n');
	}
	void load();

	/** The environments of all sections, each one time. */
	function environmentsOf(header: Header) {
		const byId = new Map(header.sections.flatMap((s) => s.environments).map((e) => [e.id, e.name]));
		return [...byId]
			.map(([id, name]) => ({ id, name, group: groups.get(id) ?? ('None' as const) }))
			.toSorted(byGroupThenName);
	}

	function distinctNames(header: Header, key: 'applications' | 'environments'): string[] {
		const names = new Set<string>();
		for (const section of header.sections) for (const item of section[key]) names.add(item.name);
		return [...names].sort();
	}

	const filtered = $derived(
		headers
			.filter((h) => {
				if (appFilter && !distinctNames(h, 'applications').includes(appFilter)) return false;
				if (envFilter && !distinctNames(h, 'environments').includes(envFilter)) return false;
				if (searchFilter && !h.name.toLowerCase().includes(searchFilter.toLowerCase()))
					return false;
				return true;
			})
			.toSorted((a, b) => (sortAscending ? 1 : -1) * a.name.localeCompare(b.name))
	);
</script>

<AdminPage
	title={descriptor.labels.plural}
	page={pageState}
	status={pageState.load === 'ready' ? `${filtered.length} of ${headers.length}` : ''}
	showRefresh
	onReload={load}
>
	{#snippet actions()}
		{#if descriptor.capabilities.tests}
			<Button
				size="lg"
				variant="outline"
				onclick={() => runAllHeaderTests(filtered, { signal: abort.signal })}>Test all</Button
			>
		{/if}
		<Button size="lg" href={descriptor.editRoute()}>New {descriptor.labels.singular.toLowerCase()}</Button>
	{/snippet}

	{#snippet filters()}
		{@render nameFilter('Application', 'app', appFilter, applications)}
		{@render nameFilter('Environment', 'env', envFilter, environments)}
		<Input
			class="w-full md:w-64"
			placeholder="Search"
			aria-label="Search"
			value={searchFilter}
			oninput={(e: Event) => setFilter('search', (e.currentTarget as HTMLInputElement).value)}
		/>
		{#if appFilter || envFilter || searchFilter}
			<Button variant="ghost" size="sm" onclick={resetFilters}>Reset filters</Button>
		{/if}
	{/snippet}

	<Table.Root>
		<Table.Header>
			<Table.Row>
				<Table.Head>
					<button
						type="button"
						class="font-medium hover:underline"
						onclick={() => (sortAscending = !sortAscending)}
					>
						Name {sortAscending ? '▲' : '▼'}
					</button>
				</Table.Head>
				<Table.Head>Environments</Table.Head>
				<Table.Head>Applications</Table.Head>
				{#if descriptor.capabilities.tests}
					<Table.Head>Tests</Table.Head>
				{/if}
			</Table.Row>
		</Table.Header>
		<Table.Body>
			{#each filtered as header (header.id)}
				{@const chips = environmentsOf(header)}
				{@const applicationNames = distinctNames(header, 'applications').join(', ')}
				<Table.Row>
					<Table.Cell class="min-w-48 whitespace-normal">
						<a
							class="font-semibold break-all text-link underline underline-offset-3"
							href={descriptor.editRoute(header.id)}>{header.name.trim() || '(no name)'}</a
						>
						{#if !header.isActive}
							<div class="mt-1 text-[13px] font-semibold text-muted-foreground">Inactive</div>
						{/if}
					</Table.Cell>
					<Table.Cell class="min-w-64 whitespace-normal">
						<span class="flex flex-wrap items-center gap-1">
							{#each chips.slice(0, MAX_CHIPS) as chip (chip.id)}
								<EnvironmentChip name={chip.name} group={chip.group} />
							{/each}
							{#if chips.length > MAX_CHIPS}
								<span
									class="text-muted-foreground"
									title={chips.slice(MAX_CHIPS).map((c) => c.name).join(', ')}
									>+{chips.length - MAX_CHIPS}</span
								>
							{/if}
						</span>
					</Table.Cell>
					<Table.Cell class="min-w-56 text-[13px] whitespace-normal text-muted-foreground">
						<span class="line-clamp-2" title={applicationNames || undefined}>{applicationNames}</span>
					</Table.Cell>
					{#if descriptor.capabilities.tests}
						<Table.Cell>
							<HeaderTestStatus
								headerId={header.id}
								onRun={() => runHeaderTests(header, { signal: abort.signal })}
							/>
						</Table.Cell>
					{/if}
				</Table.Row>
			{:else}
				<Table.Row>
					<Table.Cell colspan={4} class="text-muted-foreground">
						{headers.length === 0
							? `There are no ${descriptor.labels.plural.toLowerCase()}.`
							: `No ${descriptor.labels.plural.toLowerCase()} match the filters.`}
					</Table.Cell>
				</Table.Row>
			{/each}
		</Table.Body>
	</Table.Root>
</AdminPage>

{#snippet nameFilter(label: string, key: 'app' | 'env', value: string, names: string[])}
	<Select.Root type="single" {value} onValueChange={(v: string) => setFilter(key, v)}>
		<Select.Trigger class="w-[calc(50%-4px)] md:w-48" aria-label={`${label}: ${value || 'all'}`}>
			<span class="truncate">{value || `${label}: all`}</span>
		</Select.Trigger>
		<Select.Content>
			<Select.Item value=""><i>all</i></Select.Item>
			{#each names as name (name)}
				<Select.Item value={name}>{name}</Select.Item>
			{/each}
		</Select.Content>
	</Select.Root>
{/snippet}
