using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using FluentAvalonia.UI.Controls;

namespace NtStreamer.Client.Ui.Dialogs;

/// <summary>Shows a FluentAvalonia confirmation dialog.</summary>
public static class ConfirmationDialog
{
    public static async Task<bool> ShowAsync(TopLevel? topLevel, string title, string message, string confirmText)
    {
        if (topLevel is null)
            return false;

        var dialog = new FAContentDialog
        {
            Title = title,
            Content = new TextBlock
            {
                Text = message,
                TextWrapping = TextWrapping.Wrap,
                HorizontalAlignment = HorizontalAlignment.Stretch,
            },
            PrimaryButtonText = confirmText,
            CloseButtonText = "Отмена",
            DefaultButton = FAContentDialogButton.Primary,
        };

        return await dialog.ShowAsync(topLevel) == FAContentDialogResult.Primary;
    }
}