using NtStreamer.Client.Core.Abstractions;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using FluentAvalonia.UI.Controls;

namespace NtStreamer.Client.Ui.Services;

/// <summary>Confirmation dialogs on top of <see cref="Dialogs.ConfirmationDialog"/>.</summary>
internal sealed class AvaloniaDialogService(RootProvider roots) : IDialogService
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

        return await dialog.ShowAsync(roots.Current) == FAContentDialogResult.Primary;
    }
}
