<script lang="ts">
	import { formatDateTime, utcIso } from '#lib/format/dateTime.js';

	/** A backend timestamp, shown in the browser locale; the tooltip gives the UTC ISO value. */
	let { value, empty = '—' }: { value: string | null | undefined; empty?: string } = $props();

	const iso = $derived(utcIso(value));
	const text = $derived(formatDateTime(value, empty));
</script>

{#if iso}<time datetime={iso} title={iso}>{text}</time>{:else}{text}{/if}
