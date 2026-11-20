import { dotnet } from './_framework/dotnet.js'
import { registerPlayer } from './player.js'
import { registerClipboard } from './clipboard.js'

const is_browser = typeof window != "undefined";
if (!is_browser) throw new Error(`Expected to be running in a browser`);

const dotnetRuntime = await dotnet
    .withDiagnosticTracing(false)
    .withApplicationArgumentsFromQuery()
    .withModuleConfig({
        // Drives the splash progress bar in app.css via CSS variables, mirroring how Blazor
        // forwards --blazor-load-percentage. Fires per downloaded resource (there are many).
        onDownloadResourceProgress: (loaded, total) => {
            if (total <= 0) return;
            const percentage = (loaded / total) * 100;
            const root = globalThis.document.documentElement;
            root.style.setProperty("--wasm-load-percentage", `${percentage}%`);
            root.style.setProperty("--wasm-load-percentage-text", `"${Math.floor(percentage)}%"`);
        },
    })
    .create();

// Used by BrowserNavigationPlatform.cs via [JSImport(..., "navigation")].
dotnetRuntime.setModuleImports("navigation", {
    getPath: () => globalThis.location.pathname,
    pushState: (path) => {
        if (globalThis.location.pathname !== path) {
            globalThis.history.pushState(null, "", path);
        }
    },
    replaceState: (path) => globalThis.history.replaceState(null, "", path),
    setTitle: (title) => { globalThis.document.title = title; },
    subscribePopState: (callback) =>
        globalThis.addEventListener("popstate", () => callback(globalThis.location.pathname)),
});

// Used by BrowserInteractionHints.cs: touch-sized controls on phones and tablets.
const coarsePointer = globalThis.matchMedia("(pointer: coarse)");
dotnetRuntime.setModuleImports("interaction", {
    isCoarsePointer: () => coarsePointer.matches,
    subscribeCoarsePointer: (callback) =>
        coarsePointer.addEventListener("change", (e) => callback(e.matches)),
});

// Used by Program.cs: the browser app works only with the server it was loaded from.
dotnetRuntime.setModuleImports("host", {
    getOrigin: () => globalThis.location.origin,
});

// MSE/WebSocket player: the video element floats over the Avalonia canvas.
registerPlayer(dotnetRuntime);

registerClipboard(dotnetRuntime);

const config = dotnetRuntime.getConfig();

await dotnetRuntime.runMain(config.mainAssemblyName, [globalThis.location.href]);
