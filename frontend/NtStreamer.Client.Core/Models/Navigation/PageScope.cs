
namespace NtStreamer.Client.Core.Models.Navigation;

public enum PageScope
{
    /// <summary>Page shows data of the selected server; its view model lives in the server DI scope.</summary>
    Server,

    /// <summary>Page does not depend on a server (server list, app settings); its view model lives in the root container.</summary>
    App,
}
