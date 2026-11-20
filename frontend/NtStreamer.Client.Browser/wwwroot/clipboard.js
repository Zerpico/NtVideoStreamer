// Keep the legacy path synchronous until execCommand runs: HTTP origins often
// lack Clipboard API access, but can still copy during a user gesture.
function legacyCopyText(text) {
    const previousFocus = document.activeElement;
    const selection = globalThis.getSelection();
    const ranges = [];
    if (selection) {
        for (let i = 0; i < selection.rangeCount; i++) ranges.push(selection.getRangeAt(i).cloneRange());
    }
    const input = document.createElement("textarea");
    input.value = text;
    input.readOnly = true;
    input.style.cssText = "position:fixed;left:-9999px;top:0;font-size:16px;";
    document.body.appendChild(input);
    try {
        input.focus({ preventScroll: true });
        input.select();
        input.setSelectionRange(0, text.length);
        return document.execCommand("copy");
    } catch {
        return false;
    } finally {
        input.remove();
        previousFocus?.focus?.({ preventScroll: true });
        if (selection) {
            selection.removeAllRanges();
            for (const range of ranges) selection.addRange(range);
        }
    }
}

export function registerClipboard(dotnetRuntime) {
    dotnetRuntime.setModuleImports("clipboard", {
        copyText: async (text) => {
            if (globalThis.isSecureContext && globalThis.navigator.clipboard?.writeText) {
                try {
                    await globalThis.navigator.clipboard.writeText(text);
                    return true;
                } catch {
                    // Permission denial: try the legacy browser mechanism as well.
                }
            }
            return legacyCopyText(text);
        },
    });
}
