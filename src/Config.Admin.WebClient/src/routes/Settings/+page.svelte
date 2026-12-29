<script lang="ts">
	import { getSettings, saveSettings } from '#lib/api/adminApi.js';
	import AdminPage from '#lib/components/AdminPage.svelte';
	import { Button } from '#lib/components/ui/button/index.js';
	import { Checkbox } from '#lib/components/ui/checkbox/index.js';
	import { createPageState } from '#lib/pageState.svelte.js';
	import { toast } from 'svelte-sonner';

	const page = createPageState();
	let encryptAllJson = $state(false);
	let saved = $state(false);
	let saving = $state(false);
	const dirty = $derived(encryptAllJson !== saved);

	const load = () =>
		page.run(async () => {
			const result = await getSettings();
			if (!result.ok) return result.error.message;
			const value = result.value.settings?.encryptAllJson;
			if (value === undefined) return 'The Admin API sent no settings.';
			saved = encryptAllJson = value;
			return '';
		});
	void load();

	async function save() {
		if (!dirty || saving) return;
		saving = true;
		page.error = '';
		const result = await saveSettings({ encryptAllJson });
		if (result.ok) {
			saved = encryptAllJson;
			toast.success('Settings saved');
			await load();
		} else page.error = `The settings were not saved. ${result.error.message}`;
		saving = false;
	}
</script>

<svelte:head><title>Settings</title></svelte:head>

<AdminPage
	title="Settings"
	{page}
	status={dirty ? 'Unsaved changes' : ''}
	tone="warn"
	{dirty}
	locked={saving || page.busy}
	showRefresh
	onReload={load}
	onDiscard={() => {
		encryptAllJson = saved;
		page.error = '';
	}}
>
	{#snippet actions()}
		<Button size="lg" disabled={!dirty} onclick={save}>{saving ? 'Saving…' : 'Save changes'}</Button>
	{/snippet}

	<div class="max-w-[680px]">
		<label class="flex items-center gap-2 font-semibold">
			<Checkbox bind:checked={encryptAllJson} aria-describedby="encrypt-all-help" />
			Encrypt all configurations
		</label>
		<ul id="encrypt-all-help" class="mt-2 list-disc space-y-1.5 pl-[18px]">
			<li>
				Each configuration is encrypted in the database the next time it is saved. Configurations that
				nobody saves, and older versions in the history, stay as they are.
			</li>
			<li>Applications get the same values as before.</li>
			<li>AI agents cannot change configurations while this is on, and cannot read the encrypted ones.</li>
			<li>
				If you turn it off, encrypted configurations stay encrypted until you turn off their own
				Encryption option and save them.
			</li>
		</ul>
	</div>
</AdminPage>
