/**
 * The color group of an environment (CONTEXT.md). Display only. The order is the distance from
 * production, farthest first; the API stores the same names (EnvironmentColorGroups.cs).
 */
export const COLOR_GROUPS = ['None', 'Development', 'Test', 'Staging', 'Production'] as const;

export type ColorGroup = (typeof COLOR_GROUPS)[number];

/** An unknown or missing value (older API, later group) shows as None. */
export function toColorGroup(value: string | null | undefined): ColorGroup {
	return COLOR_GROUPS.find((g) => g === value) ?? 'None';
}

/** The group of a section with environments of these groups: the one nearest to production. */
export function bandGroup(groups: ColorGroup[]): ColorGroup {
	return COLOR_GROUPS[Math.max(0, ...groups.map((g) => COLOR_GROUPS.indexOf(g)))];
}

/** "Test", "Test and Production"; empty when no environment has a group. */
export function bandTitle(groups: ColorGroup[]): string {
	return COLOR_GROUPS.filter((g) => g !== 'None' && groups.includes(g)).join(' and ');
}

/** Nearest to production first, then by name. */
export function byGroupThenName(
	a: { name: string; group: ColorGroup },
	b: { name: string; group: ColorGroup }
): number {
	return (
		COLOR_GROUPS.indexOf(b.group) - COLOR_GROUPS.indexOf(a.group) || a.name.localeCompare(b.name)
	);
}

// Literal class names: Tailwind only generates the classes it can read in the source.
export const GROUP_CLASS: Record<ColorGroup, string> = {
	None: 'bg-group-none text-group-none-ink',
	Development: 'bg-group-development text-group-development-ink',
	Test: 'bg-group-test text-group-test-ink',
	Staging: 'bg-group-staging text-group-staging-ink',
	Production: 'bg-group-production text-group-production-ink'
};
