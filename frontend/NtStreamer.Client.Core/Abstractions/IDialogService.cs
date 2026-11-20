using System.Threading;
using System.Threading.Tasks;

namespace NtStreamer.Client.Core.Abstractions;

/// <summary>Platform dialogs shown by view models (confirmations of destructive actions).</summary>
public interface IDialogService
{
    /// <summary>Shows a confirmation dialog; true when the user accepts.</summary>
    Task<bool> ConfirmAsync(string title, string message, string confirmText, CancellationToken cancellationToken);
}
