using System.ComponentModel;
using System.Drawing;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using NtStreamer.Client.Core.Helpers;
using NtStreamer.Client.Core.Models.Channels;
using NtStreamer.SDK.Models;

namespace NtStreamer.Client.Ui.ViewModels.Pages.ChannelWizard;

/// <summary>
/// Перекодирование выбранного файла: кодеки и целевые параметры дорожек. Размер и битрейт задаются
/// намерением (масштаб или пиксели, качество или битрейт), а разницу версий сервера берёт на себя
/// <see cref="TranscodeDraft.Build"/> - шаг про неё не знает.</summary>
public sealed partial class TranscodeStepViewModel : WizardStepViewModel
{
    private IReadOnlyList<EnumChoice<int>> _sampleRateChoices = [];
    private IReadOnlyList<EnumChoice<int?>> _audioBitrateChoices = [];

    public TranscodeStepViewModel(ChannelWizardViewModel wizard, TranscodeDraft transcode)
        : base(wizard)
    {
        Transcode = transcode;

        // Списки звука готовы до зеркал: контрол обязан увидеть элемент, когда к нему привяжутся.
        RebuildAudioChoices(transcode.AudioCodec);

        VideoCodec = ChoiceOf(TranscodeDraft.VideoCodecChoices, transcode.VideoCodec);
        AudioCodec = ChoiceOf(TranscodeDraft.AudioCodecChoices, transcode.AudioCodec);
        SizeModeChoice = ChoiceOf(TranscodeDraft.SizeModeChoices, transcode.SizeMode);
        BitrateModeChoice = ChoiceOf(TranscodeDraft.BitrateModeChoices, transcode.BitrateMode);
        Channels = ChoiceOf(TranscodeDraft.ChannelChoices, transcode.AudioChannels);
        SyncSizeMirrors();
        SyncRateMirrors();
        SyncAudioMirrors();

        Transcode.PropertyChanged += OnTranscodePropertyChanged;
    }

    public override string Title => "Перекодирование";

    /// <summary>Черновик перекодирования; принадлежит источнику, шаг правит его поля напрямую.</summary>
    public TranscodeDraft Transcode { get; }

    /// <summary>Проценты масштаба для editable-списка: выбор из ходовых или ввод своего.</summary>
    public IReadOnlyList<int> ScalePercents => TranscodeDraft.ScalePercents;

    [ObservableProperty] public partial EnumChoice<CodecType>? VideoCodec { get; set; }

    [ObservableProperty] public partial EnumChoice<CodecType>? AudioCodec { get; set; }

    /// <summary>Масштаб или фиксированный размер.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(UseScale))]
    [NotifyPropertyChangedFor(nameof(UseFixed))]
    public partial EnumChoice<SizeMode>? SizeModeChoice { get; set; }

    /// <summary>Качество, постоянный битрейт или решение кодировщика.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(UseConstant))]
    [NotifyPropertyChangedFor(nameof(UseVariable))]
    public partial EnumChoice<BitrateMode>? BitrateModeChoice { get; set; }

    /// <summary>Процент масштаба как текст: editable-список отдаёт ввод строкой, число живёт в черновике.</summary>
    [ObservableProperty]
    public partial string? ScalePercentText { get; set; }

    /// <summary>Ширина кадра в пикселях: поле работает в decimal, черновик - в int; пусто - по пропорции.</summary>
    [ObservableProperty]
    public partial decimal? FixedWidth { get; set; }

    /// <summary>Высота кадра в пикселях; пусто - по пропорции.</summary>
    [ObservableProperty]
    public partial decimal? FixedHeight { get; set; }

    /// <summary>Битрейт видео, кбит/с: то же числовое поле в decimal, черновик - в int.</summary>
    [ObservableProperty]
    public partial decimal? BitrateKbps { get; set; }

    /// <summary>Качество 0..100 (выше = лучше).</summary>
    [ObservableProperty]
    public partial decimal? QualityValue { get; set; }

