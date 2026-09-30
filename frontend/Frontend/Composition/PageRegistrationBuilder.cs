using System.Diagnostics.CodeAnalysis;
using Avalonia.Controls;
using Frontend.Navigation;
using Frontend.Presentation;
using Microsoft.Extensions.DependencyInjection;

namespace Frontend.Composition;

public sealed class PageRegistrationBuilder(IServiceCollection services)
{
    /// <summary>
    /// Registers a page: its view model, its view and a menu entry.
    /// </summary>
    /// <param name="key">Unique page key. Also used to pick the menu icon in XAML (see MainView.axaml).</param>
    /// <param name="title">Title shown in the menu and in the page header.</param>
    /// <param name="placement">Where the page is shown in the menu.</param>
    /// <param name="path">URL path of the page; defaults to "/{key}".</param>
    /// <param name="lifetime">
    /// View model lifetime. Singleton keeps the page state between visits; Transient recreates it on every visit.
    /// </param>
    public PageRegistrationBuilder Add<
        [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors)] TViewModel,
        [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors)] TView>(
        string key,
        string title,
        MenuPlacement placement = MenuPlacement.Main,
        string? path = null,
        ServiceLifetime lifetime = ServiceLifetime.Singleton)
        where TViewModel : class
        where TView : Control
    {
        services.AddSingleton(new PageDescriptor(
            key,
            title,
            PageRegistry.NormalizePath(path ?? "/" + key),
            placement,
            typeof(TViewModel)));

        services.Add(new ServiceDescriptor(typeof(TViewModel), typeof(TViewModel), lifetime));
        services.AddTransient<TView>();
        services.AddSingleton(new PageViewMapping(typeof(TViewModel), typeof(TView)));

        return this;
    }
}
