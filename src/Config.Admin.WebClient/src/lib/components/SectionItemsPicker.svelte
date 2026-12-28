<script lang="ts">
	import * as Select from '#lib/components/ui/select/index.js';
	import type { NamedItem } from '#lib/model/types.js';
	import { Select as SelectPrimitive } from 'bits-ui';

	/** The "Change" link of a section: selects its applications or environments. */
	let {
		label,
		all,
		selected,
		onChange
	}: {
		/** "environments" or "applications". */
		label: string;
		/** null: could not be loaded. A change could then only remove what is selected. */
		all: NamedItem[] | null;
		selected: NamedItem[];
		onChange: (items: NamedItem[]) => void;
	} = $props();

	const sorted = $derived((all ?? []).toSorted((a, b) => a.name.localeCompare(b.name)));

	function select(ids: string[]) {
		onChange(sorted.filter((item) => ids.includes(item.id)));
	}
</script>

{#if all === null}
	<span>(not available)</span>
{:else}
	<Select.Root type="multiple" value={selected.map((item) => item.id)} onValueChange={select}>
		<SelectPrimitive.Trigger
			aria-label={`Change section ${label}`}
			class="cursor-pointer rounded-sm px-1 text-link underline underline-offset-3 outline-none focus-visible:ring-2 focus-visible:ring-ring"
		>
			Change
		</SelectPrimitive.Trigger>
		<Select.Content class="min-w-56">
			<button
				type="button"
				class="w-full px-2 py-1 text-left text-sm text-link hover:bg-accent"
				onclick={() => select(selected.length === all.length ? [] : all.map((item) => item.id))}
			>
				Select all
			</button>
			{#each sorted as item (item.id)}
				<Select.Item value={item.id}>{item.name}</Select.Item>
			{/each}
		</Select.Content>
	</Select.Root>
{/if}
