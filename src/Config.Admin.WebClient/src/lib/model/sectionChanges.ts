import { deepEqual } from './deepEqual';
import type { Header, Section } from './types';

/** Whether a section differs from its saved original. The position is not part of the section; no original = new. */
export function isSectionChanged(section: Section, original: Section | undefined): boolean {
	return !original || !deepEqual({ ...section, index: 0 }, { ...original, index: 0 });
}

/** Whether something outside the sections changed: a header field, or the order of the saved sections. */
function isHeaderChanged(header: Header, saved: Header): boolean {
	const savedIds = saved.sections.map((s) => s.id);
	const ids = header.sections.map((s) => s.id).filter((id) => savedIds.includes(id));
	return (
		header.name !== saved.name ||
		header.isActive !== saved.isActive ||
		header.isJsonEncrypted !== saved.isJsonEncrypted ||
		ids.join() !== savedIds.filter((id) => ids.includes(id)).join()
	);
}

/** The text for unsaved changes. It names the sections (from 1) when only sections changed. */
export function unsavedText(header: Header, saved: Header): string {
	const numbers = header.sections
		.map((s, i) => (isSectionChanged(s, saved.sections.find((o) => o.id === s.id)) ? i + 1 : 0))
		.filter((n) => n > 0);
	if (numbers.length === 0 || isHeaderChanged(header, saved)) return 'Unsaved changes';
	return numbers.length === 1
		? `Unsaved change in section ${numbers[0]}`
		: `Unsaved changes in sections ${numbers.join(', ')}`;
}
