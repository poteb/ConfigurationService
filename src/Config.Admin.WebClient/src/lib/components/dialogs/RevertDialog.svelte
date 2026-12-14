<script lang="ts">
	import { applyRevert, previewRevert } from '#lib/api/adminApi.js';
	import * as Dialog from '#lib/components/ui/dialog/index.js';
	import { Button } from '#lib/components/ui/button/index.js';
	import {
		CONFLICT_MESSAGE,
		ENCRYPTED_NOTE,
		groupChanges,
		previewFromError,
		previewStatus,
		revertErrorMessage,
		type Preview
	} from '#lib/revert/preview.js';
	import DateTime from '#lib/components/DateTime.svelte';
	import { savedPhrase, type EntryTimes } from '#lib/revert/times.js';
	import { toast } from 'svelte-sonner';

	/*
	 * Revert always shows the preview first: show() asks the API for the preview with the
	 * current version, and "Revert" applies that previewed change (human mode: a truncated
	 * preview still has a changeId). After a successful apply the dialog stays open, busy,
	 * until onApplied (the editor reload) has finished.
	 */
	let {
		headerId,
		onApplied
	}: { headerId: string; onApplied: (version: number) => void | Promise<void> } = $props();

	let open = $state(false);
	/** `times`: when the entry's state was saved (or, when not known, replaced). */
	let target = $state<{ historyId: number; times: EntryTimes } | null>(null);
	let preview = $state<Preview | null>(null);
	let error = $state('');
	let loading = $state(false);
	let applying = $state(false);
	let reloading = $state(false);
	let changeId = $state<string | null>(null);
	// A stale preview response (the dialog was reopened meanwhile) is dropped.
	let request = 0;

	const groups = $derived(groupChanges(preview?.changes));
	const status = $derived(preview ? previewStatus(preview) : []);
	const canRevert = $derived(
		!loading && !applying && preview?.canApply === true && changeId !== null
	);

	export async function show(historyId: number, times: EntryTimes, expectedVersion: number) {
		const current = ++request;
		target = { historyId, times };
		preview = null;
		changeId = null;
		error = '';
		applying = false;
		loading = true;
		open = true;
		const result = await previewRevert(headerId, historyId, expectedVersion);
		if (current !== request) return;
		loading = false;
		if (result.ok) {
			preview = result.value;
			changeId = result.value.canApply ? (result.value.changeId ?? null) : null;
			return;
		}
		if (result.error.status === 409) {
			error = CONFLICT_MESSAGE;
			return;
		}
		preview = previewFromError(result.error);
		if (!preview) error = revertErrorMessage(result.error);
	}

	async function apply() {
		if (!changeId || !target) return;
		applying = true;
		error = '';
		const result = await applyRevert(changeId);
		applying = false;
		// A change can be claimed once, whatever the outcome: preview again after a refusal.
		changeId = null;
		if (!result.ok) {
			error = revertErrorMessage(result.error);
			return;
		}
		const saved = savedPhrase(target.times);
		toast.success(saved ? `Reverted to the version saved ${saved}` : 'Reverted to the earlier version');
		// Keep the dialog open (busy) until the editor has reloaded the reverted version. A dialog
		// closed meanwhile (request moved on) is not touched again.
		const current = request;
		reloading = true;
		try {
			await onApplied(result.value?.version ?? 0);
		} finally {
			reloading = false;
			if (current === request) open = false;
		}
	}

	$effect(() => {
		if (!open) request++;
	});
</script>

<Dialog.Root bind:open>
	<Dialog.Content class="max-h-[90vh] overflow-y-auto sm:max-w-3xl">
		<Dialog.Header>
			<Dialog.Title>Revert to this version</Dialog.Title>
			<Dialog.Description>
				{#if target}
					{#if target.times.savedUtc}
						Revert the configuration to the version saved at <DateTime value={target.times.savedUtc} />.
					{:else if target.times.replacedUtc}
						Revert the configuration to the version saved before <DateTime value={target.times.replacedUtc} />.
					{:else}
						Revert the configuration to this earlier version.
					{/if}
					The revert is saved as a new version; the history is kept.
				{/if}
			</Dialog.Description>
		</Dialog.Header>

		<div class="flex flex-col gap-3 text-sm" data-testid="revert-preview">
			{#if loading}
				<p class="text-muted-foreground">Loading preview…</p>
			{/if}
			{#if reloading}
				<p class="text-muted-foreground" role="status">Reverted. Reloading the configuration…</p>
			{/if}
			{#if error}
				<div
					role="alert"
					class="rounded-md border border-destructive/50 bg-destructive/10 p-2 whitespace-pre-line text-destructive"
				>
					{error}
				</div>
			{/if}
			{#each status as line, i (i)}
				<div
					role={line.kind === 'error' ? 'alert' : undefined}
					class={line.kind === 'error'
						? 'rounded-md border border-destructive/50 bg-destructive/10 p-2 text-destructive'
						: line.kind === 'warning'
							? 'rounded-md border border-warning/50 bg-warning/10 p-2'
							: 'rounded-md border bg-muted/40 p-2 text-muted-foreground'}
				>
					{line.text}
				</div>
			{/each}

			{#if preview && (preview.affectedEnvironments ?? []).length > 0}
				<div>
					<span class="font-medium">Affected environments:</span>
					{(preview.affectedEnvironments ?? []).join(', ')}
				</div>
			{/if}

			{#each groups as group (group.configuration)}
				<section class="rounded-md border" aria-label={`Changes in ${group.configuration}`}>
					<h3 class="border-b bg-muted/40 px-2 py-1 font-medium">{group.configuration}</h3>
					{#each group.entries as entry, i (i)}
						<div class="flex flex-col gap-1 border-b px-2 py-2 last:border-b-0">
							<div class="text-xs text-muted-foreground">{entry.pairs.join(', ')}</div>
							{#if entry.encrypted}
								<div class="text-xs text-muted-foreground italic">{ENCRYPTED_NOTE}</div>
							{:else if entry.diffLines.length > 0}
								<ul class="font-mono text-xs break-all">
									{#each entry.diffLines as line, j (j)}
										<li>{line}</li>
									{/each}
								</ul>
							{/if}
							{#each entry.newProblems as problem, j (j)}
								<div class="text-xs text-destructive">New problem: {problem}</div>
							{/each}
						</div>
					{/each}
				</section>
			{/each}
		</div>

		<Dialog.Footer>
			<Button variant="outline" onclick={() => (open = false)}>Cancel</Button>
			<Button disabled={!canRevert} onclick={apply}
				>{applying ? 'Reverting…' : reloading ? 'Reloading…' : 'Revert'}</Button
			>
		</Dialog.Footer>
	</Dialog.Content>
</Dialog.Root>
