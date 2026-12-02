// Ждёт, пока страница на новом адресе начнёт открываться, и переходит на неё, как по обычной ссылке.
// Проверка - запрос самой страницы в режиме no-cors: ответ браузер странице не показывает, но запрос
// завершается успешно, как только сервер отвечает, поэтому CORS на сервере не нужен.
const sleep = ms => new Promise(resolve => setTimeout(resolve, ms));

export async function navigateWhenAvailable(url, initialDelayMs, timeoutMs, intervalMs) {
    await sleep(initialDelayMs);
    const deadline = Date.now() + timeoutMs;

    while (Date.now() < deadline) {
        const abort = new AbortController();
        const timer = setTimeout(() => abort.abort(), 3000);
        try {
            await fetch(url, { mode: 'no-cors', cache: 'no-store', signal: abort.signal });
            window.location.assign(url);
            return true;
        } catch {
            // Сервер ещё не слушает новый порт.
        } finally {
            clearTimeout(timer);
        }

        await sleep(intervalMs);
    }

    return false;
}
