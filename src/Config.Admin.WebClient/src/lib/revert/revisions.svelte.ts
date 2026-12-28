import { getRevisions, type RevisionCurrent, type RevisionEntry } from '#lib/api/adminApi.js';

const PAGE_SIZE = 10;

/**
 * The header-level history of one editor page: the current version (shown in the details column)
 * and one page of earlier versions (the Version history table). Both show the same data.
 */
export function createRevisions(getHeaderId: () => string) {
	let loaded = $state(false);
	let loading = $state(false);
	let error = $state('');
	let page = $state(1);
	let current = $state<RevisionCurrent | null>(null);
	let entries = $state<RevisionEntry[]>([]);
	// The answer of an older request is dropped.
	let request = 0;

	async function load(toPage = page): Promise<void> {
		const mine = ++request;
		loading = true;
		error = '';
		const result = await getRevisions(getHeaderId(), toPage, PAGE_SIZE);
		if (mine !== request) return;
		loading = false;
		if (!result.ok) {
			error = result.error.message;
			// After a save or a revert the old values are wrong; the page then says "not available".
			current = null;
			return;
		}
		page = toPage;
		current = result.value.current ?? null;
		entries = result.value.entries ?? [];
		loaded = true;
	}

	return {
		load,
		get loaded() {
			return loaded;
		},
		get loading() {
			return loading;
		},
		get error() {
			return error;
		},
		get page() {
			return page;
		},
		get current() {
			return current;
		},
		get entries() {
			return entries;
		},
		/** A full page can have a next one: the API gives no total. */
		get mayHaveOlder() {
			return entries.length === PAGE_SIZE;
		}
	};
}

export type Revisions = ReturnType<typeof createRevisions>;