    /// <summary>Частоты выбранного аудиокодека: другая не откроется у энкодера.</summary>
    public IReadOnlyList<EnumChoice<int>> SampleRateChoices => _sampleRateChoices;

    /// <summary>Ходовые битрейты кодека, плюс тот, что уже стоит в канале, и «не задан».</summary>
    public IReadOnlyList<EnumChoice<int?>> AudioBitrateChoices => _audioBitrateChoices;

    [ObservableProperty] public partial EnumChoice<int>? SampleRate { get; set; }

    /// <summary>Каналы выбранного звука: сервер делает только моно и стерео.</summary>
    [ObservableProperty]
    public partial EnumChoice<int>? Channels { get; set; }

    [ObservableProperty] public partial EnumChoice<int?>? AudioBitrate { get; set; }

    /// <summary>Размер задают масштабом: поле процента видно, пиксельные - нет.</summary>
    public bool UseScale => SizeModeChoice?.Value == SizeMode.Scale;

    /// <summary>Размер задают пикселями.</summary>
    public bool UseFixed => SizeModeChoice?.Value == SizeMode.Fixed;

    /// <summary>Поле битрейта видно только постоянному потоку (CBR).</summary>
    public bool UseConstant => BitrateModeChoice?.Value == BitrateMode.Constant;

    /// <summary>Поле качества видно только переменному потоку (VBR).</summary>
    public bool UseVariable => BitrateModeChoice?.Value == BitrateMode.Variable;

    /// <summary>В источнике есть видео - или снимка файла нет и судить не о чем.</summary>
    public bool HasVideo => Draft.FileSource.File is not { Streams.Count: > 0 }
                            || Draft.FileSource.File.Streams.Any(r => r.MediaType == MediaType.Video);

    /// <summary>В источнике есть звук - или снимка файла нет и судить не о чем.</summary>
    public bool HasAudio => Draft.FileSource.File is not { Streams.Count: > 0 }
                            || Draft.FileSource.File.Streams.Any(r => r.MediaType == MediaType.Audio);

    /// <summary>Карточка видео: перекодирование включено и дорожка в источнике есть.</summary>
    public bool ShowVideo => Transcode.Enabled && HasVideo;

    /// <summary>Карточка аудио - то же для звуковой дорожки.</summary>
    public bool ShowAudio => Transcode.Enabled && HasAudio;

    /// <summary>Во что намерение сложится: «≈960×540 из 1920×1080»; пусто, когда менять нечего.</summary>
    public string? SizePreview => BuildSizePreview();

    partial void OnVideoCodecChanged(EnumChoice<CodecType>? value)
    {
        if (value is not null)
        {
            Transcode.VideoCodec = value.Value;
        }
    }

    partial void OnAudioCodecChanged(EnumChoice<CodecType>? value)
    {
        if (value is null)
        {
            return;
        }

        Transcode.AudioCodec = value.Value;
        RebuildAudioChoices(value.Value);
        SyncAudioMirrors();
    }

    partial void OnSizeModeChoiceChanged(EnumChoice<SizeMode>? value)
    {
        if (value is not null)
        {
            Transcode.SizeMode = value.Value;
            OnPropertyChanged(nameof(SizePreview));
        }
    }

    partial void OnBitrateModeChoiceChanged(EnumChoice<BitrateMode>? value)
    {
        if (value is not null)
        {
            Transcode.BitrateMode = value.Value;
        }
    }

    partial void OnScalePercentTextChanged(string? value)
    {
        // Пустое поле - масштаб по умолчанию (как в источнике); нераспознанное оставляем черновик
        // как есть, ошибку про него скажет проверка шага.
        if (string.IsNullOrWhiteSpace(value))
        {
            Transcode.ScalePercent = TranscodeDraft.DefaultPercent;
        }
        else if (int.TryParse(value, out var percent))
        {
            Transcode.ScalePercent = percent;
        }

        OnPropertyChanged(nameof(SizePreview));
    }

