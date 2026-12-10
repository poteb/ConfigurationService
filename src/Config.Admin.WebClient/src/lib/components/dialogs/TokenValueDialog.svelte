<script lang="ts">
	import { toast } from 'svelte-sonner';
	import * as Dialog from '#lib/components/ui/dialog/index.js';
	import { Button } from '#lib/components/ui/button/index.js';
	import { Input } from '#lib/components/ui/input/index.js';
	import CopyIcon from '@lucide/svelte/icons/copy';
	import { untrack } from 'svelte';

	/*
	 * Shows a token value once. The value lives only in this component's state: the caller
	 * passes it to show() and keeps no copy; it is cleared when the dialog closes. It is
	 * never put in a store or localStorage.
	 *
	 * Two token responses can arrive close together (a Create and a Regenerate that overlap):
	 * show() while a value is shown queues the new one, and closing the dialog shows the next.
	 * Each value is still shown once and cleared on close; the queue is only in this component.
	 */
	let open = $state(false);
	let title = $state('');
	let value = $state('');
	let queue = $state<{ title: string; value: string }[]>([]);

	export function show(dialogTitle: string, tokenValue: string): void {
		if (open) {
			queue.push({ title: dialogTitle, value: tokenValue });
			return;
		}
		title = dialogTitle;
		value = tokenValue;
		open = true;
	}

	$effect(() => {
		if (open) return;
		untrack(() => {
			value = '';
			const next = queue.shift();
			if (!next) return;
			title = next.title;
			value = next.value;
			open = true;
		});
	});

	async function copy() {
		try {
			await navigator.clipboard.writeText(value);
			toast.success('Token copied to clipboard');
		} catch {
			toast.error('Could not copy to clipboard');
		}
	}
</script>

<Dialog.Root bind:open>
	<Dialog.Content>
		<Dialog.Header>
			<Dialog.Title>{title}</Dialog.Title>
			<Dialog.Description>
				Copy the token now. You will not see this value again.
			</Dialog.Description>
		</Dialog.Header>
		<Input
			readonly
			aria-label="Token value"
			class="font-mono"
			{value}
			onclick={(e) => e.currentTarget.select()}
		/>
		{#if queue.length > 0}
			<p class="text-sm text-muted-foreground" data-testid="token-value-queue">
				{queue.length === 1 ? 'One more token value' : `${queue.length} more token values`} will be
				shown when you close this one.
			</p>
		{/if}
		<Dialog.Footer>
			<Button variant="outline" onclick={() => (open = false)}>Close</Button>
			<Button onclick={copy}><CopyIcon class="size-4" /> Copy</Button>
		</Dialog.Footer>
	</Dialog.Content>
</Dialog.Root>
