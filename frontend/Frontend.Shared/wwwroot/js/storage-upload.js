// Загрузка файлов в медиахранилище с реальным прогрессом.
// Blazor-WASM использует fetch, который не сообщает прогресс тела запроса, поэтому
// шлём через XMLHttpRequest: xhr.upload.onprogress — единственный надёжный источник
// процентов во всех окружениях (WASM, MAUI-WebView, Blazor Server).
//
// Работаем напрямую с нативным <input type="file"> и объектами File из drag-n-drop:
// файл не копируется через .NET<->JS границу, XHR отдаёт его из памяти браузера.
// Файлы хранятся в модуле по строковому jsId, .NET оперирует только идентификаторами.

// Расширения видеофайлов, которые можно загружать в хранилище. Помимо
// атрибута accept на <input> это второй рубеж — для браузеров, где accept
// не фильтрует должным образом (например, .mkv не привязан к MIME).
const VIDEO_EXTENSIONS = new Set([
    'mp4', 'm4v', '3gp', '3g2', 'mov', 'avi', 'flv', 'mkv',
    'webm', 'wmv', 'mpg', 'mpeg', 'ts', 'm2ts', 'mts', 'ogv',
    'vob', 'rmvb', 'rm', 'f4v', 'asf'
]);

const DROPZONE_OVER_CLASS = 'file-upload__dropzone--over';

function isVideoFile(filename) {
    const dot = filename.lastIndexOf('.');
    if (dot < 0) return false;
    return VIDEO_EXTENSIONS.has(filename.slice(dot + 1).toLowerCase());
}

// Выбранные/перетащенные файлы, ещё не отправленные. Ключ — jsId.
const pendingFiles = new Map();
let nextJsId = 1;

function storeFiles(fileList) {
    const jsIds = [];
    const names = [];
    const sizes = [];
    const rejected = [];

    if (fileList) {
        for (const file of Array.from(fileList)) {
            if (!isVideoFile(file.name)) {
                rejected.push(file.name);
                continue;
            }
            const jsId = `f${nextJsId++}`;
            pendingFiles.set(jsId, file);
            jsIds.push(jsId);
            names.push(file.name);
            sizes.push(file.size);
        }
    }

    return { jsIds, names, sizes, rejected };
}

// Открывает нативный диалог выбора (несколько файлов) и возвращает метаданные
// отобранных файлов; сами File остаются в модуле.
export async function selectFiles(inputId) {
    const input = document.getElementById(inputId);
    if (!input) {
        throw new Error('Input element not found');
    }

    const fileList = await new Promise((resolve) => {
        const onChange = () => {
            input.removeEventListener('change', onChange);
            resolve(input.files);
        };
        input.addEventListener('change', onChange);
        input.click();
    });

    const result = storeFiles(fileList);
    // Сбрасываем input, иначе повторный выбор того же файла не вызовет change.
    input.value = '';
    return result;
}

// Навешивает обработчики drag-n-drop на элемент. На дроп валидирует файлы,
// сохраняет их и сообщает .NET метаданные через OnFilesSelected.
export function attachDropZone(elementId, dotNetRef) {
    const el = document.getElementById(elementId);
    if (!el) {
        throw new Error('Drop zone element not found');
    }

    detachDropZone(elementId);

    const setOver = (over) => el.classList.toggle(DROPZONE_OVER_CLASS, over);

    const onDragOver = (event) => {
        event.preventDefault();
        event.stopPropagation();
        if (event.dataTransfer) event.dataTransfer.dropEffect = 'copy';
        setOver(true);
    };
    const onDragEnter = (event) => {
        event.preventDefault();
        event.stopPropagation();
        setOver(true);
    };
    const onDragLeave = (event) => {
        event.preventDefault();
        event.stopPropagation();
        // Не гасим подсветку при переходе на дочерний элемент.
        if (!event.relatedTarget || !el.contains(event.relatedTarget)) {
            setOver(false);
        }
    };
    const onDrop = (event) => {
        event.preventDefault();
        event.stopPropagation();
        setOver(false);

        if (!event.dataTransfer) return;
        const { jsIds, names, sizes, rejected } = storeFiles(event.dataTransfer.files);
        if (jsIds.length > 0 || rejected.length > 0) {
            dotNetRef.invokeMethodAsync('OnFilesSelected', jsIds, names, sizes, rejected);
        }
    };

    el.addEventListener('dragover', onDragOver);
    el.addEventListener('dragenter', onDragEnter);
    el.addEventListener('dragleave', onDragLeave);
    el.addEventListener('drop', onDrop);

    dropZones.set(elementId, { el, onDragOver, onDragEnter, onDragLeave, onDrop });
}

export function detachDropZone(elementId) {
    const zone = dropZones.get(elementId);
    if (!zone) return;

    zone.el.removeEventListener('dragover', zone.onDragOver);
    zone.el.removeEventListener('dragenter', zone.onDragEnter);
    zone.el.removeEventListener('dragleave', zone.onDragLeave);
    zone.el.removeEventListener('drop', zone.onDrop);
    zone.el.classList.remove(DROPZONE_OVER_CLASS);
    dropZones.delete(elementId);
}

const dropZones = new Map();

// Отправляет один сохранённый файл. Прогресс приходит в .NET через OnUploadProgress,
// результат — в возвращаемом промисале (JSON ответа сервера).
export function startUpload(url, dotNetRef, jsId, taskId) {
    const file = pendingFiles.get(jsId);
    if (!file) {
        return Promise.reject(new Error('Файл недоступен для загрузки'));
    }

    const formData = new FormData();
    formData.append('file', file, file.name);

    return new Promise((resolve, reject) => {
        const xhr = new XMLHttpRequest();
        xhr.open('POST', url, true);
        activeUploads.set(taskId, xhr);

        xhr.upload.onprogress = (event) => {
            if (event.lengthComputable && dotNetRef) {
                const percent = Math.round((event.loaded / event.total) * 100);
                dotNetRef.invokeMethodAsync('OnUploadProgress', taskId, percent);
            }
        };

        const finish = () => activeUploads.delete(taskId);

        xhr.onload = () => {
            finish();
            if (xhr.status >= 200 && xhr.status < 300) {
                resolve(xhr.responseText);
            } else {
                reject(new Error(`Ошибка загрузки: HTTP ${xhr.status}`));
            }
        };

        xhr.onerror = () => { finish(); reject(new Error('Ошибка сети при загрузке файла')); };
        xhr.onabort = () => { finish(); reject(new Error('Загрузка отменена')); };
        xhr.ontimeout = () => { finish(); reject(new Error('Превышено время ожидания загрузки')); };

        xhr.send(formData);
    });
}

// tasks: taskId -> xhr текущих отправок; нужен, чтобы отменять по конкретному файлу.
const activeUploads = new Map();

export function cancelUpload(taskId) {
    const xhr = activeUploads.get(taskId);
    if (xhr) {
        activeUploads.delete(taskId);
        xhr.abort();
    }
}

// Освобождает файл из памяти браузера, когда он больше не нужен.
export function releaseFile(jsId) {
    pendingFiles.delete(jsId);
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