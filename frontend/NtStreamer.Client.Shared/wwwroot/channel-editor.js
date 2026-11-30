const zones = new WeakMap();

export function attachDropZone(zone) {
    if (zones.has(zone)) return;
    let depth = 0;

    const hasFiles = event => Array.from(event.dataTransfer?.types ?? []).includes("Files");
    const prevent = event => {
        if (!hasFiles(event)) return false;
        event.preventDefault();
        event.stopPropagation();
        return true;
    };

    const onEnter = event => {
        if (!prevent(event)) return;
        depth++;
        zone.classList.add("drag-active");
    };
    const onOver = event => {
        if (!prevent(event)) return;
        if (event.dataTransfer) event.dataTransfer.dropEffect = "copy";
        zone.classList.add("drag-active");
    };
    const onLeave = event => {
        if (!prevent(event)) return;
        depth = Math.max(0, depth - 1);
        if (depth === 0) zone.classList.remove("drag-active");
    };
    const onDrop = event => {
        if (!prevent(event)) return;
        depth = 0;
        zone.classList.remove("drag-active");

        const input = zone.querySelector("input[type=file]");
        const files = event.dataTransfer?.files;
        if (!input || input.disabled || !files?.length) return;

        // Native file inputs don't consistently receive drops from a parent overlay.
        // Set the dropped FileList on Blazor's InputFile element and dispatch its normal change event.
        try {
            const transfer = new DataTransfer();
            for (const file of files) transfer.items.add(file);
            input.files = transfer.files;
        } catch {
            try { input.files = files; }
            catch { return; }
        }
        input.dispatchEvent(new Event("change", { bubbles: true }));
    };

    zone.addEventListener("dragenter", onEnter);
    zone.addEventListener("dragover", onOver);
    zone.addEventListener("dragleave", onLeave);
    zone.addEventListener("drop", onDrop);
    zones.set(zone, { onEnter, onOver, onLeave, onDrop });
}

export function detachDropZone(zone) {
    const handlers = zones.get(zone);
    if (!handlers) return;
    zone.removeEventListener("dragenter", handlers.onEnter);
    zone.removeEventListener("dragover", handlers.onOver);
    zone.removeEventListener("dragleave", handlers.onLeave);
    zone.removeEventListener("drop", handlers.onDrop);
    zone.classList.remove("drag-active");
    zones.delete(zone);
}
