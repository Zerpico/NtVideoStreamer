# NtStreamer.Client.Desktop

Desktop-клиент на PhotinoX.Blazor. Страницы, layout и стили используются из
`NtStreamer.Client.Shared`. MAUI workload для этого проекта не нужен.

## Запуск

Из корня репозитория:

```powershell
dotnet run --project frontend/NtStreamer.Client.Desktop/Client.Desktop.csproj
```

Требуется .NET 10 SDK. На Windows требуется Microsoft Edge WebView2 Runtime.
На Linux и macOS нужны системные зависимости PhotinoX (WebKitGTK на Linux,
WKWebView на macOS); сборку и запуск следует проверять на целевой ОС.

## Публикация

Обычная self-contained публикация для Windows x64:

```powershell
dotnet publish frontend/NtStreamer.Client.Desktop/Client.Desktop.csproj `
  -c Release -r win-x64 --self-contained true
```

NativeAOT-публикация с оптимизацией размера (Windows x64):

```powershell
dotnet publish frontend/NtStreamer.Client.Desktop/Client.Desktop.csproj `
  -c Release -r win-x64 -p:PublishAot=true `
  -o publish/desktop-aot-win-x64
```

AOT-настройки уже включены в `Client.Desktop.csproj` при `PublishAot=true`:
`OptimizationPreference=Size`, отключение PDB (`NativeDebugSymbols`, `DebugType`,
`DebugSymbols`), сохранение сборок PhotinoX/Blazor/клиента и `rd.xml` для
reflection-based JSON IPC Blazor WebView. Предупреждения `IL2026`/`IL3050`/`IL2104`
при публикации ожидаемы.

Рядом с exe должны оставаться `wwwroot` и нативные библиотеки (`PhotinoX.Native.dll`,
`WebView2Loader.dll`, `libSkiaSharp.dll`, `libHarfBuzzSharp.dll`). Установленный .NET
Runtime на машине пользователя не нужен; WebView2 Runtime должен быть установлен.
