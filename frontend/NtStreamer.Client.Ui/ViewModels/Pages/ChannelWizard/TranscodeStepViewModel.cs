using System.ComponentModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using NtStreamer.Client.Core.Helpers;
using NtStreamer.Client.Core.Models.Channels;
using NtStreamer.SDK.Models;

namespace NtStreamer.Client.Ui.ViewModels.Pages.ChannelWizard;

/// <summary>
/// Перекодирование выбранного файла: кодеки и целевые параметры дорожек. Размер кадра задаётся
/// намерением, предпросмотр показывает результат, а в пиксели намерение переводит сервер.</summary>
public sealed partial class TranscodeStepViewModel : WizardStepViewModel
{
    private IReadOnlyList<EnumChoice<int>> _sampleRateChoices = [];
    private IReadOnlyList<EnumChoice<int?>> _audioBitrateChoices = [];

    public TranscodeStepViewModel(ChannelWizardViewModel wizard, TranscodeDraft transcode)
        : base(wizard)
    {
        Transcode = transcode;

        // Старый сервер дроби не разберёт, а -1 поймёт буквально, поэтому в списке только пиксели.
        bool relative = wizard.SupportsRelativeSize;
        SizeModeChoices = relative ? TranscodeDraft.ModeChoices : [TranscodeDraft.ModeChoices[0]];
        SideChoices = relative
            ? TranscodeDraft.SideChoices
            : [.. TranscodeDraft.SideChoices.Where(c => c.Value != SizeSide.Ratio)];

        // Потолок и качество старый сервер потеряет молча - остаётся только средний битрейт.
        ControlChoices = wizard.SupportsRateControl
            ? TranscodeDraft.ControlChoices
            : [.. TranscodeDraft.ControlChoices.Where(c => c.Value is RateControl.Automatic or RateControl.Average)];

        // Списки звука готовы до зеркал: контрол обязан увидеть элемент, когда к нему привяжутся.
        RebuildAudioChoices(transcode.AudioCodec);

        VideoCodec = ChoiceOf(TranscodeDraft.VideoCodecChoices, transcode.VideoCodec);
        AudioCodec = ChoiceOf(TranscodeDraft.AudioCodecChoices, transcode.AudioCodec);
        Channels = ChoiceOf(TranscodeDraft.ChannelChoices, transcode.AudioChannels);
        SizeMode = ChoiceOf(SizeModeChoices, transcode.RelativeMode && relative);
        DeriveSize();
        RateMode = ChoiceOf(ControlChoices, transcode.RateMode);
        SyncRateMirrors();
        SyncAudioMirrors();

        Transcode.PropertyChanged += OnTranscodePropertyChanged;
    }

    public override string Title => "Перекодирование";

    /// <summary>Черновик перекодирования; принадлежит источнику, шаг правит его поля напрямую.</summary>
    public TranscodeDraft Transcode { get; }

    /// <summary>Способы задать размер, какие понимает этот сервер.</summary>
    public IReadOnlyList<EnumChoice<bool>> SizeModeChoices { get; }

    /// <summary>Чем задают сторону кадра в фиксированном режиме.</summary>
    public IReadOnlyList<EnumChoice<SizeSide>> SideChoices { get; }

    /// <summary>Способы регулировать скорость, какие понимает этот сервер.</summary>
    public IReadOnlyList<EnumChoice<RateControl>> ControlChoices { get; }

    [ObservableProperty]
    public partial EnumChoice<CodecType>? VideoCodec { get; set; }

    [ObservableProperty]
    public partial EnumChoice<CodecType>? AudioCodec { get; set; }

    /// <summary>Масштаб или фиксированный размер - только группировка тех же двух значений.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(UseScale))]
    [NotifyPropertyChangedFor(nameof(UseFixed))]
    [NotifyPropertyChangedFor(nameof(WidthIsPixels))]
    [NotifyPropertyChangedFor(nameof(HeightIsPixels))]
    [NotifyPropertyChangedFor(nameof(SizePreview))]
    public partial EnumChoice<bool>? SizeMode { get; set; }

    /// <summary>Ширина долей в режиме «Масштаб».</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(SizePreview))]
    public partial EnumChoice<double>? WidthScale { get; set; }

