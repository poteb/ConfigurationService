import { getProvider } from '#lib/api/authApi.js';

/**
 * The auth provider metadata from the anonymous `GET api/auth/provider`. Holds `mcpEnabled`,
 * which shows or hides the Access tokens page. Fails closed: an error or a missing field means
 * `mcpEnabled = false`.
 */
const state = $state({ loaded: false, mcpEnabled: false });
let pending: Promise<void> | null = null;

export const provider = {
	/** False until the first load has finished (successfully or not). */
	get loaded(): boolean {
		return state.loaded;
	},
	get mcpEnabled(): boolean {
		return state.mcpEnabled;
	}
};

/** Loads the provider once; later calls return the same promise. Needs the runtime config. */
export function loadProvider(): Promise<void> {
	pending ??= getProvider().then(
		(result) => {
			state.mcpEnabled = result.ok && result.value?.mcpEnabled === true;
			state.loaded = true;
		},
		() => {
			state.mcpEnabled = false;
			state.loaded = true;
		}
	);
	return pending;
}

/** Test hook: resets the cached state. */
export function resetProviderForTests(): void {
	pending = null;
	state.loaded = false;
	state.mcpEnabled = false;
}