    partial void OnFixedWidthChanged(decimal? value)
    {
        Transcode.FixedWidth = Rounded(value);
        OnPropertyChanged(nameof(SizePreview));
    }

    partial void OnFixedHeightChanged(decimal? value)
    {
        Transcode.FixedHeight = Rounded(value);
        OnPropertyChanged(nameof(SizePreview));
    }

    partial void OnBitrateKbpsChanged(decimal? value)
    {
        Transcode.VideoBitrateKbps = Rounded(value);
    }

    partial void OnQualityValueChanged(decimal? value)
    {
        Transcode.VideoQuality = Rounded(value);
    }

    partial void OnSampleRateChanged(EnumChoice<int>? value)
    {
        if (value is not null)
        {
            Transcode.AudioSampleRate = value.Value;
        }
    }

    partial void OnChannelsChanged(EnumChoice<int>? value)
    {
        if (value is not null)
        {
            Transcode.AudioChannels = value.Value;
        }
    }

    partial void OnAudioBitrateChanged(EnumChoice<int?>? value)
    {
        // «Не задан» здесь - настоящее значение (value.Value == null), а не отказ от выбора.
        if (value is not null)
        {
            Transcode.AudioBitrateKbps = value.Value;
        }
    }

    /// <summary>Готовый набор звука одной кнопкой: кодека, частоты, каналов и битрейта разом.</summary>
    [RelayCommand]
    private void ApplyPreset(AudioPreset? preset)
    {
        if (preset is null)
        {
            return;
        }

        Transcode.Apply(preset);
        AudioCodec = ChoiceOf(TranscodeDraft.AudioCodecChoices, Transcode.AudioCodec);
        Channels = ChoiceOf(TranscodeDraft.ChannelChoices, Transcode.AudioChannels);
        RebuildAudioChoices(Transcode.AudioCodec);
        SyncAudioMirrors();
    }

    public override Task OnEnterAsync(CancellationToken cancellationToken)
    {
        // Дорожки становятся известны после выбора файла, а перекодировать то, чего в источнике нет,
        // нельзя: выключенная дорожка просто не попадёт в конфиг.
        Transcode.VideoEnabled &= HasVideo;
        Transcode.AudioEnabled &= HasAudio;
        OnPropertyChanged(nameof(ShowVideo));
        OnPropertyChanged(nameof(ShowAudio));
        OnPropertyChanged(nameof(SizePreview));
        return Task.CompletedTask;
    }

    protected override string? ValidateStep()
    {
        return Transcode.Validate();
    }

    protected override void DisposeCore()
    {
        Transcode.PropertyChanged -= OnTranscodePropertyChanged;
    }