    /// <summary>Высота долей в режиме «Масштаб».</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(SizePreview))]
    public partial EnumChoice<double>? HeightScale { get; set; }

    /// <summary>Чем задана ширина в режиме «Фиксированный».</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(WidthIsPixels))]
    [NotifyPropertyChangedFor(nameof(SizePreview))]
    public partial EnumChoice<SizeSide>? WidthSide { get; set; }

    /// <summary>Чем задана высота в режиме «Фиксированный».</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HeightIsPixels))]
    [NotifyPropertyChangedFor(nameof(SizePreview))]
    public partial EnumChoice<SizeSide>? HeightSide { get; set; }

    /// <summary>Пиксели ширины, когда сторона задаётся ими.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(SizePreview))]
    public partial decimal? WidthPixels { get; set; }

    /// <summary>Пиксели высоты, когда сторона задаётся ими.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(SizePreview))]
    public partial decimal? HeightPixels { get; set; }

    /// <summary>Средний, постоянный, с потолком или качество - только группировка тех же трёх чисел.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(UseBitrate))]
    [NotifyPropertyChangedFor(nameof(UseCeiling))]
    [NotifyPropertyChangedFor(nameof(UseQuality))]
    public partial EnumChoice<RateControl>? RateMode { get; set; }

    /// <summary>Средний битрейт, кбит/с: числовое поле работает в decimal, черновик - в int.</summary>
    [ObservableProperty]
    public partial decimal? BitrateKbps { get; set; }

    /// <summary>Потолок битрейта, кбит/с.</summary>
    [ObservableProperty]
    public partial decimal? CeilingKbps { get; set; }

    /// <summary>Качество 0..100.</summary>
    [ObservableProperty]
    public partial decimal? QualityValue { get; set; }

    /// <summary>Частоты выбранного аудиокодека: другая не откроется у энкодера.</summary>
    public IReadOnlyList<EnumChoice<int>> SampleRateChoices => _sampleRateChoices;

    /// <summary>Ходовые битрейты кодека, плюс тот, что уже стоит в канале, и «не задан».</summary>
    public IReadOnlyList<EnumChoice<int?>> AudioBitrateChoices => _audioBitrateChoices;

    [ObservableProperty]
    public partial EnumChoice<int>? SampleRate { get; set; }

    /// <summary>Каналы выбранного звука: сервер делает только моно и стерео.</summary>
    [ObservableProperty]
    public partial EnumChoice<int>? Channels { get; set; }

    [ObservableProperty]
    public partial EnumChoice<int?>? AudioBitrate { get; set; }

    /// <summary>Размер задают долями: пиксельные поля не нужны.</summary>
    public bool UseScale => SizeMode?.Value == true;

    /// <summary>Размер задают пикселями или выбором стороны.</summary>
    public bool UseFixed => !UseScale;

    /// <summary>Числовое поле ширины видно, только когда ширина задаётся пикселями.</summary>
    public bool WidthIsPixels => UseFixed && WidthSide?.Value == SizeSide.Pixels;

    /// <summary>Числовое поле высоты - то же для высоты.</summary>
    public bool HeightIsPixels => UseFixed && HeightSide?.Value == SizeSide.Pixels;

    /// <summary>Битрейт задают все режимы, кроме «Решает кодировщик» и качества.</summary>
    public bool UseBitrate => RateMode?.Value is RateControl.Average or RateControl.Constant or RateControl.Capped;

    /// <summary>Поле потолка - только переменному потоку: в «Постоянном» потолок равен среднему.</summary>
    public bool UseCeiling => RateMode?.Value == RateControl.Capped;

    /// <summary>Поле качества - только режиму качества.</summary>
    public bool UseQuality => RateMode?.Value == RateControl.Quality;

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

    partial void OnSizeModeChanged(EnumChoice<bool>? value)
    {
        if (value is null)
        {
            return;
        }

        Transcode.RelativeMode = value.Value;

        // Те же два значения, но другими контролами: зеркала выводятся заново, а не пишутся в черновик.
        DeriveSize();
    }

    partial void OnWidthScaleChanged(EnumChoice<double>? value)
    {
        if (value is not null)
        {
            Transcode.VideoWidth = value.Value;
        }
    }

    partial void OnHeightScaleChanged(EnumChoice<double>? value)
    {
        if (value is not null)
        {
            Transcode.VideoHeight = value.Value;
        }
    }

