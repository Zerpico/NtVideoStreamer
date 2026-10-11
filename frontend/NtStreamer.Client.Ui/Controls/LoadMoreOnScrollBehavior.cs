using System;
using System.Windows.Input;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Xaml.Interactivity;

namespace NtStreamer.Client.Ui.Controls;

/// <summary>
/// Догружает страницу, когда список прокрутили к концу.
/// </summary>
/// <remarks>
/// <para>
/// Слушает <see cref="ScrollViewer.ScrollChangedEvent"/> bubbling-обработчиком на самом списке:
/// внутренний <see cref="ScrollViewer"/> - часть шаблона <see cref="ListBox"/>, по имени к нему не
/// подойти, а событие и так идёт снизу вверх. Порог считается от конца содержимого, а не от колёсика,
/// поэтому слайдер, PageDown и перетаскивание полосы дают ровно тот же эффект, что и прокрутка мышью.
/// </para>
/// <para>
/// Одно измеренное содержимое = один зовок: повторный запрос уходит, только когда высота содержимого
/// реально изменилась (пришла страница) либо когда команда снова стала исполнимой после неудачи.
/// Поэтому поведение не устраивает шторм из одинаковых окон, а список, который не догрузился,
/// остаётся с кнопкой «ещё» - она и есть точка повторного запроса.
/// </para>
/// <para>
/// Первый зовок обычно приходит, пока идущая загрузка держит команду занятой: прокрутка к низу
/// случается раньше, чем освобождается очередь. Такой зовок запоминается и исполняется, как только
/// команда отпускает, - иначе список, уже лежащий на месте у низа, не дождался бы следующего события
/// и догрузка не началась бы никогда.
/// </para>
/// <para>
/// Поведение работает только там, где у списка есть собственная конечная высота обзора: без неё
/// содержимое развёрнуто на весь свой рост, прокручивать нечего и событий не бывает. В мастере это
/// держит <c>AppFileListHeight</c> в <c>FileSourceStepView.axaml</c>.
/// </para>
/// <para>
/// <see cref="Command"/>, <see cref="CommandParameter"/> и <see cref="Threshold"/> -
/// <see cref="StyledProperty{T}"/>, а не обычные свойства: XAML-компилятор привязывает
/// <c>{Binding LoadMoreCommand}</c> только к свойству Avalonia, иначе привязка в разметке не собирается.
/// </para>
/// </remarks>
public sealed class LoadMoreOnScrollBehavior : Behavior<ListBox>
{
    /// <summary>Запас до конца содержимого, с которого список считается долистанным.</summary>
    public const double DefaultThreshold = 120;

    public static readonly StyledProperty<ICommand?> CommandProperty =
        AvaloniaProperty.Register<LoadMoreOnScrollBehavior, ICommand?>(nameof(Command));

    public static readonly StyledProperty<object?> CommandParameterProperty =
        AvaloniaProperty.Register<LoadMoreOnScrollBehavior, object?>(nameof(CommandParameter));

    public static readonly StyledProperty<double> ThresholdProperty =
        AvaloniaProperty.Register<LoadMoreOnScrollBehavior, double>(nameof(Threshold), DefaultThreshold);

    private readonly EventHandler<ScrollChangedEventArgs> _onScrollChanged;

    /// <summary>Высота содержимого, на которой команда уже звалась; null - право позвать возвращено.</summary>
    private double? _signalledExtent;

    /// <summary>Низ, заставший команду занятой: догрузить при первой же возможности.</summary>
    private double? _pendingExtent;

    /// <summary>Тот <see cref="ScrollViewer"/>, что носит список: по нему повторяем проверку без события.</summary>
    private ScrollViewer? _scroller;

    public LoadMoreOnScrollBehavior()
    {
        _onScrollChanged = OnScrollChanged;
    }

    /// <summary>Команда догрузки страницы; обычно <c>LoadMoreCommand</c> шага.</summary>
    public ICommand? Command
    {
        get => GetValue(CommandProperty);
        set => SetValue(CommandProperty, value);
    }

    /// <summary>Значение, передаваемое команде.</summary>
    public object? CommandParameter
    {
        get => GetValue(CommandParameterProperty);
        set => SetValue(CommandParameterProperty, value);
    }

    /// <summary>Расстояние до конца содержимого в пикселях, при котором зовётся догрузка.</summary>
    public double Threshold
    {
        get => GetValue(ThresholdProperty);
        set => SetValue(ThresholdProperty, value);
    }

    protected override void OnAttachedToVisualTree()
    {
        base.OnAttachedToVisualTree();
        AssociatedObject?.AddHandler(ScrollViewer.ScrollChangedEvent, _onScrollChanged, RoutingStrategies.Bubble);
    }

