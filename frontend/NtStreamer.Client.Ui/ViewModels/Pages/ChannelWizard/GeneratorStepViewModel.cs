using CommunityToolkit.Mvvm.ComponentModel;
using NtStreamer.Client.Core.Models.Channels;
using NtStreamer.SDK.Models;

namespace NtStreamer.Client.Ui.ViewModels.Pages.ChannelWizard;

/// <summary>
/// Шаг тестового генератора: размер кадра, частота, паттерн и кодек.
/// </summary>
/// <remarks>
/// <para>
/// Значения живут в <see cref="WizardStepViewModel.Generator"/>, а не здесь: шаг - способ их ввести,
/// и при уходе назад черновик остаётся с тем, что ввели. Списки выбора (<see cref="Patterns"/>,
/// <see cref="Codecs"/>) берут подписи из <see cref="GeneratorDraft"/> - там же, где и границы
/// диапазонов, зеркала значений в этом шаге нет никакого.
/// </para>
/// <para>
/// Границы проставлены и в контролах, и в черновике: <c>NumericUpDown</c> не даёт ввести мусор,
/// а <see cref="ValidateStep"/> остаётся страховкой на случай, если ввод не зафиксировался
/// (значение из прошлой правки канала, не прошедшее проверку нынешними границами).
/// </para>
/// </remarks>
public sealed partial class GeneratorStepViewModel : WizardStepViewModel
{
    public GeneratorStepViewModel(ChannelWizardViewModel wizard)
        : base(wizard)
    {
        Patterns = GeneratorDraft.PatternChoices;
        Codecs = GeneratorDraft.CodecChoices;

        // Отмеченный вариант ищется по значению черновика, а не по позиции: правка канала могла
        // прийти с параметром, которого в списке по порядку нет.
        Pattern = Patterns.FirstOrDefault(c => c.Value == Generator.Pattern);
        Codec = Codecs.FirstOrDefault(c => Equals(c.Value, Generator.VideoCodec));
    }

    public override string Title => "Генератор";

    /// <summary>Параметры генератора из черновика; привязаны к ним напрямую (<c>{Binding Generator.Width}</c>).</summary>
    public GeneratorDraft Generator => Draft.Generator;

    /// <summary>Паттерны, которые рисует серверный генератор.</summary>
    public IReadOnlyList<EnumChoice<FrameGeneratorType>> Patterns { get; }

    /// <summary>
    /// Кодеки, которые серверный генератор поднимает, плюс «не задавать» - тогда поле конфига
    /// останется пустым и сервер возьмёт свой по умолчанию.
    /// </summary>
    public IReadOnlyList<EnumChoice<CodecType?>> Codecs { get; }

    /// <summary>Выбранный паттерн; назначение пишет значение в черновик.</summary>
    [ObservableProperty]
    public partial EnumChoice<FrameGeneratorType>? Pattern { get; set; }

    /// <summary>Выбранный кодек; пустой вариант оставляет <c>VideoCodec</c> незаданным.</summary>
    [ObservableProperty]
    public partial EnumChoice<CodecType?>? Codec { get; set; }

    partial void OnPatternChanged(EnumChoice<FrameGeneratorType>? value)
    {
        if (value is not null)
        {
            Generator.Pattern = value.Value;
        }
    }

    partial void OnCodecChanged(EnumChoice<CodecType?>? value)
    {
        if (value is not null)
        {
            Generator.VideoCodec = value.Value;
        }
    }

    protected override string? ValidateStep() => Generator.Validate();
}
