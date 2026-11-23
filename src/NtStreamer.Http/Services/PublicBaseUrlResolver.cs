using Microsoft.AspNetCore.Http;

namespace NtStreamer.Http.Services;

internal static class PublicBaseUrlResolver
{
    public static string Resolve(string? configuredBaseUrl, HttpContext context)
    {
        if (!string.IsNullOrWhiteSpace(configuredBaseUrl))
            return ValidateAndNormalize(configuredBaseUrl);

        string requestOrigin = $"{context.Request.Scheme}://{context.Request.Host}{context.Request.PathBase}";
        if (!Uri.TryCreate(requestOrigin, UriKind.Absolute, out Uri? requestUri) ||
            requestUri.Scheme is not ("http" or "https") ||
            string.IsNullOrWhiteSpace(requestUri.Host))
        {
            throw new InvalidOperationException("Unable to determine the request origin for external links.");
        }

        return Normalize(requestUri);
    }

    private static string ValidateAndNormalize(string value)
    {
        if (!Uri.TryCreate(value.Trim(), UriKind.Absolute, out Uri? uri) ||
            uri.Scheme is not ("http" or "https") ||
            string.IsNullOrWhiteSpace(uri.Host) ||
            !string.IsNullOrEmpty(uri.UserInfo) ||
            !string.IsNullOrEmpty(uri.Query) ||
            !string.IsNullOrEmpty(uri.Fragment))
        {
            throw new InvalidOperationException(
                "ServerConfig.PublicBaseUrl must be an absolute HTTP(S) URL without credentials, query, or fragment.");
        }

        return Normalize(uri);
    }

    private static string Normalize(Uri uri)
    {
        var builder = new UriBuilder(uri)
        {
            Path = uri.AbsolutePath.TrimEnd('/')
        };
        return builder.Uri.GetLeftPart(UriPartial.Authority) + uri.AbsolutePath.TrimEnd('/');
    }
}
