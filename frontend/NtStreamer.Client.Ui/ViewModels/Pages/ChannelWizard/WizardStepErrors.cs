using System.Collections.Concurrent;
using System.ComponentModel;
using CommunityToolkit.Mvvm.ComponentModel;

namespace NtStreamer.Client.Ui.ViewModels.Pages.ChannelWizard;

/// <summary>
/// Сообщения об ошибках полей одного шага, привязываемые из XAML как <c>{Binding Errors[ИмяПоля]}</c>.
/// </summary>
/// <remarks>
/// <para>
/// Замена встроенной валидации Avalonia: её плагин DataAnnotations в 12-й версии по умолчанию выключен,
/// и его пришлось бы включать во всех головах проектов. Здесь тот же результат - подпись под полем,
/// видимая по наличию ошибки, - но текст лежит в контракте шага, а не в стиле контрола, и проверка
/// шага агрегируется <see cref="WizardStepViewModel.Validate"/> без <c>INotifyDataErrorInfo</c>.
/// </para>
/// <para>
/// Ошибок на шаг немного (у поля максимум одна), поэтому словарь дешевле специальной коллекции:
/// привязка к отсутствующему ключу просто даёт null, и подпись под полем не показывается.
/// </para>
/// </remarks>
public sealed partial class WizardStepErrors : ObservableObject
{
    /// <summary>
    /// Имя, которым уведомляется привязка-индексатор. Avalonia инвалидирует <c>{Binding Errors[Поле]}</c>
    /// только по объявленному свойству-индексатору: <c>ReflectionIndexerNode.ShouldUpdate</c> ищет
    /// <c>GetDeclaredProperty(e.PropertyName)</c> среди индексаторов типа. Поэтому <c>"Item"</c>
    /// (общее имя индексатора), а не <c>Item[Поле]</c> - по такому имени свойство не находится, и
    /// привязка осталась бы висеть на прошлом значении. Пустое имя тоже не годится: тот же поиск
    /// бросает <c>ArgumentNullException</c> на <c>GetDeclaredProperty(null)</c>.
    /// </summary>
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
        foreach (string property in _errors.Keys.ToArray())
        {
            Set(property, null);
        }
    }
}
