namespace NtStreamer.Client.Core.Models.Channels;

/// <summary>
/// Значение вместе с подписью для выпадающего списка. Перечисления приходят с сервера по имени
/// (<c>Box</c>, <c>MPEG2VIDEO</c>), а показывать их надо по-русски и один раз, поэтому варианты
/// собираются в модели, а не извлекаются привязкой из <c>ToString()</c> прямо в XAML.
/// </summary>
/// <typeparam name="T">
/// Тип значения; разрешён nullable - вариант «не задавать» (сервер возьмёт свой по умолчанию) тоже
/// выбор, и у него нет значения перечисления.
/// </typeparam>
public sealed record EnumChoice<T>(T Value, string Label)
{
    /// <summary>
    /// Список рисует элемент этой подписью: переопределение <c>ToString()</c> заменяет
    /// <c>ItemTemplate</c> в каждом комбобоксе, где выбор - одно перечисление.
    /// </summary>
    public override string ToString() => Label;
}