    private void OnTranscodePropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        // Черновик меняют и вне шага (загрузка канала, главный переключатель) - превью и карточки
        // пересчитываются по его событиям, а зеркала режимов догоняют группировку со стороны.
        switch (e.PropertyName)
        {
            case nameof(TranscodeDraft.SizeMode):
                SizeModeChoice = ChoiceOf(TranscodeDraft.SizeModeChoices, Transcode.SizeMode);
                OnPropertyChanged(nameof(SizePreview));
                break;
            case nameof(TranscodeDraft.ScalePercent):
                ScalePercentText = Transcode.ScalePercent?.ToString();
                OnPropertyChanged(nameof(SizePreview));
                break;
            case nameof(TranscodeDraft.FixedWidth):
                FixedWidth = Transcode.FixedWidth;
                OnPropertyChanged(nameof(SizePreview));
                break;
            case nameof(TranscodeDraft.FixedHeight):
                FixedHeight = Transcode.FixedHeight;
                OnPropertyChanged(nameof(SizePreview));
                break;
            case nameof(TranscodeDraft.BitrateMode):
                BitrateModeChoice = ChoiceOf(TranscodeDraft.BitrateModeChoices, Transcode.BitrateMode);
                break;
            case nameof(TranscodeDraft.VideoBitrateKbps):
                BitrateKbps = Transcode.VideoBitrateKbps;
                break;
            case nameof(TranscodeDraft.VideoQuality):
                QualityValue = Transcode.VideoQuality;
                break;
            case nameof(TranscodeDraft.VideoEnabled):
                OnPropertyChanged(nameof(SizePreview));
                break;
            case nameof(TranscodeDraft.Enabled):
                OnPropertyChanged(nameof(ShowVideo));
                OnPropertyChanged(nameof(ShowAudio));
                break;
        }
    }

    /// <summary>Размеры видеодорожки файла; null, если снимка нет или видео не распознано.</summary>
    private Size? SourceSize()
    {
        return VideoSizePreview.SourceSize(Draft.FileSource.File?.File);
    }

    /// <summary>Поля размера - видение тех же полей черновика в тех единицах, что нужны контролам.</summary>
    private void SyncSizeMirrors()
    {
        ScalePercentText = Transcode.ScalePercent?.ToString();
        FixedWidth = Transcode.FixedWidth;
        FixedHeight = Transcode.FixedHeight;
    }

    /// <summary>Поля скорости - видение тех же чисел черновика.</summary>
    private void SyncRateMirrors()
    {
        BitrateKbps = Transcode.VideoBitrateKbps;
        QualityValue = Transcode.VideoQuality;
    }

    private void SyncAudioMirrors()
    {
        SampleRate = ChoiceOf(_sampleRateChoices, Transcode.AudioSampleRate);
        AudioBitrate = ChoiceOf(_audioBitrateChoices, Transcode.AudioBitrateKbps);
    }

    /// <summary>Число из поля обратно в черновик: поле живёт в decimal, контракт - в int.</summary>
    private static int? Rounded(decimal? value)
    {
        return value is { } number ? (int)Math.Round(number) : null;
    }

    /// <summary>Пересобирает списки частот и битрейтов под кодек. Зеркала не трогает.</summary>
    private void RebuildAudioChoices(CodecType codec)
    {
        _sampleRateChoices = TranscodeCatalog.SampleRatesFor(codec)
            .Select(hz => new EnumChoice<int>(hz, $"{hz} Гц"))
            .ToArray();

        List<int> ladder = new(TranscodeDraft.BitrateLadderFor(codec));

        // Значение вне списка законно: канал мог создать другой клиент. Скрыть его - значит показать
        // «не задан» вместо реальных 137 кбит/с.
        if (Transcode.AudioBitrateKbps is > 0 && !ladder.Contains(Transcode.AudioBitrateKbps.Value))
        {
            ladder.Add(Transcode.AudioBitrateKbps.Value);
            ladder.Sort();
        }

        _audioBitrateChoices =
        [
            new EnumChoice<int?>(null, "не задан (128 кбит/с)"),
            .. ladder.Select(kbps => new EnumChoice<int?>(kbps, $"{kbps} кбит/с"))
        ];

        OnPropertyChanged(nameof(SampleRateChoices));
        OnPropertyChanged(nameof(AudioBitrateChoices));
    }

    private static EnumChoice<T>? ChoiceOf<T>(IReadOnlyList<EnumChoice<T>> choices, T value)
    {
        // null, если значения в списке нет: поле остаётся пустым, а ошибку про него говорит черновик -
        // подставить первое попавшееся значило бы молча сменить настройку канала.
        return choices.FirstOrDefault(c => EqualityComparer<T>.Default.Equals(c.Value, value));
    }

    private string? BuildSizePreview()
    {
        // Видео не перекодируется - размер менять не о чем: превью бы врало о выключенной дорожке.
        if (!Transcode.VideoEnabled)
        {
            return null;
        }

        Size? source = SourceSize();
        if (source is not { } src)
        {
            return null;
        }

        Size? target = Transcode.ResolveTarget(src);
        if (target is not { } dst || dst == src)
        {
            return null;
        }

        return $"≈{dst.Width}×{dst.Height} из {src.Width}×{src.Height}";
    }
}
