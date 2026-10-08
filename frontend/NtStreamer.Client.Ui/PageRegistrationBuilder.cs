using System;
using System.Diagnostics.CodeAnalysis;
using Avalonia.Controls;
using Microsoft.Extensions.DependencyInjection;
using NtStreamer.Client.Core.Abstractions;
using NtStreamer.Client.Core.Models;
using NtStreamer.Client.Core.Models.Navigation;
using NtStreamer.Client.Core.Services;
using NtStreamer.Client.Ui.Controls;
using NtStreamer.Client.Ui.ViewModels;

namespace NtStreamer.Client.Ui;

/// <summary>
/// Регистрация страниц. View model и view создаются делегатам
/// </summary>
/// <remarks>
/// <list type="bullet">
/// <item>
/// <see cref="ServerPageViewModel"/> - серверная страница (<see cref="PageScope.Server"/>). Показывает данные выбранного
/// сервера, view model создаётся из DI scope этого сервера (<see cref="ServerSession"/>) и получает его <see cref="ServerApi"/>.
/// </item>
/// <item>
/// <see cref="PageViewModel"/> - страница приложения (<see cref="PageScope.App"/>): список серверов, настройки.
/// View model создаётся из корневого контейнера.
/// </item>
/// </list>
/// <para>
/// <b>Сколько живёт view model</b> определяет флаг <c>keepAlive</c> (только для страниц без параметра):
/// </para>
/// </remarks>
public sealed class PageRegistrationBuilder(IServiceCollection services)
{
    private const DynamicallyAccessedMemberTypes Constructors = DynamicallyAccessedMemberTypes.PublicConstructors;

    /// <summary>Страница без параметра, обычно пункт меню.</summary>
    /// <param name="key">Уникальный ключ страницы. По нему же выбирается иконка в меню (MainView.axaml).</param>
    /// <param name="title">Заголовок в меню и в шапке страницы (view model может заменить его, см. <see cref="IPage.Title"/>).</param>
    /// <param name="placement">Где страница показана в меню.</param>
    /// <param name="path">URL страницы; по умолчанию "/{key}".</param>
    /// <param name="keepAlive">
    /// true - view model и view сохраняются между заходами (состояние, прокрутка, мгновенный возврат).
    /// false - создаются заново при каждом заходе и освобождаются при уходе (тяжёлые или редкие страницы).
    /// </param>
    /// <param name="parent">
    /// Ключ пункта меню, подсвеченного на этой странице. Нужен страницам вне меню, которые продолжаются
    /// раздела: мастер канала подсвечивает «Channels». Валидируется при построении реестра.
    /// </param>
    public PageRegistrationBuilder AddPage<[DynamicallyAccessedMembers(Constructors)] TViewModel, TView>(
        string key,
        string title,
        MenuPlacement placement = MenuPlacement.Main,
        string? path = null,
        bool keepAlive = true,
        string? parent = null)
        where TViewModel : PageViewModel
        where TView : Control, new()
    {
        PageScope scope = GetScope<TViewModel>();

        if (keepAlive && scope == PageScope.Server)
        {
            services.AddScoped<TViewModel>();
        }
        else if (keepAlive)
        {
            services.AddSingleton<TViewModel>();
        }

        return Add<TViewModel, TView>(new PageDescriptor<TViewModel>
        {
            Key = key,
            Title = title,
            Path = RoutePath.Normalize(path ?? "/" + key),
            Placement = placement,
            Scope = scope,
            KeepAlive = keepAlive,
            ParentKey = parent
        });
    }

    /// <summary>
    /// Страница с параметром, например канал: <c>/channels/42</c>. Не показывается в меню,
    /// view model всегда создаётся заново и освобождается при уходе.
    /// </summary>
    /// <param name="key">Уникальный ключ страницы.</param>
    /// <param name="title">Заголовок, пока view model не задала свой (имя канала после загрузки).</param>
    /// <param name="path">URL без параметра: для "/channels" страница открывается по "/channels/{параметр}".</param>
    /// <param name="parent">Ключ пункта меню, подсвеченного на этой странице (список каналов).</param>
    public PageRegistrationBuilder AddPageWithArgs<[DynamicallyAccessedMembers(Constructors)] TViewModel, TView, TArgs>(
        string key,
        string title,
        string path,
        string? parent = null)
        where TViewModel : PageViewModel
        where TView : Control, new()
        where TArgs : class, IRouteArgs<TArgs>
    {
        return Add<TViewModel, TView>(new PageDescriptor<TViewModel, TArgs>
        {
            Key = key,
            Title = title,
            Path = RoutePath.Normalize(path),
            Placement = MenuPlacement.Hidden,
            Scope = GetScope<TViewModel>(),
            KeepAlive = false,
            ParentKey = parent
        });
    }

    /// <summary>
    /// Мастер-страница с опциональным параметром (список каналов: "/channels" без выбора, "/channels/42" с ним).
    /// View model сохраняется между заходами (keepAlive), параметр меняется на месте через
    /// <see cref="IReroutablePage.OnRouteChanged"/>, а не пересозданием страницы.
    /// </summary>
    /// <param name="key">Уникальный ключ страницы. По нему же выбирается иконка в меню (MainView.axaml).</param>
    /// <param name="title">Заголовок в меню и в шапке страницы (view model может заменить его, см. <see cref="IPage.Title"/>).</param>
    /// <param name="placement">Где страница показана в меню.</param>
    /// <param name="path">URL без параметра; по умолчанию "/{key}".</param>
    public PageRegistrationBuilder AddMasterPage<[DynamicallyAccessedMembers(Constructors)] TViewModel, TView, TArgs>(
        string key,
        string title,
        MenuPlacement placement = MenuPlacement.Main,
        string? path = null)
        where TViewModel : PageViewModel, IReroutablePage
        where TView : Control, new()
        where TArgs : class, IRouteArgs<TArgs>
    {
        PageScope scope = GetScope<TViewModel>();

        if (scope == PageScope.Server)
        {
            services.AddScoped<TViewModel>();
        }
        else
        {
            services.AddSingleton<TViewModel>();
        }

        return Add<TViewModel, TView>(new MasterPageDescriptor<TViewModel, TArgs>
        {
            Key = key,
            Title = title,
            Path = RoutePath.Normalize(path ?? "/" + key),
            Placement = placement,
            Scope = scope,
            KeepAlive = true
        });
    }

    /// <summary>Серверная страница - та, чья view model работает с сервером (наследник <see cref="ServerPageViewModel"/>).</summary>
    private static PageScope GetScope<TViewModel>()
    {
        return typeof(TViewModel).IsAssignableTo(typeof(ServerPageViewModel)) ? PageScope.Server : PageScope.App;
    }

    private PageRegistrationBuilder Add<TViewModel, TView>(PageDescriptor page)
        where TView : Control, new()
    {
        services.AddSingleton(page);
        services.AddSingleton(new PageViewFactory(typeof(TViewModel), static () => new TView()));
        return this;
    }
}
