<script lang="ts">
	import ConfirmDialog from '#lib/components/dialogs/ConfirmDialog.svelte';
	import { Button } from '#lib/components/ui/button/index.js';
	import UnsavedChangesGuard from '#lib/components/UnsavedChangesGuard.svelte';
	import type { PageState } from '#lib/pageState.svelte.js';
	import type { Snippet } from 'svelte';
	import LoadFailed from './LoadFailed.svelte';

	/*
	 * The frame of every page that is not an editor: a top bar that stays in view, in the style of
	 * EditorTopBar, and the content. `data-workbench` drops the padding of `main` (AppShell).
	 */
	let {
		title,
		page,
		status = '',
		tone = 'muted',
		error = page.error,
		locked = false,
		dirty = false,
		onReload,
		showRefresh = false,
		onDiscard,
		actions,
		filters,
		children
	}: {
		title: string;
		page: Pick<PageState, 'load' | 'busy' | 'error'>;
		status?: string;
		tone?: 'muted' | 'warn' | 'bad';
		error?: string;
		/** No edit and no action, during a save. */
		locked?: boolean;
		dirty?: boolean;
		/** "Try again" after a failed first load, and "Refresh". */
		onReload: () => void;
		showRefresh?: boolean;
		/** Called after the confirm. */
		onDiscard?: () => void;
		actions?: Snippet;
		/** A second line in the bar. */
		filters?: Snippet;
		children: Snippet;
	} = $props();

	let discardOpen = $state(false);

	const TONES = {
		muted: 'text-muted-foreground',
		warn: 'font-semibold text-state-warn',
		bad: 'font-semibold text-state-bad'
	};
	const failed = $derived(page.load === 'failed');
</script>

<UnsavedChangesGuard isDirty={() => dirty} />

<div data-workbench class="flex min-h-full flex-col text-sm" aria-busy={locked || page.busy}>
	<div class="sticky top-0 z-20 border-b bg-background" data-testid="page-bar">
		<div class="flex flex-wrap items-center justify-between gap-x-5 gap-y-2.5 px-4 py-3 md:px-7">
			<div class="flex min-w-0 flex-wrap items-center gap-x-3 gap-y-1">
				<h1 class="text-xl font-bold">{title}</h1>
				<span role="status" data-testid="page-status" class={TONES[tone]}>{failed ? '' : status}</span>
			</div>
			{#if !failed}
				<div
					class="flex flex-wrap items-center gap-2"
					inert={locked || page.load === 'loading'}
					data-testid="page-actions"
				>
					{#if dirty}
						<Button size="lg" variant="ghost" onclick={() => (discardOpen = true)}>Discard changes</Button>
					{:else if showRefresh}
						<Button size="lg" variant="ghost" onclick={onReload}>Refresh</Button>
					{/if}
					{@render actions?.()}
				</div>
				{#if filters}
					<div class="flex w-full flex-wrap items-center gap-2">{@render filters()}</div>
				{/if}
				{#if error}
					<div
						role="alert"
						class="max-h-40 w-full overflow-y-auto rounded-md border border-destructive/50 bg-destructive/10 p-2 whitespace-pre-line text-destructive"
					>
						{error}
					</div>
				{/if}
			{/if}
		</div>
	</div>
	<div class="px-4 py-5 md:px-7" inert={locked} data-testid="page-content">
		{#if failed}
			<LoadFailed message={page.error} onRetry={onReload} />
		{:else if page.load === 'loading'}
			<p class="text-muted-foreground">Loading…</p>
		{:else}
			{@render children()}
		{/if}
	</div>
</div>

<ConfirmDialog
	bind:open={discardOpen}
	title="Discard changes"
	message="Go back to the last saved state? All unsaved changes are lost."
	confirmLabel="Discard"
	onConfirm={() => onDiscard?.()}
/>
