# NtStreamer.Client.Desktop

Desktop-клиент на PhotinoX.Blazor, созданный на основе Windows MAUI-клиента.
Страницы, layout и стили используются из `NtStreamer.Client.Shared`.
MAUI workload для этого проекта не нужен.

## Запуск

Из каталога `frontend3`:

```powershell
dotnet run --project NtStreamer.CLient.Desktop/Client.Desktop.csproj
```

Требуется .NET 10 SDK. На Windows требуется Microsoft Edge WebView2 Runtime.
На Linux и macOS нужны системные зависимости PhotinoX (WebKitGTK на Linux,
WKWebView на macOS); сборку и запуск следует проверять на целевой ОС.

## Публикация

Пример для Windows x64:

```powershell
dotnet publish NtStreamer.CLient.Desktop/Client.Desktop.csproj -c Release -r win-x64 --self-contained true
```

Не отделяйте исполняемый файл от остальных файлов публикации: приложению нужны
`wwwroot`, статические ресурсы общего проекта и нативные библиотеки PhotinoX.
NativeAOT и trimming по умолчанию не включены: совместимость общих Razor-компонентов
и Fluent UI с ними требует отдельной проверки.

Имя каталога `NtStreamer.CLient.Desktop` сохранено согласно запросу;
пространство имён и имя сборки — `NtStreamer.Client.Desktop`.
