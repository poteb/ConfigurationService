<script lang="ts">
	import { GROUP_CLASS, type ColorGroup } from '#lib/environments/colorGroups.js';
	import { cn } from '#lib/utils.js';

	let { name, group, class: className }: { name: string; group: ColorGroup; class?: string } = $props();
</script>

<span
	data-color-group={group}
	title={group === 'None' ? undefined : `${name} (${group})`}
	class={cn('rounded-sm px-2 py-0.5 text-[13px] font-medium break-all', GROUP_CLASS[group], className)}
	>{name}</span
>
