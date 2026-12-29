/**
 * Puts a text on the clipboard; false when that fails. Call it directly in the click: Firefox and Safari permit a write only
 * then, and not after an awaited request. For a text that the server must give first, pass the promise.
 */
export async function copyText(text: string | Promise<string>): Promise<boolean> {
	try {
		if (typeof text === 'string') {
			await navigator.clipboard.writeText(text);
			return true;
		}
		const blob = text.then((value) => new Blob([value], { type: 'text/plain' }));
		// The clipboard can refuse before the text is there; a later failure of the text is then not unhandled.
		blob.catch(() => {});
		if (typeof ClipboardItem === 'undefined') await navigator.clipboard.writeText(await text);
		else await navigator.clipboard.write([new ClipboardItem({ 'text/plain': blob })]);
		return true;
	} catch {
		return false;
	}
}
