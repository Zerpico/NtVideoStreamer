using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;

namespace NtStreamer.Client.Core.Abstractions;

/// <summary>
/// A file the user picked or dropped. The opener is stored (not the stream) and called again on every
/// upload attempt, so retrying a failed upload re-reads the file.
/// </summary>
public sealed record PickedFile(string Name, long Length, Func<CancellationToken, Task<Stream>> OpenAsync);

/// <summary>Platform file picker. Implemented in the UI so view models stay free of Avalonia types.</summary>
public interface IFilePicker
{
    /// <summary>Opens the system file picker and returns the chosen files; empty when the user cancels.</summary>
    Task<IReadOnlyList<PickedFile>> PickMultipleAsync(CancellationToken cancellationToken);

    /// <summary>
    /// Opens the system file picker for a single file; null when the user cancels. Used where a second
    /// choice makes no sense - the wizard channel source is one file.
    /// </summary>
    Task<PickedFile?> PickSingleAsync(CancellationToken cancellationToken);
}
