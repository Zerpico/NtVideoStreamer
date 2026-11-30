export function canPlayType(elementName, mimeType) {
    if (!mimeType) return false;
    const element = document.createElement(elementName);
    return element.canPlayType(mimeType) !== "";
}

export function mediaErrorCode(element) {
    return element?.error?.code ?? 0;
}
