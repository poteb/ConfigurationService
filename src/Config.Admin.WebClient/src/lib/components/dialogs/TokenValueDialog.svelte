<script lang="ts">
	import { toast } from 'svelte-sonner';
	import * as Dialog from '#lib/components/ui/dialog/index.js';
	import { Button } from '#lib/components/ui/button/index.js';
	import { Input } from '#lib/components/ui/input/index.js';
	import CopyIcon from '@lucide/svelte/icons/copy';

	/*
	 * Shows a token value once. The value lives only in this component's state: the caller
	 * passes it to show() and keeps no copy; it is cleared when the dialog closes. It is
	 * never put in a store or localStorage.
	 */
	let open = $state(false);
	let title = $state('');
	let value = $state('');

	export function show(dialogTitle: string, tokenValue: string): void {
		title = dialogTitle;
		value = tokenValue;
		open = true;
	}

	$effect(() => {
		if (!open) value = '';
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
		<Dialog.Footer>
			<Button variant="outline" onclick={() => (open = false)}>Close</Button>
			<Button onclick={copy}><CopyIcon class="size-4" /> Copy</Button>
		</Dialog.Footer>
	</Dialog.Content>
</Dialog.Root>
