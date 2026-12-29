<script lang="ts">
	import { Button } from '#lib/components/ui/button/index.js';

	let { message, onRetry }: { message: string; onRetry: () => void } = $props();
</script>

<div class="flex flex-col items-start gap-3">
	<p role="alert" class="font-semibold whitespace-pre-line text-state-bad">{message}</p>
	<Button variant="outline" onclick={onRetry}>Try again</Button>
</div>
