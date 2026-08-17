// Загрузка файла в медиахранилище с реальным прогрессом.
// Blazor-WASM использует fetch, который не сообщает прогресс тела запроса, поэтому
// шлём через XMLHttpRequest: xhr.upload.onprogress — единственный надёжный источник
// процентов во всех окружениях (WASM, MAUI-WebView, Blazor Server).
//
// Работаем напрямую с нативным <input type="file">: файл не копируется через
// .NET<->JS границу, XHR отдаёт его из памяти браузера.

// Расширения видеофайлов, которые можно загружать в хранилище. Помимо
// атрибута accept на <input> это второй рубеж — для браузеров, где accept
// не фильтрует должным образом (например, .mkv не привязан к MIME).
const VIDEO_EXTENSIONS = new Set([
    'mp4', 'm4v', '3gp', '3g2', 'mov', 'avi', 'flv', 'mkv',
    'webm', 'wmv', 'mpg', 'mpeg', 'ts', 'm2ts', 'mts', 'ogv',
    'vob', 'rmvb', 'rm', 'f4v', 'asf'
]);

function isVideoFile(filename) {
    const dot = filename.lastIndexOf('.');
    if (dot < 0) return false;
    return VIDEO_EXTENSIONS.has(filename.slice(dot + 1).toLowerCase());
}

export async function pickFile(inputId) {
    const input = document.getElementById(inputId);
    if (!input) {
        throw new Error('Input element not found');
    }

    const file = await new Promise((resolve) => {
        const onChange = () => {
            input.removeEventListener('change', onChange);
            resolve(input.files && input.files.length > 0 ? input.files[0] : null);
        };
        input.addEventListener('change', onChange);
        input.click();
    });

    if (!file) {
        return null;
    }
    if (!isVideoFile(file.name)) {
        throw new Error('Можно загружать только видеофайлы (mp4, 3gp, mov, avi, flv, mkv и др.)');
    }
    return { name: file.name, size: file.size };
}

export function uploadFile(inputId, url, dotNetRef) {
    const input = document.getElementById(inputId);
    const file = input && input.files && input.files[0];
    if (!file) {
        return Promise.reject(new Error('Файл не выбран'));
    }

    const formData = new FormData();
    formData.append('file', file, file.name);

    return new Promise((resolve, reject) => {
        const xhr = new XMLHttpRequest();
        xhr.open('POST', url, true);

        const resetInput = () => { input.value = ''; };
        const done = () => {
            if (activeXhr === xhr) {
                activeXhr = null;
            }
        };

        activeXhr = xhr;

        xhr.upload.onprogress = (event) => {
            if (event.lengthComputable && dotNetRef) {
                const percent = Math.round((event.loaded / event.total) * 100);
                dotNetRef.invokeMethodAsync('OnUploadProgress', percent);
            }
        };

        xhr.onload = () => {
            done();
            resetInput();
            if (xhr.status >= 200 && xhr.status < 300) {
                resolve(xhr.responseText);
            } else {
                reject(new Error(`Ошибка загрузки: HTTP ${xhr.status}`));
            }
        };

        xhr.onerror = () => { done(); resetInput(); reject(new Error('Ошибка сети при загрузке файла')); };
        xhr.onabort = () => { done(); resetInput(); reject(new Error('Загрузка отменена')); };

        xhr.send(formData);
    });
}

// Текущая отправка — нужна, чтобы кнопка «Отмена» могла её прервать.
let activeXhr = null;

export function cancelUpload() {
    if (activeXhr) {
        activeXhr.abort();
        activeXhr = null;
    }
}

/* ─────────────────────── управление встроенным плеером ─────────────────────── */

// Плеер показывает один файл за раз; переключение строки должно сразу останавливать
// предыдущее видео и освобождать поток скачивания, иначе стрим повиснет до GC.

let activeVideoId = null;

export function playVideo(videoId) {
    if (activeVideoId && activeVideoId !== videoId) {
        releaseVideo(activeVideoId);
    }

    const video = document.getElementById(videoId);
    if (!video) return;

    activeVideoId = videoId;
    video.muted = true;
    video.play().catch(() => {});
}

export function releaseVideo(videoId) {
    const video = document.getElementById(videoId);
    if (!video) return;

    try {
        video.pause();
    } catch { /* элемент уже отключён от документа */ }

    video.removeAttribute('src');
    try {
        video.load();
    } catch { /* no-op */ }

    if (activeVideoId === videoId) {
        activeVideoId = null;
    }
}