export function canPlayType(elementName, mimeType) {
    if (!mimeType) return false;
    const element = document.createElement(elementName);
    return element.canPlayType(mimeType) !== "";
}

export function mediaErrorCode(element) {
    return element?.error?.code ?? 0;
}

export async function play(element) {
    if (!element) return false;

    element.muted = false;
    try {
        await element.play();
        return true;
    } catch {
        // В WebView (Android/Desktop) пользовательский жест из Blazor-обработчика
        // не доживает до вставки элемента в DOM. Запускаем без звука, как в player.js:
        // пользователь сможет включить звук штатными контролами.
        element.muted = true;
        try {
            await element.play();
            return true;
        } catch {
            return false;
        }
    }
}
