let subscription = null;

export function subscribe(dotNetObject) {
    unsubscribe();

    const notify = () => {
        if (!dotNetObject) return;
        const isOnline = navigator.onLine !== false;
        const isVisible = document.visibilityState !== "hidden";
        dotNetObject.invokeMethodAsync("OnSignal", isOnline, isVisible).catch(() => { });
    };

    const online = () => notify();
    const offline = () => notify();
    const visibility = () => notify();

    window.addEventListener("online", online);
    window.addEventListener("offline", offline);
    document.addEventListener("visibilitychange", visibility);
    subscription = { online, offline, visibility };

    notify();
}

export function unsubscribe() {
    if (!subscription) return;
    window.removeEventListener("online", subscription.online);
    window.removeEventListener("offline", subscription.offline);
    document.removeEventListener("visibilitychange", subscription.visibility);
    subscription = null;
}
