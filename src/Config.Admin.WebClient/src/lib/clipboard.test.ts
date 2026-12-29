import { afterEach, beforeEach, expect, it, vi } from 'vitest';
import { copyText } from './clipboard';

const writeText = vi.fn();
const write = vi.fn();

class FakeItem {
	constructor(readonly data: Record<string, Promise<Blob>>) {}
}

beforeEach(() => {
	writeText.mockReset().mockResolvedValue(undefined);
	// As a browser: the write waits for the content of the item.
	write.mockReset().mockImplementation(async ([item]: FakeItem[]) => void (await item.data['text/plain']));
	vi.stubGlobal('navigator', { clipboard: { writeText, write } });
	vi.stubGlobal('ClipboardItem', FakeItem);
});
afterEach(() => vi.unstubAllGlobals());

it('copies a text', async () => {
	expect(await copyText('a')).toBe(true);
	expect(writeText).toHaveBeenCalledWith('a');
});

it('starts the write in the same call, before the text is there', async () => {
	let give = (_: string) => {};
	const copied = copyText(new Promise<string>((resolve) => (give = resolve)));
	expect(write).toHaveBeenCalledTimes(1);
	give('late');
	expect(await copied).toBe(true);
	const blob = await (write.mock.calls[0][0][0] as FakeItem).data['text/plain'];
	expect(blob.type).toBe('text/plain');
	expect(blob.size).toBe(4);
});

it('is false when the text fails or the clipboard refuses', async () => {
	expect(await copyText(Promise.reject(new Error('no text')))).toBe(false);
	write.mockRejectedValue(new Error('refused'));
	expect(await copyText(Promise.resolve('a'))).toBe(false);
	expect(await copyText(Promise.reject(new Error('both')))).toBe(false);
	writeText.mockRejectedValue(new Error('refused'));
	expect(await copyText('a')).toBe(false);
	vi.stubGlobal('navigator', {});
	expect(await copyText(Promise.reject(new Error('no clipboard')))).toBe(false);
});

it('waits for the text when there is no ClipboardItem', async () => {
	vi.stubGlobal('ClipboardItem', undefined);
	expect(await copyText(Promise.resolve('a'))).toBe(true);
	expect(writeText).toHaveBeenCalledWith('a');
	expect(await copyText(Promise.reject(new Error('no text')))).toBe(false);
});
