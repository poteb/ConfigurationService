import { deleteJson, getJson, postJson, seg, type ApiResult } from './client';

/** Personal Access Token scopes (DbModel TokenScopes). */
export type TokenScope = 'read' | 'read+write';

/** An own token in `GET api/tokens`. The client derives "Expired" from `expiresUtc`. */
export type TokenInfo = {
	id: string;
	name: string;
	scope: string;
	createdUtc: string;
	expiresUtc: string;
	lastUsedUtc: string | null;
};

/** `POST api/tokens` response. `token` is in this response only. */
export type CreatedToken = {
	id: string;
	name: string;
	scope: string;
	expiresUtc: string;
	token: string;
};

/** `POST api/tokens/{id}/regenerate` response. `token` is in this response only. */
export type RegeneratedToken = { expiresUtc: string; token: string };

/** A token in the Admin `GET api/tokens/all` list: name, owner and last use only. */
export type AdminTokenInfo = {
	id: string;
	name: string;
	owner: string;
	lastUsedUtc: string | null;
};

export type CreateTokenInput = { name: string; scope: TokenScope; expiresInDays: number };

export const listTokens = (): Promise<ApiResult<TokenInfo[]>> => getJson('api/tokens');

export const listAllTokens = (): Promise<ApiResult<AdminTokenInfo[]>> => getJson('api/tokens/all');

export const createToken = (input: CreateTokenInput): Promise<ApiResult<CreatedToken>> =>
	postJson('api/tokens', {
		name: input.name,
		scope: input.scope,
		expiresInDays: input.expiresInDays
	});

export const regenerateToken = (
	id: string,
	expiresInDays: number
): Promise<ApiResult<RegeneratedToken>> =>
	postJson(`api/tokens/${seg(id)}/regenerate`, { expiresInDays });

export const revokeToken = (id: string): Promise<ApiResult<void>> =>
	deleteJson(`api/tokens/${seg(id)}`);