    partial void OnWidthSideChanged(EnumChoice<SizeSide>? value)
    {
        if (value is null)
        {
            return;
        }

        switch (value.Value)
        {
            case SizeSide.Pixels when WidthPixels is not > 0:
                // Пустое поле подставляется размером источника: правит зеркало, оно же и пишет черновик.
                WidthPixels = SourceSize()?.Width;
                return;
            case SizeSide.Pixels:
                Transcode.VideoWidth = (double)WidthPixels!.Value;
                return;
            case SizeSide.Ratio:
                Transcode.VideoWidth = TranscodeDraft.Ratio;
                return;
            default:
                Transcode.VideoWidth = 0;
                return;
        }
    }

    partial void OnHeightSideChanged(EnumChoice<SizeSide>? value)
    {
        if (value is null)
        {
            return;
        }

        switch (value.Value)
        {
            case SizeSide.Pixels when HeightPixels is not > 0:
                HeightPixels = SourceSize()?.Height;
                return;
            case SizeSide.Pixels:
                Transcode.VideoHeight = (double)HeightPixels!.Value;
                return;
            case SizeSide.Ratio:
                Transcode.VideoHeight = TranscodeDraft.Ratio;
                return;
            default:
                Transcode.VideoHeight = 0;
                return;
        }
    }

    partial void OnWidthPixelsChanged(decimal? value)
    {
        if (value is > 0)
        {
            Transcode.VideoWidth = (double)value.Value;
            return;
        }

        // Стёртое поле - не «ноль пикселей», а возврат к источнику: список выбора за этим и следит.
        if (WidthSide?.Value == SizeSide.Pixels)
        {
            WidthSide = ChoiceOf(SideChoices, SizeSide.Source);
        }
    }

    partial void OnHeightPixelsChanged(decimal? value)
    {
        if (value is > 0)
        {
            Transcode.VideoHeight = (double)value.Value;
            return;
        }

        if (HeightSide?.Value == SizeSide.Pixels)
        {
            HeightSide = ChoiceOf(SideChoices, SizeSide.Source);
        }
    }

    partial void OnRateModeChanged(EnumChoice<RateControl>? value)
    {
        if (value is null)
        {
            return;
        }

        // Те же три числа, но другими контролами: UseControl подводит значения к режиму.
        Transcode.UseControl(value.Value);
        SyncRateMirrors();
    }

    partial void OnBitrateKbpsChanged(decimal? value)
    {
        Transcode.VideoBitrateKbps = Rounded(value);
    }

    partial void OnCeilingKbpsChanged(decimal? value)
    {
        Transcode.VideoMaxBitrateKbps = Rounded(value);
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
        return Transcode.Validate() ?? MissingPixels() ?? RelativeUnsupportedError() ?? RateUnsupportedError();
    }

    /// <summary>Сторона, выбранная пикселями, но без числа, - не настройка: подставить его некуда,
    /// когда размер источника неизвестен.</summary>
    private string? MissingPixels()
    {
        if (WidthIsPixels && TranscodeCatalog.Unit(Transcode.VideoWidth) != SizeUnit.Pixels)
        {
            return "Введите ширину в пикселях.";
        }

        return HeightIsPixels && TranscodeCatalog.Unit(Transcode.VideoHeight) != SizeUnit.Pixels
            ? "Введите высоту в пикселях."
            : null;
    }

    protected override void DisposeCore()
    {
        Transcode.PropertyChanged -= OnTranscodePropertyChanged;
    }

    private void OnTranscodePropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        // Черновик меняют и вне шага (загрузка канала, главный переключатель) - превью и карточки
        // пересчитываются по его событиям.
        if (e.PropertyName is nameof(TranscodeDraft.VideoWidth)
            or nameof(TranscodeDraft.VideoHeight)
            or nameof(TranscodeDraft.Enabled))
        {
            OnPropertyChanged(nameof(SizePreview));
            OnPropertyChanged(nameof(ShowVideo));
            OnPropertyChanged(nameof(ShowAudio));
        }

