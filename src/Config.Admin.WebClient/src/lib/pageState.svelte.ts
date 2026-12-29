import type { ApiResult } from '#lib/api/client.js';

/**
 * The load state and the error of one admin page. After a failed first load there is nothing to
 * show, so the page has only the error and "Try again": a save of the empty page would replace the
 * stored data. A later failed load keeps what is on the page, with the error in the top bar.
 */
export function createPageState() {
	let load = $state<'loading' | 'ready' | 'failed'>('loading');
	let busy = $state(false);
	let error = $state('');
	let latest = 0;

	return {
		get load() {
			return load;
		},
		/** A load is running. */
		get busy() {
			return busy;
		},
		/** The error of the last load or write. */
		get error() {
			return error;
		},
		set error(message: string) {
			error = message;
		},
		/**
		 * `store` puts the data on the page, or gives a message when the data cannot be used. The answer
		 * of an older load is dropped: it can be from before the last write. True when it was stored.
		 */
		async run<T>(
			request: () => Promise<ApiResult<T>>,
			store: (value: NonNullable<T>) => string | void
		): Promise<boolean> {
			const mine = ++latest;
			error = '';
			if (load === 'failed') load = 'loading';
			busy = true;
			const result = await request();
			if (mine !== latest) return false;
			busy = false;
			if (!result.ok) error = result.error.message;
			else if (result.value == null) error = 'The Admin API sent an empty answer.';
			else error = store(result.value) ?? '';
			if (!error) load = 'ready';
			else if (load !== 'ready') load = 'failed';
			return !error;
		}
	};
}

export type PageState = ReturnType<typeof createPageState>;
