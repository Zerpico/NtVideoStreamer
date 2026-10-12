using CommunityToolkit.Mvvm.ComponentModel;
using NtStreamer.Client.Core.Helpers;
using NtStreamer.Client.Core.Models.Channels;
using NtStreamer.Client.Core.Models.Storage;
using NtStreamer.SDK.Models;

namespace NtStreamer.Client.Ui.ViewModels.Pages.ChannelWizard;

/// <summary>
/// Перекодирование выбранного файла: включить блок, выбрать кодеки и целевые параметры дорожек.
/// Пустые поля означают «не задавать», поэтому шаг ничего не заполняет сам - он только показывает,
/// что именно остаётся «как в источнике».
/// </summary>
public sealed partial class TranscodeStepViewModel : WizardStepViewModel
{
    public TranscodeStepViewModel(ChannelWizardViewModel wizard, TranscodeDraft transcode)
        : base(wizard)
    {
        Transcode = transcode;
        VideoCodec = ChoiceOf(TranscodeDraft.VideoCodecChoices, transcode.VideoCodec);
        AudioCodec = ChoiceOf(TranscodeDraft.AudioCodecChoices, transcode.AudioCodec);
    }

    public override string Title => "Перекодирование";

    /// <summary>Черновик перекодирования; принадлежит источнику, шаг правит его поля напрямую.</summary>
    public TranscodeDraft Transcode { get; }

    /// <summary>Кодек видео из списка выбора; назначение пишет значение в черновик.</summary>
    [ObservableProperty]
    public partial EnumChoice<CodecType>? VideoCodec { get; set; }

    /// <summary>Кодек аудио из списка выбора.</summary>
    [ObservableProperty]
    public partial EnumChoice<CodecType>? AudioCodec { get; set; }

    /// <summary>Параметры исходных дорожек - чтобы «не задано» значило что-то конкретное.</summary>
    public string? SourceHint => BuildSourceHint();

    partial void OnVideoCodecChanged(EnumChoice<CodecType>? value)
    {
        if (value is not null)
        {
            Transcode.VideoCodec = value.Value;
        }
    }

    partial void OnAudioCodecChanged(EnumChoice<CodecType>? value)
    {
        if (value is not null)
        {
            Transcode.AudioCodec = value.Value;
        }
    }

    public override Task OnEnterAsync(CancellationToken cancellationToken)
    {
        // Файл выбирают на прошлом шаге, и к этому моменту он уже свой: подпись пересчитывается здесь.
        OnPropertyChanged(nameof(SourceHint));
        return Task.CompletedTask;
    }

    protected override string? ValidateStep()
    {
        return Transcode.Validate();
    }

    private static EnumChoice<CodecType>? ChoiceOf(
        IReadOnlyList<EnumChoice<CodecType>> choices, CodecType codec)
    {
        // null, если кодека в списке нет: поле остаётся пустым, а ошибку про него говорит черновик -
        // подставить первый попавшийся значило бы молча сменить настройку канала.
        return choices.FirstOrDefault(c => c.Value == codec);
    }

    /// <summary>Дорожки файла в одну строку: «В источнике: H.264 1920×1080, 25 fps · AAC 48000 Hz, 2 ch».</summary>
    private string? BuildSourceHint()
    {
        StorageFileItem? file = Draft.FileSource.File;
        if (file is null || file.Streams.Count == 0)
        {
            return null;
        }

        var parts = new List<string>(2);
        foreach (StorageStreamRow row in file.Streams)
        {
            if (row.MediaType is MediaType.Video or MediaType.Audio)
            {
                parts.Add($"{SourceConfigDisplay.GetCodecLabel(row.Codec)} {row.Details}");
            }
        }

        return parts.Count == 0 ? null : $"В источнике: {string.Join(" · ", parts)}";
    }
}
