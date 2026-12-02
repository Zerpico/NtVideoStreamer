// Сообщает .NET ширину окна браузера и её изменения. Используется только веб-хостом:
// в Desktop ширину даёт нативное событие окна Photino, без JS interop.
export function observeWidth(dotNet) {
    const notify = () => dotNet.invokeMethodAsync('OnWidthChanged', window.innerWidth);
    window.addEventListener('resize', notify);

    return {
        width: () => window.innerWidth,
        dispose: () => window.removeEventListener('resize', notify)
    };
}
