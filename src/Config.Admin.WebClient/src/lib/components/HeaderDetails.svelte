<script lang="ts">
	import { Checkbox } from '#lib/components/ui/checkbox/index.js';
	import { Input } from '#lib/components/ui/input/index.js';
	import { configurationDescriptor, type EntityDescriptor } from '#lib/entities/descriptor.js';
	import type { Header } from '#lib/model/types.js';
	import type { Revisions } from '#lib/revert/revisions.svelte.js';
	import { onMount } from 'svelte';
	import CoveragePanel from './CoveragePanel.svelte';
	import type { UncoveredItem } from '#lib/model/coverage.js';
	import DateTime from './DateTime.svelte';
	import UsagesPanel from './UsagesPanel.svelte';

	/** The details of the header: everything that is not one section. */
	let {
		header = $bindable(),
		descriptor,
		isNew,
		locked,
		nameError,
		savedName,
		encryptionForced,
		onEncryptionChange,
		uncoveredApplications,
		uncoveredEnvironments,
		revisions,
		historyOpen,
		onToggleHistory
	}: {
		header: Header;
		descriptor: EntityDescriptor;
		isNew: boolean;
		locked: boolean;
		nameError: string;
		savedName: string;
		encryptionForced: boolean;
		onEncryptionChange: (checked: boolean) => void;
		uncoveredApplications: UncoveredItem[] | null;
		uncoveredEnvironments: UncoveredItem[] | null;
		revisions: Revisions;
		historyOpen: boolean;
		onToggleHistory: () => void;
	} = $props();

	let nameInput = $state<HTMLInputElement | null>(null);
	onMount(() => {
		if (isNew) nameInput?.focus();
	});
</script>

<div class="flex flex-col gap-2" inert={locked} data-testid="editor-fields">
	<h2 class="mb-1 text-lg font-bold">{descriptor.labels.singular}</h2>
	<label class="flex flex-col gap-1.5 text-[13px] text-muted-foreground">
		Name
		<Input
			class="h-9 text-[15px] text-foreground"
			bind:ref={nameInput}
			bind:value={header.name}
			aria-invalid={nameError !== '' && (header.name.length > 0 || !isNew)}
			aria-describedby="name-error"
		/>
	</label>
	{#if nameError && (header.name.length > 0 || !isNew)}
		<span id="name-error" class="text-xs text-destructive">{nameError}</span>
	{/if}
	<div class="flex flex-wrap gap-x-4">
		<label class="flex min-h-9 items-center gap-2"><Checkbox bind:checked={header.isActive} /> Active</label>
		{#if descriptor.capabilities.encryption}
			<label class="flex min-h-9 items-center gap-2" title={encryptionForced ? 'The settings encrypt every configuration' : undefined}>
				<Checkbox
					checked={header.isJsonEncrypted}
					disabled={encryptionForced}
					onCheckedChange={(v: boolean) => onEncryptionChange(v === true)}
				/>
				Encryption
			</label>
		{/if}
	</div>
</div>

{#if !isNew}
	<section class="flex flex-col gap-1.5" aria-labelledby="used-by">
		<h3 id="used-by" class="font-semibold">Used by</h3>
		<!-- Only configurations refer to something, so the links go to the configuration editor, also for a secret. -->
		<UsagesPanel auto headerId={header.id} refreshKey={savedName} editRoute={(g) => configurationDescriptor.editRoute(g)} />
	</section>
{/if}

<section class="flex flex-col gap-1" aria-labelledby="not-covered">
	<h3 id="not-covered" class="font-semibold">Not covered</h3>
	<CoveragePanel applications={uncoveredApplications} environments={uncoveredEnvironments} />
</section>

{#if !isNew}
	<section class="flex flex-col gap-1" aria-labelledby="version">
		{#if descriptor.capabilities.history}
			<h3 id="version" class="font-semibold" data-testid="current-version">
				{revisions.current ? `Version ${revisions.current.version ?? 0}` : 'Version'}
			</h3>
			{#if revisions.current}
				<span>Saved <DateTime value={revisions.current.updatedUtc} /></span>
			{:else if revisions.error}
				<span class="text-muted-foreground">Version not available</span>
			{:else}
				<span class="text-muted-foreground">Loading…</span>
			{/if}
		{:else}
			<h3 id="version" class="font-semibold">Dates</h3>
		{/if}
		<span class="text-muted-foreground">Created <DateTime value={header.createdUtc} /></span>
		{#if descriptor.capabilities.history}
			<button
				type="button"
				aria-expanded={historyOpen}
				class="self-start rounded-sm py-0.5 text-link underline underline-offset-3 outline-none focus-visible:ring-2 focus-visible:ring-ring"
				onclick={onToggleHistory}>Version history</button
			>
		{/if}
	</section>
{/if}
