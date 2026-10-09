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
    }

    private void OnScrollChanged(object? sender, ScrollChangedEventArgs e)
    {
        // Само событие несёт только приращения: размеры берутся у того ScrollViewer, что его поднял.
        if (e.Source is not ScrollViewer scroller)
        {
            return;
        }

        double extent = scroller.Extent.Height;
        double viewport = scroller.Viewport.Height;

        // Пока содержимое не разложено, мерить нечего: нулевой extent приходит до первой строки.
        if (extent <= 0 || viewport <= 0)
        {
            return;
        }

        double remaining = extent - (viewport + scroller.Offset.Y);
        if (remaining > Math.Max(Threshold, viewport))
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

        _signalledExtent = extent;
        Execute();
    }

    private void OnCommandCanExecuteChanged(object? sender, EventArgs e)
    {
        // Догрузка закончилась (удалось или нет): следующий раз у низа имеет право позвать заново.
        _signalledExtent = null;
    }

    private void Execute()
    {
        ICommand? command = Command;
        if (command is null || !command.CanExecute(CommandParameter))
        {
            return;
        }

        command.Execute(CommandParameter);
    }
}
