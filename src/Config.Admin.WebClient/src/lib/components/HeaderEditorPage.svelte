<script lang="ts">
	import { beforeNavigate, goto } from '$app/navigation';
	import { getApplications, getEnvironments, getSecrets, getSettings } from '#lib/api/adminApi.js';
	import { Button } from '#lib/components/ui/button/index.js';
	import { createDirtyTracker } from '#lib/dirty.svelte.js';
	import type { EntityDescriptor } from '#lib/entities/descriptor.js';
	import { validateJson } from '#lib/editor/format.js';
	import { toColorGroup, type ColorGroup } from '#lib/environments/colorGroups.js';
	import { uncovered } from '#lib/model/coverage.js';
	import { cloneHeader, copyHeader, copySection } from '#lib/model/mappers.js';
	import { newHeader, newSection, type Header, type NamedItem, type Section } from '#lib/model/types.js';
	import { isSectionChanged, unsavedText } from '#lib/model/sectionChanges.js';
	import { extractPropertyPaths } from '#lib/refs/suggestions.js';
	import type { ParsedRef } from '#lib/refs/refGrammar.js';
	import { createRevisions } from '#lib/revert/revisions.svelte.js';
	import { clearPageError, setPageError } from '#lib/stores/pageError.svelte.js';
	import { clearTestState } from '#lib/stores/testState.svelte.js';
	import { createSectionTests } from '#lib/tests/sectionTests.svelte.js';
	import ConfirmDialog from './dialogs/ConfirmDialog.svelte';
	import DeleteDialog from './dialogs/DeleteDialog.svelte';
	import DuplicateNameDialog from './dialogs/DuplicateNameDialog.svelte';
	import ReorderDialog from './dialogs/ReorderDialog.svelte';
	import EditorTopBar from './EditorTopBar.svelte';
	import HeaderDetails from './HeaderDetails.svelte';
	import HeaderHistoryPanel from './HeaderHistoryPanel.svelte';
	import SectionEditor from './SectionEditor.svelte';
	import SectionList from './SectionList.svelte';
	import { onDestroy } from 'svelte';
	import { toast } from 'svelte-sonner';

	/*
	 * The editor workbench of a configuration or a secret: the actions on the header in the top bar,
	 * the list of sections, the selected section, and the details of the header. This component has
	 * the state, the load and the save; the parts are in their own components.
	 */
	let { descriptor, gid }: { descriptor: EntityDescriptor; gid?: string } = $props();

	const isNew = $derived(!gid);
	const entityLabel = $derived(descriptor.labels.singular.toLowerCase());

	let header = $state<Header>(newHeader());
	// null: could not be loaded.
	let allApplications = $state<NamedItem[] | null>([]);
	let allEnvironments = $state<NamedItem[] | null>([]);
	// Not a field of the environments in a section: it would take part in the dirty compare.
	let environmentGroups = $state.raw(new Map<string, ColorGroup>());
	let otherHeaders = $state<Header[]>([]);
	let secretNames = $state<string[]>([]);
	let encryptAllJson = $state(false);
	/** The error of the last save, duplicate or delete. */
	let actionError = $state('');
	/** Counts the saves and the reverts: a loaded section history is old after each. */
	let writeCount = $state(0);
	let loadFailed = $state(false);
	let selectedId = $state('');
	let sectionTab = $state('json');
	let historyOpen = $state(false);
	/** The sections as last loaded or saved. */
	let originalSections = $state.raw(new Map<string, Section>());

	const tests = createSectionTests();
	onDestroy(() => tests.dispose());
	const revisions = createRevisions(() => header.id);

	let deleteOpen = $state(false);
	let duplicateOpen = $state(false);
	let reorderOpen = $state(false);
	let leaveOpen = $state(false);
	let discardOpen = $state(false);
	// After a revert the editor reloads the reverted version; until then the form is stale and
	// locked, so no edit can be made to it (and lost by the reload).
	let revertReloading = $state(false);
	// Locked during a save too: an edit made then would be lost, and the save must not start twice.
	let saving = $state(false);
	// The form still shows the version from before the revert; a save would undo the revert.
	let reloadFailed = $state(false);
	const locked = $derived(saving || revertReloading || reloadFailed);
	let leaveTarget: URL | null = null;
	let bypassGuard = false;

	const tracker = createDirtyTracker(() => $state.snapshot(header));
	const isDirty = $derived(tracker.isDirty);

	const nameError = $derived.by(() => {
		if (header.name.trim().length === 0) return 'Name is empty';
		const lower = header.name.trim().toLowerCase();
		if (otherHeaders.some((h) => h.name.trim().toLowerCase() === lower)) return 'Already exists';
		return '';
	});

	const activeSections = $derived(header.sections.filter((s) => !s.deleted));
	const invalidSection = $derived(
		descriptor.capabilities.jsonEditor
			? header.sections.findIndex((s) => !s.deleted && validateJson(s.json).status === 'invalid') + 1
			: 0
	);
	const canSave = $derived(isDirty && nameError === '' && invalidSection === 0 && !locked);
	const encryptionForced = $derived(
		descriptor.capabilities.encryption && (header.isJsonEncrypted || encryptAllJson)
	);

	const blockedText = $derived.by(() => {
		if (header.name.trim() === '') return 'Enter a name to save';
		if (nameError) return 'The name already exists';
		return invalidSection > 0 ? `Invalid JSON in section ${invalidSection}` : '';
	});
	const status = $derived.by(() => {
		if (saving) return '';
		if (blockedText && (isDirty || isNew)) return blockedText;
		return isDirty && tracker.baseline ? unsavedText(header, tracker.baseline) : '';
	});

	const selected = $derived(
		header.sections.find((s) => s.id === selectedId) ?? header.sections.at(0)
	);

	const groupOf = (environmentId: string): ColorGroup =>
		environmentGroups.get(environmentId) ?? 'None';
	const isChanged = (section: Section): boolean =>
		isSectionChanged(section, originalSections.get(section.id));

	function toNamedItems(items: { id?: string | null; name?: string | null }[]): NamedItem[] {
		return items.map((item) => ({
			id: item.id ?? '',
			name: item.name ?? '',
			isDeleted: false,
			isSelected: false
		}));
	}

	/** The present header is what is saved: the base for the unsaved state, undo and discard. */
	function setSaved() {
		// Pin the default (the first), so that it stays selected after a reorder.
		selectedId = selected?.id ?? '';
		originalSections = new Map(
			header.sections.map((s) => [s.id, structuredClone($state.snapshot(s))])
		);
		tracker.reset(cloneHeader($state.snapshot(header)));
	}

	/** False when the header could not be loaded. */
	async function load(): Promise<boolean> {
		clearPageError();
		actionError = '';
		const secretsPromise = descriptor.capabilities.jsonEditor ? getSecrets() : null;
		const [settingsResult, appsResult, envsResult, listResult] = await Promise.all([
			getSettings(),
			getApplications(),
			getEnvironments(),
			descriptor.api.list()
		]);
		if (secretsPromise) {
			const secretsResult = await secretsPromise;
			if (secretsResult.ok)
				secretNames = (secretsResult.value.secrets ?? [])
					.map((s) => s.name ?? '')
					.filter((n) => n !== '');
		}
		if (settingsResult.ok) encryptAllJson = settingsResult.value.settings?.encryptAllJson ?? false;
		else setPageError(settingsResult.error.message);
		allApplications = appsResult.ok ? toNamedItems(appsResult.value.applications ?? []) : null;
		allEnvironments = envsResult.ok ? toNamedItems(envsResult.value.environments ?? []) : null;
		if (envsResult.ok)
			environmentGroups = new Map(
				(envsResult.value.environments ?? []).map((e) => [e.id ?? '', toColorGroup(e.colorGroup)])
			);

		if (gid) {
			const result = await descriptor.api.get(gid);
			if (!result.ok) {
				setPageError(result.error.message);
				// Without a loaded header there is nothing to show; a later reload keeps the form.
				loadFailed = tracker.baseline === null;
				return false;
			}
			header = result.value;
		} else {
			header = newHeader();
		}
		// Only when it is forced: a section can also be encrypted by its own flag, which must stay.
		if (header.isJsonEncrypted || encryptAllJson) applyEncryptionCascade(true);
		if (listResult.ok) otherHeaders = listResult.value.filter((h) => h.id !== header.id);

		setSaved();
		return true;
	}

	const loading = load().then(() => {
		// The version is not part of the header, so the page does not wait for it.
		if (gid && !loadFailed && descriptor.capabilities.history) void revisions.load(1);
	});

	async function reloadAfterRevert() {
		revertReloading = true;
		try {
			reloadFailed = !(await load());
		} finally {
			writeCount++;
			revertReloading = false;
		}
	}

	function applyEncryptionCascade(checked: boolean) {
		if (!descriptor.capabilities.encryption) return;
		header.isJsonEncrypted = checked || encryptAllJson;
		for (const section of header.sections) {
			section.isJsonEncrypted = header.isJsonEncrypted;
		}
	}

	function reindex() {
		header.sections.forEach((s, i) => (s.index = i));
	}

	/** What stays selected when a save removes the deleted sections: the next one, else the previous. */
	function selectionAfterSave(): string {
		const at = header.sections.findIndex((s) => s.id === selected?.id);
		const next = header.sections.slice(Math.max(at, 0)).find((s) => !s.deleted);
		return (next ?? header.sections.slice(0, Math.max(at, 0)).findLast((s) => !s.deleted))?.id ?? '';
	}

	async function save(): Promise<void> {
		if (!canSave) return;
		saving = true;
		try {
			actionError = '';
			clearPageError();
			const payload = $state.snapshot(header);
			payload.createdUtc = new Date().toISOString();
			// The server keeps a section that is not in the request, so a stored section must be sent as
			// deleted, with its stored content: an edit made before the delete must not replace it.
			// A new section was never stored.
			payload.sections = payload.sections.flatMap((s) => {
				if (!s.deleted) return [s];
				const stored = originalSections.get(s.id);
				return stored ? [{ ...stored, deleted: true }] : [];
			});
			const result = await descriptor.api.save(payload);
			if (!result.ok) {
				actionError = result.error.message;
				return;
			}
			clearTestState(header.id);
			selectedId = selectionAfterSave();
			header.sections = payload.sections
				.filter((s) => !s.deleted)
				.map((s, index) => ({ ...s, index, isNew: false }));
			setSaved();
			writeCount++;
			if (isNew) {
				// Back must not return to the empty-new form; the gid prop updates
				// via the route params after this navigation.
				bypassGuard = true;
				await goto(descriptor.editRoute(header.id), { replace: true });
				bypassGuard = false;
			} else if (descriptor.capabilities.history) {
				void revisions.load(1);
			}
			toast.success(`${descriptor.labels.singular} saved`);
		} finally {
			saving = false;
		}
	}

	function discard() {
		const saved = tracker.baseline;
		if (!saved) return;
		header = cloneHeader($state.snapshot(saved) as Header);
		actionError = '';
	}

	async function duplicateHeader(newName: string) {
		actionError = '';
		const copy = copyHeader($state.snapshot(header), true);
		copy.name = newName;
		const result = await descriptor.api.save(copy);
		if (result.ok) {
			toast.success('Header duplicated. Click to open it.', {
				action: { label: 'Open', onClick: () => goto(descriptor.editRoute(copy.id)) },
				duration: 8000
			});
		} else {
			actionError = result.error.message;
		}
	}

	function duplicateSection(section: Section) {
		const copy = copySection($state.snapshot(section), true);
		copy.isNew = true;
		const at = header.sections.findIndex((s) => s.id === section.id) + 1;
		header.sections.splice(at, 0, copy);
		reindex();
		selectedId = copy.id;
		clearTestState(header.id);
	}

	function undoSection(section: Section) {
		const original = originalSections.get(section.id);
		if (!original) return;
		const at = header.sections.findIndex((s) => s.id === section.id);
		if (at < 0) return;
		header.sections[at] = { ...structuredClone(original), index: section.index };
		if (encryptionForced) header.sections[at].isJsonEncrypted = true;
	}

	async function confirmDelete(softDelete: boolean) {
		actionError = '';
		const result = await descriptor.api.delete(header.id, !softDelete);
		if (!result.ok) {
			actionError = result.error.message;
			return;
		}
		bypassGuard = true;
		await goto(descriptor.listRoute);
	}

	function addSection() {
		const section = newSection(header.id, header.sections.length);
		if (descriptor.capabilities.encryption)
			section.isJsonEncrypted = encryptionForced;
		header.sections.push(section);
		reindex();
		selectSection(section.id);
	}

	// Soft-deleted sections are excluded from the reorder dialog; they keep
	// their place after the reordered active sections.
	function applyReorder(orderedIds: string[]) {
		const reordered = orderedIds
			.map((id) => header.sections.find((s) => s.id === id))
			.filter((s): s is Section => s !== undefined);
		const deleted = header.sections.filter((s) => s.deleted);
		header.sections = [...reordered, ...deleted];
		reindex();
		clearTestState(header.id);
	}

	function selectSection(id: string) {
		selectedId = id;
		historyOpen = false;
	}

	// $ref helpers (configs only)
	function getNameSuggestions(): string[] {
		return otherHeaders.map((h) => h.name);
	}
	function getPathSuggestions(configName: string): string[] {
		const target = otherHeaders.find(
			(h) => h.name.toLowerCase() === configName.toLowerCase()
		);
		const source = target?.sections.filter((s) => !s.deleted).toSorted((a, b) => a.index - b.index)[0];
		return source ? extractPropertyPaths(source.json) : [];
	}
	function getSecretNameSuggestions(): string[] {
		return secretNames;
	}
	function onRefClick(ref: ParsedRef, newTab: boolean) {
		const target = otherHeaders.find((h) => h.name.toLowerCase() === ref.name.toLowerCase());
		if (!target) return;
		const url = descriptor.editRoute(target.id);
		if (newTab) window.open(new URL(url, location.origin).toString(), '_blank');
		else goto(url);
	}

	// Unsaved-changes guard: in-app navigation gets a dialog, tab close the
	// browser prompt.
	beforeNavigate((navigation) => {
		if (!isDirty || bypassGuard) return;
		if (navigation.type === 'leave') {
			navigation.cancel();
			return;
		}
		leaveTarget = navigation.to?.url ?? null;
		navigation.cancel();
		leaveOpen = true;
	});

	function confirmLeave() {
		if (!leaveTarget) return;
		bypassGuard = true;
		goto(leaveTarget).finally(() => (bypassGuard = false));
	}
