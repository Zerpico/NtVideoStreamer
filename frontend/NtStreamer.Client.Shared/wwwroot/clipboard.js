// navigator.clipboard есть только в безопасном контексте (HTTPS или localhost). Веб-интерфейс обычно
// открывают по http://<ip>:<порт>, поэтому там копируем через скрытое поле и execCommand('copy').
export async function copyText(text) {
    if (window.isSecureContext && navigator.clipboard) {
        try {
            await navigator.clipboard.writeText(text);
            return true;
        } catch {
            // Например, нет разрешения на буфер обмена: пробуем запасной способ.
        }
    }

    const field = document.createElement('textarea');
    field.value = text;
    field.setAttribute('readonly', '');
    field.style.position = 'fixed';
    field.style.top = '0';
    field.style.left = '0';
    field.style.opacity = '0';
    document.body.appendChild(field);
    const focused = document.activeElement;
    field.select();
    try {
        return document.execCommand('copy');
    } catch {
        return false;
    } finally {
        field.remove();
        focused?.focus?.();
    }
}
