using System.Collections.Concurrent;
using System.ComponentModel;
using CommunityToolkit.Mvvm.ComponentModel;

namespace NtStreamer.Client.Ui.ViewModels.Pages.ChannelWizard;

/// <summary> Сообщения об ошибках полей одного шага </summary>
public sealed class WizardStepErrors : ObservableObject
{
    private static readonly PropertyChangedEventArgs IndexerChanged = new("Item");

    private static readonly PropertyChangedEventArgs HasErrorsChanged = new(nameof(HasErrors));

    private readonly ConcurrentDictionary<string, string> _errors = new(StringComparer.Ordinal);

    /// <summary>Есть ли хоть одна ошибка поля - по этому признаку мастер решает, пустить ли дальше.</summary>
    public bool HasErrors => !_errors.IsEmpty;

    /// <summary>Сообщение об ошибке поля; null - полю не на что жаловаться.</summary>
    public string? this[string property] => _errors.GetValueOrDefault(property);

    /// <summary>Ставит или снимает ошибку поля и уведомляет привязки.</summary>
    public void Set(string property, string? error)
    {
        ArgumentException.ThrowIfNullOrEmpty(property);

        if (string.IsNullOrEmpty(error))
        {
            _errors.TryRemove(property, out _);
        }
        else
        {
            _errors[property] = error;
        }

        // Одно уведомление на все привязки к индексатору: полей на шаг мало, перечитать их дёшево.
        OnPropertyChanged(IndexerChanged);
        OnPropertyChanged(HasErrorsChanged);
    }

    /// <summary>Снимает все ошибки полей (перед проверкой шага).</summary>
    public void Clear()
    {
        if (_errors.IsEmpty)
        {
            return;
        }

        _errors.Clear();

        // Одно уведомление на всю очистку: привязки читают индексатор целиком.
        OnPropertyChanged(IndexerChanged);
        OnPropertyChanged(HasErrorsChanged);
    }
}
