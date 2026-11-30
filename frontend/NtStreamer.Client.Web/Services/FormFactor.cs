using NtStreamer.Client.Shared.Services;

namespace NtStreamer.Client.Web.Services;

public class FormFactor : IFormFactor
{
    public string GetFormFactor()
    {
        return "Web";
    }

    public string GetPlatform()
    {
        return "Browser (WebAssembly)";
    }
}