    protected override void OnDetachedFromVisualTree()
    {
        AssociatedObject?.RemoveHandler(ScrollViewer.ScrollChangedEvent, _onScrollChanged);
        _scroller = null;
        base.OnDetachedFromVisualTree();
    }

    protected override void OnDetaching()
    {
        if (Command is not null)
        {
            Command.CanExecuteChanged -= OnCommandCanExecuteChanged;
        }

        base.OnDetaching();
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);

        switch (change.Property.Name)
        {
            case nameof(Command):
                RepointCommand(change.OldValue as ICommand, change.NewValue as ICommand);
                return;

            case nameof(CommandParameter):
            case nameof(Threshold):
                // Низ того же содержимого при других параметрах - уже другой низ: звать можно заново.
                _signalledExtent = null;
                _pendingExtent = null;
                return;
        }
    }

    private void RepointCommand(ICommand? previous, ICommand? next)
    {
        if (previous is not null)
        {
            previous.CanExecuteChanged -= OnCommandCanExecuteChanged;
        }

        if (next is not null)
        {
            next.CanExecuteChanged += OnCommandCanExecuteChanged;
        }

        // Новая команда ничего ещё не звала: право позвать возвращается целиком.
        _signalledExtent = null;
        _pendingExtent = null;
    }

    private void OnScrollChanged(object? sender, ScrollChangedEventArgs e)
    {
        // Само событие несёт только приращения: размеры берутся у того ScrollViewer, что его поднял.
        if (e.Source is not ScrollViewer scroller)
        {
            return;
        }

        _scroller = scroller;
        Evaluate(scroller);
    }

    /// <summary>
    /// Решает, пора ли звать догрузку, по тому <see cref="ScrollViewer"/>, который реально носит список.
    /// </summary>
    /// <remarks>
    /// Проверка отделена от события прокрутки, потому что событие - единственный будильник поведения, а
    /// приходит оно только при изменении отступа, содержимого или окна обзора. Список, стоящий у низа
    /// и не двигающийся с места, больше не изменится никогда - и полагаться на «следующий раз придёт
    /// событие» значит оставить догрузку мёртвой до первого движения колесика.
    /// </remarks>
    private void Evaluate(ScrollViewer scroller)
    {
        double extent = scroller.Extent.Height;
        double viewport = scroller.Viewport.Height;

        // Пока содержимое не разложено, мерить нечего: нулевой extent приходит до первой строки.
        if (extent <= 0 || viewport <= 0)
        {
            return;
        }

        // Порог - абсолютное расстояние до конца содержимого, а не «экран с копейками»: окно списка
        // в мастере всего пять строк, и при пороге по высоте обзора зона срабатывания накрыла бы весь
        // прокручиваемый диапазон - первая же прокрутка на пиксель тянула бы следующее окно, не
        // доходя до конца.
        double remaining = extent - (viewport + scroller.Offset.Y);
        if (remaining > Threshold)
        {
            return;
        }

        // Конец один и тот же - значит, этого содержимого мы уже касались. Условие выполняется и для
        // короткого списка: если содержимое меньше окна, остаток отрицательный, и первая же страница
        // вытянет список за окно, после чего порог придётся проходить заново.
        if (_signalledExtent is double last && Math.Abs(extent - last) < 1)
        {
            return;
        }

        // Страж тратится только на состоявшийся зовок. Первая прокрутка часто приходит, пока идущая
        // загрузка держит команду: потрать мы право и тогда, список застрял бы у низа до следующего
        // события, а его может и не быть.
        if (!Execute())
        {
            _pendingExtent = extent;
            return;
        }

        _pendingExtent = null;
        _signalledExtent = extent;
    }

    private void OnCommandCanExecuteChanged(object? sender, EventArgs e)
    {
        // Догрузка закончилась (удалось или нет): следующий раз у низа имеет право позвать заново.
        _signalledExtent = null;

        // Отложенный зовок: низ застал команду занятой, и события прокрутки больше не будет -
        // список лежит на месте. Догружаем, как только команда отпустила.
        if (_pendingExtent is null)
        {
            return;
        }

        _pendingExtent = null;

        if (_scroller is ScrollViewer scroller)
        {
            Evaluate(scroller);
        }
    }

    /// <summary>Зовёт догрузку. False - команда сейчас не может её исполнить, зовок не состоялся.</summary>
    private bool Execute()
    {
        ICommand? command = Command;
        if (command is null || !command.CanExecute(CommandParameter))
        {
            return false;
        }

        command.Execute(CommandParameter);
        return true;
    }
}