</script>

<svelte:window
	onbeforeunload={(e) => {
		if (isDirty) e.preventDefault();
	}}
/>

<div
	data-workbench
	class="@container flex min-h-full flex-col text-sm"
	aria-busy={locked}
>
	{#await loading}
		<p class="p-4 text-muted-foreground md:p-7">Loading…</p>
	{:then}
		{#if !loadFailed}
			<div class="sticky top-0 z-20 border-b bg-background">
				<EditorTopBar
					title={isNew ? `New ${entityLabel}` : header.name}
					{entityLabel}
					{isNew}
					dirty={isDirty}
					{canSave}
					{saving}
					{locked}
					reloadingAfterRevert={revertReloading}
					{reloadFailed}
					onRetryReload={reloadAfterRevert}
					{status}
					blocked={isDirty && blockedText !== ''}
					error={actionError}
					onSave={save}
					onDiscard={() => (discardOpen = true)}
					onDuplicate={() => (duplicateOpen = true)}
					onDelete={() => (deleteOpen = true)}
				/>
			</div>

			<div
				class="grid flex-1 grid-cols-1 @2xl:grid-cols-[290px_minmax(0,1fr)] @4xl:grid-cols-[290px_minmax(0,1fr)_236px]"
			>
				<div
					class="flex min-w-0 flex-col gap-3 px-3.5 py-5"
					inert={locked}
					data-testid="editor-sections"
				>
					<SectionList
						sections={header.sections}
						selectedId={historyOpen ? '' : (selected?.id ?? '')}
						{descriptor}
						{groupOf}
						{isChanged}
						{tests}
						onSelect={selectSection}
						onAdd={addSection}
						onReorder={() => (reorderOpen = true)}
						onTestAll={() => tests.runAll(() => header.sections)}
					/>
				</div>

				<div class="min-w-0 @2xl:border-l">
					{#if historyOpen}
						<HeaderHistoryPanel
							headerId={header.id}
							dirty={isDirty}
							{locked}
							{revisions}
							onClose={() => (historyOpen = false)}
							onReverted={reloadAfterRevert}
						/>
					{/if}
					<!-- Hidden under the version history, not removed: the JSON undo history stays. -->
					<div class:hidden={historyOpen} inert={locked} data-testid="editor-section">
						{#if selected}
							{#key selected.id}
								<SectionEditor
									bind:section={() => selected, () => {}}
									position={header.sections.indexOf(selected) + 1}
									count={header.sections.length}
									{descriptor}
									{allApplications}
									{allEnvironments}
									{groupOf}
									{encryptionForced}
									canUndo={originalSections.has(selected.id) && isChanged(selected)}
									showHistory={descriptor.capabilities.history && !isNew}
									{writeCount}
									{tests}
									bind:tab={sectionTab}
									onUndo={() => undoSection(selected)}
									onDuplicate={() => duplicateSection(selected)}
									onToggleDelete={() => (selected.deleted = !selected.deleted)}
									{onRefClick}
									{getNameSuggestions}
									{getPathSuggestions}
									{getSecretNameSuggestions}
								/>
							{/key}
						{:else}
							<div class="flex flex-col items-start gap-3 px-4 py-6 md:px-6">
								<p>This {entityLabel} has no sections.</p>
								<Button variant="outline" onclick={addSection}>Add section</Button>
							</div>
						{/if}
					</div>
				</div>

				<div
					class="flex min-w-0 flex-col gap-6 border-t px-4 py-5 @2xl:col-span-2 @4xl:col-span-1 @4xl:border-t-0 @4xl:border-l"
				>
					<HeaderDetails
						bind:header
						{descriptor}
						{isNew}
						{locked}
						{nameError}
						savedName={tracker.baseline?.name ?? ''}
						encryptionForced={encryptAllJson}
						onEncryptionChange={applyEncryptionCascade}
						uncoveredApplications={allApplications &&
							uncovered(allApplications, header.sections, 'applications')}
						uncoveredEnvironments={allEnvironments &&
							uncovered(allEnvironments, header.sections, 'environments')}
						{revisions}
						{historyOpen}
						onToggleHistory={() => (historyOpen = !historyOpen)}
					/>
				</div>
			</div>

		<DeleteDialog
			bind:open={deleteOpen}
			entityLabel={descriptor.labels.singular}
			allowPermanent={descriptor.kind === 'configuration'}
			onConfirm={confirmDelete}
		/>
		<DuplicateNameDialog bind:open={duplicateOpen} initialName={`${header.name} COPY`} onConfirm={duplicateHeader} />
		<ReorderDialog
			bind:open={reorderOpen}
			items={activeSections.map((s) => ({
				id: s.id,
				label:
					`${s.environments.map((e) => e.name).join(', ') || '—'} / ` +
					`${s.applications.map((a) => a.name).join(', ') || '—'}`
			}))}
			onConfirm={applyReorder}
		/>
		<ConfirmDialog
			bind:open={leaveOpen}
			title="Unsaved changes"
			message="You have unsaved changes. Leave the page and lose them?"
			confirmLabel="Leave"
			onConfirm={confirmLeave}
		/>
			<ConfirmDialog
				bind:open={discardOpen}
				title="Discard changes"
				message={`Go back to the last saved ${entityLabel}? All unsaved changes are lost.`}
				confirmLabel="Discard"
				onConfirm={discard}
			/>
		{/if}
	{/await}
</div>
