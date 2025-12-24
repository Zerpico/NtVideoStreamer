using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using System.Linq;
using System.Net;
using System.Net.Http.Headers;
using System.Security.Claims;
using System.Text;
using System.Text.Encodings.Web;

namespace NtStreamer.Http.Authentication;

internal class BasicAuthenticationHandler : AuthenticationHandler<AuthenticationSchemeOptions>
{
    public const string SchemeName = "Basic";

    public BasicAuthenticationHandler(
        IOptionsMonitor<AuthenticationSchemeOptions> options,
        ILoggerFactory logger,
        UrlEncoder encoder)
        : base(options, logger, encoder)
    {
    }

    protected override Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        if (!Request.Headers.ContainsKey("Authorization"))
            return Task.FromResult(AuthenticateResult.Fail("Missing Authorization Header"));

        var authHeader = AuthenticationHeaderValue.Parse(Request.Headers["Authorization"].ToString());
        if (authHeader.Scheme != SchemeName)
            return Task.FromResult(AuthenticateResult.Fail("Invalid Scheme"));

        var base64 = Convert.FromBase64String(authHeader.Parameter ?? string.Empty);
        var credentials = Encoding.UTF8.GetString(base64).Split(':');        

        var user = "admin";
        if (user == null)
            return Task.FromResult(AuthenticateResult.Fail("Invalid Authorization Header"));

        if (!user.Equals(credentials[1], StringComparison.Ordinal))
            return Task.FromResult(AuthenticateResult.Fail("Invalid Authorization Header"));

        var claims = new[] {
            new Claim(ClaimTypes.Name, user),
            new Claim(ClaimTypes.NameIdentifier, user),
            new Claim(ClaimTypes.Role, "Admin")
        };
      
        var identity = new ClaimsIdentity(claims, SchemeName);
        var claimsPrincipal = new ClaimsPrincipal(identity);
        return Task.FromResult(AuthenticateResult.Success(new AuthenticationTicket(claimsPrincipal, Scheme.Name)));
    }
}