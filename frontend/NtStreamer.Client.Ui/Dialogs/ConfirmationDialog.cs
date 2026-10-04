using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using FluentAvalonia.UI.Controls;
using NtStreamer.Client.Core.ViewModels;

namespace NtStreamer.Client.Ui.Dialogs;

/// <summary>Shows a FluentAvalonia confirmation dialog for a <see cref="PageViewModel.ConfirmRequest"/>.</summary>
public static class ConfirmationDialog
{
    public static async Task<bool> ShowAsync(TopLevel? topLevel, PageViewModel.ConfirmRequest request)
    {
        if (topLevel is null)
            return false;

        var dialog = new FAContentDialog
        {
            Title = request.Title,
            Content = new TextBlock
            {
                Text = request.Message,
                TextWrapping = TextWrapping.Wrap,
                HorizontalAlignment = HorizontalAlignment.Stretch,
            },
            PrimaryButtonText = request.ConfirmText,
            CloseButtonText = "Отмена",
            DefaultButton = FAContentDialogButton.Primary,
        };

        return await dialog.ShowAsync(topLevel) == FAContentDialogResult.Primary;
    }
}