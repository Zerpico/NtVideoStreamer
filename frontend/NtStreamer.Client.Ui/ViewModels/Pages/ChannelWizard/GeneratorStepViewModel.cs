using CommunityToolkit.Mvvm.ComponentModel;
using NtStreamer.Client.Core.Models.Channels;
using NtStreamer.SDK.Models;

namespace NtStreamer.Client.Ui.ViewModels.Pages.ChannelWizard;

/// <summary> Шаг тестового генератора: размер кадра, частота, паттерн и кодек </summary>
public sealed partial class GeneratorStepViewModel : WizardStepViewModel
{
    public GeneratorStepViewModel(ChannelWizardViewModel wizard, GeneratorDraft generator)
        : base(wizard)
    {
        Generator = generator;
        Patterns = GeneratorDraft.PatternChoices;
        Codecs = GeneratorDraft.CodecChoices;
        Pattern = Patterns.FirstOrDefault(c => c.Value == Generator.Pattern);
        Codec = Codecs.FirstOrDefault(c => Equals(c.Value, Generator.VideoCodec));
    }

    public override string Title => "Генератор";

    /// <summary>
    /// Черновик генератора: шаг правит его поля напрямую, а до остального черновика канала ему
    /// дела нет.
    /// </summary>
    public GeneratorDraft Generator { get; }

    /// <summary>Паттерны, которые рисует серверный генератор.</summary>
    public IReadOnlyList<EnumChoice<FrameGeneratorType>> Patterns { get; }

    /// <summary> Кодеки, которые серверный генератор поднимает </summary>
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

    protected override string? ValidateStep()
    {
        return Generator.Validate();
    }
}
