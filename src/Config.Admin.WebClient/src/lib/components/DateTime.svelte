<script lang="ts">
	import { formatDateTime, utcIso } from '#lib/format/dateTime.js';

	/**
	 * A backend timestamp, shown in the browser locale. The tooltip gives the UTC ISO value,
	 * then `note` (more information about the date) on a new line.
	 */
	let {
		value,
		empty = '—',
		note
	}: { value: string | null | undefined; empty?: string; note?: string } = $props();

	const iso = $derived(utcIso(value));
	const text = $derived(formatDateTime(value, empty));
	const title = $derived(note ? `${iso}\n${note}` : iso);
</script>

{#if iso}<time datetime={iso} {title}>{text}</time>{:else}{text}{/if}
