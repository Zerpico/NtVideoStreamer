using System.Collections.Generic;
using Frontend.Models;

namespace Frontend.ViewModels.Pages;

// Placeholder: static sample data until the server API exists.
public sealed class StorageViewModel : ServerPageViewModel
{
    public string UsedSpace => "124.5 GB of 512 GB";

    public double UsedPercent => 24.3;

    public IReadOnlyList<StorageFile> Files { get; } =
    [
        new("intro.mp4", "84.2 MB", "07.05.2026 18:29"),
        new("promo_2026.mkv", "1.2 GB", "28.09.2026 13:25"),
        new("background.mp4", "312 MB", "14.08.2026 22:11"),
        new("test_pattern.ts", "45.0 MB", "23.07.2026 20:08"),
    ];
}
