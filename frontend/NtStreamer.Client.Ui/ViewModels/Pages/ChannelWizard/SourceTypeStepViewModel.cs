using System.ComponentModel;
using CommunityToolkit.Mvvm.ComponentModel;
using NtStreamer.Client.Core.Models.Channels;

namespace NtStreamer.Client.Ui.ViewModels.Pages.ChannelWizard;

/// <summary>
/// Объединённый шаг источника: выбор типа и активный редактор.
/// Редакторы создаются один раз, сохраняют ввод и освобождаются вместе с шагом.
/// При правке канала тип фиксирован, но параметры источника доступны для изменения.
/// </summary>
public sealed partial class SourceTypeStepViewModel : WizardStepViewModel
{
    public SourceTypeStepViewModel(ChannelWizardViewModel wizard, IReadOnlyList<SourceTypeOption> options)
        : base(wizard)
    {
        Options = options;

        // Уже выбранный тип (возврат назад по крошкам) показывает отмеченную карточку. SetType внутри
        // черновика guard'ит совпадение, так что этот присваивание ничего не сбрасывает.
        _initializing = true;
        Selected = wizard.Catalog.Find(wizard.Draft.Type);
        _initializing = false;
        wizard.PropertyChanged += OnWizardChanged;
    }

    /// <summary>Каталог типов источника; порядок и состав шагов задаёт он же.</summary>
    public IReadOnlyList<SourceTypeOption> Options { get; }

    public override string Title => "Источник";

    public bool CanSelectType => !Wizard.IsEditing && Wizard.CanMove;
    public bool CanEdit => !Wizard.IsBusy;

    [ObservableProperty]
    public partial WizardStepViewModel? Editor { get; private set; }

    private readonly Dictionary<ChannelSourceType, WizardStepViewModel> _editors = new();
    private int _selectionVersion;
    private bool _initializing;
    private bool _disposed;

    private void OnWizardChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(ChannelWizardViewModel.CanMove) or nameof(ChannelWizardViewModel.IsEditing))
            OnPropertyChanged(nameof(CanSelectType));
        if (e.PropertyName == nameof(ChannelWizardViewModel.IsBusy))
            OnPropertyChanged(nameof(CanEdit));
    }

    /// <summary>
    /// Редактор типа источника; создаётся один раз и живёт до освобождения шага. Единственное место в
    /// UI, где тип связан со своим шагом: новый источник - это черновик, исполняющий
    /// <see cref="ISourceDraft"/>, запись в <see cref="ISourceTypeCatalog"/> и этот кейс.
    /// </summary>
    private WizardStepViewModel? GetEditor(ChannelSourceType type)
    {
        if (_editors.TryGetValue(type, out var editor)) return editor;
        editor = type switch
        {
            ChannelSourceType.File => new FileSourceStepViewModel(Wizard, Draft.FileSource),
            ChannelSourceType.Generator => new GeneratorStepViewModel(Wizard, Draft.Generator),
            _ => null
        };
        if (editor is not null) _editors.Add(type, editor);
        return editor;
    }

    public override async Task OnEnterAsync(CancellationToken cancellationToken)
    {
        Editor = GetEditor(Draft.Type);
        if (Editor is not null) await Editor.OnEnterAsync(cancellationToken);
    }

    private async Task EnterEditorAsync(WizardStepViewModel editor, int version)
    {
        try { await editor.OnEnterAsync(Wizard.Token); }
        catch (OperationCanceledException) when (Wizard.Token.IsCancellationRequested) { }
        catch (Exception e)
        {
            if (!_disposed && version == _selectionVersion) StepError = e.Message;
        }
    }

    protected override void DisposeCore()
    {
        _disposed = true;
        ++_selectionVersion;
        Wizard.PropertyChanged -= OnWizardChanged;
        foreach (var editor in _editors.Values) editor.Dispose();
        _editors.Clear();
    }

    /// <summary>Выбранный вариант; назначение сразу пишет тип в черновик.</summary>
    [ObservableProperty]
    public partial SourceTypeOption? Selected { get; set; }

    partial void OnSelectedChanged(SourceTypeOption? value)
    {
        var type = value?.Type ?? ChannelSourceType.None;
        if ((Wizard.IsEditing || !Wizard.CanMove) && type != Draft.Type)
        {
            Selected = Wizard.Catalog.Find(Draft.Type);
            return;
        }
        Draft.SetType(type);
        StepError = null;
        Errors.Clear();
        Editor = GetEditor(type);
        int version = ++_selectionVersion;
        if (!_initializing && Editor is not null) _ = EnterEditorAsync(Editor, version);
    }

    protected override string? ValidateStep()
    {
        if (Selected is null)
        {
            Errors.Set(nameof(Selected), "Выберите, откуда брать видео.");
        }

        if (Editor is not null && !Editor.Validate())
            return Editor.StepError ?? "Проверьте параметры источника.";

        return Draft.Source is null ? "Выберите тип источника." : Draft.Source.Validate();
    }
}
