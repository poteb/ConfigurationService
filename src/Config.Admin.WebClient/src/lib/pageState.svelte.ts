/**
 * The load state and the error of one admin page. After a failed first load there is nothing to
 * show, so the page has only the error and "Try again": a save of the empty page would replace the
 * stored data. A later failed load keeps what is on the page, with the error in the top bar.
 */
export function createPageState() {
	let load = $state<'loading' | 'ready' | 'failed'>('loading');
	let busy = $state(false);
	let error = $state('');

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
		/** `fetchData` stores the data and gives the error message, or an empty text. */
		async run(fetchData: () => Promise<string>): Promise<boolean> {
			error = '';
			if (load === 'failed') load = 'loading';
			busy = true;
			const message = await fetchData();
			busy = false;
			error = message;
			if (!message) load = 'ready';
			else if (load !== 'ready') load = 'failed';
			return !message;
		}
	};
}

export type PageState = ReturnType<typeof createPageState>;
