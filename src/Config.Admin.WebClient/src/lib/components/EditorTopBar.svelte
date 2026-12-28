<script lang="ts">
	import { Button } from '#lib/components/ui/button/index.js';
	import CopyIcon from '@lucide/svelte/icons/copy';
	import Trash2Icon from '@lucide/svelte/icons/trash-2';

	/*
	 * The actions on the full header. They are only here; section actions are in SectionList and
	 * SectionEditor, with "section" in their label.
	 */
	let {
		title,
		entityLabel,
		isNew,
		dirty,
		canSave,
		saving,
		locked,
		reloadingAfterRevert,
		reloadFailed,
		onRetryReload,
		status,
		blocked,
		error,
		onSave,
		onDiscard,
		onDuplicate,
		onDelete
	}: {
		title: string;
		/** "configuration" or "secret". */
		entityLabel: string;
		isNew: boolean;
		dirty: boolean;
		canSave: boolean;
		saving: boolean;
		/** No action while a save or the reload after a revert runs. */
		locked: boolean;
		reloadingAfterRevert: boolean;
		/** The reverted version did not load: the page is old and stays locked. */
		reloadFailed: boolean;
		onRetryReload: () => void;
		/** What is unsaved, or why Save is off (`blocked`). */
		status: string;
		blocked: boolean;
		/** The error of the last save, duplicate or delete. */
		error: string;
		onSave: () => void;
		onDiscard: () => void;
		onDuplicate: () => void;
		onDelete: () => void;
	} = $props();
</script>

<div class="flex flex-wrap items-center justify-between gap-x-5 gap-y-2.5 px-4 py-3 md:px-7">
	<div class="flex min-w-0 flex-wrap items-center gap-x-3 gap-y-1">
		<h1 class="text-xl font-bold break-all">{title}</h1>
		{#if reloadingAfterRevert}
			<p role="status" class="text-sm text-muted-foreground" data-testid="revert-reloading">
				Reloading the reverted version…
			</p>
		{:else if reloadFailed}
			<p role="alert" class="text-sm font-semibold text-state-bad">
				The reverted version could not be loaded.
			</p>
			<Button size="sm" variant="outline" onclick={onRetryReload}>Try again</Button>
		{:else if status}
			<span
				role="status"
				data-testid="editor-status"
				class="text-sm font-semibold {blocked ? 'text-state-bad' : 'text-state-warn'}">{status}</span
			>
		{/if}
	</div>
	<div class="flex flex-wrap items-center gap-2" inert={locked} data-testid="editor-actions">
		{#if dirty}
			<Button size="lg" variant="ghost" onclick={onDiscard}>Discard changes</Button>
		{/if}
		{#if !isNew}
			<Button size="lg" variant="outline" onclick={onDuplicate}><CopyIcon />Duplicate</Button>
			<Button
				size="lg"
				variant="outline"
				class="border-state-bad/40 text-state-bad hover:text-state-bad"
				onclick={onDelete}><Trash2Icon />Delete</Button
			>
		{/if}
		<Button size="lg" disabled={!canSave} onclick={onSave}>
			{saving ? 'Saving…' : `Save ${entityLabel}`}
		</Button>
	</div>
	{#if error}
		<div
			role="alert"
			class="max-h-40 w-full overflow-y-auto rounded-md border border-destructive/50 bg-destructive/10 p-2 text-sm whitespace-pre-line text-destructive"
		>
			{error}
		</div>
	{/if}
</div>
