using System;
using System.Diagnostics.CodeAnalysis;
using Microsoft.Extensions.DependencyInjection;

namespace Frontend.Navigation;

/// <summary>Page without a parameter (menu items).</summary>
public sealed class PageDescriptor<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors)] TViewModel>
    : PageDescriptor
    where TViewModel : class, IPage
{
    public override Type ViewModelType => typeof(TViewModel);

    // Kept-alive view models are registered in DI by PageRegistrationBuilder (Scoped or Singleton), the container owns them.
    // The others are not registered, so that the container does not hold disposable instances until its scope ends;
    // the navigation disposes them when the page is left.
    public override IPage CreatePage(IServiceProvider services, IRouteArgs? args) =>
        KeepAlive
            ? services.GetRequiredService<TViewModel>()
            : ActivatorUtilities.CreateInstance<TViewModel>(services);
}
