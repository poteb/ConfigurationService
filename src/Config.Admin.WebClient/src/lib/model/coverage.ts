import type { NamedItem, Section } from './types';

/** The applications or environments that no active section covers (CONTEXT.md: Unhandled). */
export function uncovered(
	all: NamedItem[],
	sections: Section[],
	scope: 'applications' | 'environments'
): string[] {
	const covered = new Set(
		sections.filter((s) => !s.deleted).flatMap((s) => s[scope].map((item) => item.id))
	);
	return all
		.filter((item) => !covered.has(item.id))
		.map((item) => item.name)
		.toSorted((a, b) => a.localeCompare(b));
}

export function filterNames(names: string[], filter: string): string[] {
	const wanted = filter.trim().toLowerCase();
	return wanted === '' ? names : names.filter((n) => n.toLowerCase().includes(wanted));
}
