using System.Threading;
using System.Threading.Tasks;
using NtStreamer.Client.Ui.Abstractions;
using NtStreamer.Client.Ui.Dialogs;

namespace NtStreamer.Client.Ui.Services;

/// <summary>Confirmation dialogs on top of <see cref="Dialogs.ConfirmationDialog"/>.</summary>
internal sealed class AvaloniaDialogService(RootProvider roots) : IDialogService
{
    public Task<bool> ConfirmAsync(string title, string message, string confirmText, CancellationToken cancellationToken) =>
        ConfirmationDialog.ShowAsync(roots.Current, title, message, confirmText);
}