        // Загрузка приносит группировку и числа со стороны - зеркала догоняют черновик.
        if (e.PropertyName == nameof(TranscodeDraft.RateMode))
        {
            RateMode = ChoiceOf(ControlChoices, Transcode.RateMode);
        }
        else if (e.PropertyName is nameof(TranscodeDraft.VideoBitrateKbps)
                 or nameof(TranscodeDraft.VideoMaxBitrateKbps)
                 or nameof(TranscodeDraft.VideoQuality))
        {
            SyncRateMirrors();
        }
    }

    /// <summary>Старый сервер прочитает только пиксели: дроби он не разберёт, а -1 поймёт буквально.</summary>
    private string? RelativeUnsupportedError()
    {
        if (Wizard.SupportsRelativeSize)
        {
            return null;
        }

        return TranscodeCatalog.Unit(Transcode.VideoWidth) is SizeUnit.Scale or SizeUnit.Ratio
            || TranscodeCatalog.Unit(Transcode.VideoHeight) is SizeUnit.Scale or SizeUnit.Ratio
            ? "Этот сервер понимает только точные пиксели."
            : null;
    }

    /// <summary>Потолок и качество старый сервер проигнорирует, не сказав ни слова.</summary>
    private string? RateUnsupportedError()
    {
        if (Wizard.SupportsRateControl)
        {
            return null;
        }

        // Решает группировка, а не числа: лишние числа режим не отправит.
        return Transcode.RateMode is not (RateControl.Automatic or RateControl.Average)
            ? "Этот сервер понимает только средний битрейт."
            : null;
    }

    /// <summary>Зеркала размера - видение тех же двух дробей, что хранит черновик.</summary>
    private void DeriveSize()
    {
        // Режим берётся из зеркала, а не из черновика: старый сервер черновика «Масштаб» не увидит.
        if (UseScale)
        {
            WidthScale = ChoiceOf(TranscodeDraft.ScaleChoices, Transcode.VideoWidth ?? 0);
            HeightScale = ChoiceOf(TranscodeDraft.ScaleChoices, Transcode.VideoHeight ?? 0);
            return;
        }

        WidthSide = ChoiceOf(SideChoices, SideOf(Transcode.VideoWidth));
        HeightSide = ChoiceOf(SideChoices, SideOf(Transcode.VideoHeight));
        WidthPixels = PixelsOf(Transcode.VideoWidth);
        HeightPixels = PixelsOf(Transcode.VideoHeight);
    }

    private static SizeSide SideOf(double? value) => TranscodeCatalog.Unit(value) switch
    {
        SizeUnit.Pixels => SizeSide.Pixels,
        SizeUnit.Ratio => SizeSide.Ratio,
        _ => SizeSide.Source
    };

    private static decimal? PixelsOf(double? value) =>
        TranscodeCatalog.Unit(value) == SizeUnit.Pixels ? (decimal)Math.Round(value!.Value) : null;

    /// <summary>Размеры видеодорожки файла; null, если снимка нет или видео не распознано.</summary>
    private (int Width, int Height)? SourceSize() => VideoSizePreview.SourceSize(Draft.FileSource.File?.File);

    private void SyncAudioMirrors()
    {
        SampleRate = ChoiceOf(_sampleRateChoices, Transcode.AudioSampleRate);
        AudioBitrate = ChoiceOf(_audioBitrateChoices, Transcode.AudioBitrateKbps);
    }

    /// <summary>Поля скорости - видение тех же трёх чисел, что хранит черновик.</summary>
    private void SyncRateMirrors()
    {
        BitrateKbps = Transcode.VideoBitrateKbps;
        CeilingKbps = Transcode.VideoMaxBitrateKbps;
        QualityValue = Transcode.VideoQuality;
    }

    /// <summary>Число из поля обратно в черновик: поле живёт в decimal, контракт - в int.</summary>
    private static int? Rounded(decimal? value) => value is { } number ? (int)Math.Round(number) : null;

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
        (int Width, int Height)? source = SourceSize();
        if (source is not { } src)
        {
            return null;
        }

        (int Width, int Height)? target = VideoSizePreview.Resolve(
            src.Width, src.Height, Transcode.VideoWidth, Transcode.VideoHeight);
        if (target is not { } dst || (dst.Width, dst.Height) == (src.Width, src.Height))
        {
            return null;
        }

        return $"≈{dst.Width}×{dst.Height} из {src.Width}×{src.Height}";
    }
}
