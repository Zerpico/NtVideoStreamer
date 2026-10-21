using NtStreamer.Client.Core.Abstractions;
using NtStreamer.Client.Core.Services;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using FluentAvalonia.UI.Controls;

namespace NtStreamer.Client.Ui.Services;

/// <summary>Confirmation dialogs on top of <see cref="Dialogs.ConfirmationDialog"/>.</summary>
internal sealed class AvaloniaDialogService(RootProvider roots, ShellOverlayState shellState) : IDialogService
{
    public async Task<bool> ConfirmAsync(string title, string message, string confirmText,
        CancellationToken cancellationToken)
    {
        var dialog = new FAContentDialog
        {
            Title = title,
            Content = new TextBlock
            {
                Text = message,
                TextWrapping = TextWrapping.Wrap,
                HorizontalAlignment = HorizontalAlignment.Stretch
            },
            PrimaryButtonText = confirmText,
            CloseButtonText = "Отмена",
            DefaultButton = FAContentDialogButton.Primary
        };

        using var modal = shellState.EnterModal();
        return await dialog.ShowAsync(roots.Current) == FAContentDialogResult.Primary;
    }
}
