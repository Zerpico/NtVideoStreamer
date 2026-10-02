using System;
using System.Diagnostics.CodeAnalysis;
using Avalonia.Controls;
using Frontend.Navigation;
using Frontend.Presentation;
using Frontend.Servers;
using Frontend.ViewModels;
using Microsoft.Extensions.DependencyInjection;

namespace Frontend.Composition;

/// <summary>
/// Регистрация страниц. View model и view создаются делегатами, захваченными здесь с generic-типами,
/// поэтому потом ничего не создаётся по <see cref="Type"/> (безопасно для trimming и AOT).
/// </summary>
/// <remarks>
/// <para>
/// <b>Кому принадлежит страница</b> определяет базовый класс view model, а не параметр:
/// </para>
/// <list type="bullet">
/// <item>
/// <see cref="ServerPageViewModel"/> — серверная страница (<see cref="PageScope.Server"/>). Показывает данные выбранного
/// сервера, view model создаётся из DI scope этого сервера (<see cref="ServerSession"/>) и получает его <see cref="ServerApi"/>.
/// </item>
/// <item>
/// <see cref="PageViewModel"/> — страница приложения (<see cref="PageScope.App"/>): список серверов, настройки.
/// View model создаётся из корневого контейнера.
/// </item>
/// </list>
/// <para>
/// <b>Сколько живёт view model</b> определяет флаг <c>keepAlive</c> (только для страниц без параметра):
/// </para>
/// <list type="table">
/// <listheader><term>Страница</term><description>Регистрация в DI и владелец</description></listheader>
/// <item>
/// <term>серверная, keepAlive: true</term>
/// <description>Scoped: один экземпляр на сервер. Владеет scope сервера, освобождается при удалении сервера.</description>
/// </item>
/// <item>
/// <term>приложения, keepAlive: true</term>
/// <description>Singleton: один экземпляр на приложение. Владеет корневой контейнер.</description>
/// </item>
/// <item>
/// <term>keepAlive: false</term>
/// <description>
/// Не регистрируется. Новый экземпляр на каждый заход (ActivatorUtilities), освобождает навигация при уходе.
/// </description>
/// </item>
/// <item>
/// <term>с параметром (<see cref="AddPageWithArgs{TViewModel, TView, TArgs}"/>)</term>
/// <description>Всегда как keepAlive: false — состояние страницы целиком зависит от параметра.</description>
/// </item>
/// </list>
/// <para>
/// Почему не Transient: контейнер запоминает каждый созданный им IDisposable до конца своего scope,
/// а scope сервера живёт столько же, сколько сервер, — экземпляры копились бы в памяти.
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
    /// true — view model и view сохраняются между заходами (состояние, прокрутка, мгновенный возврат).
    /// false — создаются заново при каждом заходе и освобождаются при уходе (тяжёлые или редкие страницы).
    /// </param>
    public PageRegistrationBuilder AddPage<[DynamicallyAccessedMembers(Constructors)] TViewModel, TView>(
        string key,
        string title,
        MenuPlacement placement = MenuPlacement.Main,
        string? path = null,
        bool keepAlive = true)
        where TViewModel : PageViewModel
        where TView : Control, new()
    {
        var scope = GetScope<TViewModel>();

        if (keepAlive && scope == PageScope.Server)
            services.AddScoped<TViewModel>();
        else if (keepAlive)
            services.AddSingleton<TViewModel>();

        return Add<TViewModel, TView>(new PageDescriptor<TViewModel>
        {
            Key = key,
            Title = title,
            Path = RoutePath.Normalize(path ?? "/" + key),
            Placement = placement,
            Scope = scope,
            KeepAlive = keepAlive,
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
        where TViewModel : PageViewModel, IRoutePage<TArgs>
        where TView : Control, new()
        where TArgs : class, IRouteArgs<TArgs> =>
        Add<TViewModel, TView>(new PageDescriptor<TViewModel, TArgs>
        {
            Key = key,
            Title = title,
            Path = RoutePath.Normalize(path),
            Placement = MenuPlacement.Hidden,
            Scope = GetScope<TViewModel>(),
            KeepAlive = false,
            ParentKey = parent,
        });

    /// <summary>Серверная страница — та, чья view model работает с сервером (наследник <see cref="ServerPageViewModel"/>).</summary>
    private static PageScope GetScope<TViewModel>() =>
        typeof(TViewModel).IsAssignableTo(typeof(ServerPageViewModel)) ? PageScope.Server : PageScope.App;

    private PageRegistrationBuilder Add<TViewModel, TView>(PageDescriptor page)
        where TView : Control, new()
    {
        services.AddSingleton(page);
        services.AddSingleton(new PageViewFactory(typeof(TViewModel), static () => new TView()));
        return this;
    }
}
