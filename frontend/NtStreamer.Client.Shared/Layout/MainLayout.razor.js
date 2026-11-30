// Следит, уже ли окно заданной ширины: так меню само сворачивается до иконок и разворачивается обратно.
// Начальное состояние .NET спрашивает через isNarrow(), дальше узнаёт об изменениях из OnNarrowChanged.
export function observeWidth(dotNet, width) {
    const query = window.matchMedia(`(max-width: ${width - 0.02}px)`);
    const notify = () => dotNet.invokeMethodAsync('OnNarrowChanged', query.matches);

    query.addEventListener('change', notify);

    return {
        isNarrow: () => query.matches,
        dispose: () => query.removeEventListener('change', notify)
    };
}

export function dismissSplash() {
    document.getElementById('splash')?.remove();
}
