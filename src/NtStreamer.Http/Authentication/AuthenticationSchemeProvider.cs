namespace NtStreamer.Http.Authentication;

internal static class AuthenticationSchemesProvider
{
    public static IList<string> AvailableSchemes => [BasicAuthenticationHandler.SchemeName];
}