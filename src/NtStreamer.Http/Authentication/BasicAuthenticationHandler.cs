using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Security.Claims;
using System.Text;
using System.Text.Encodings.Web;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Authentication;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace NtStreamer.Http.Authentication;

internal class BasicAuthenticationHandler : AuthenticationHandler<AuthenticationSchemeOptions>
{
    internal const string SchemeName = "Basic";

    public BasicAuthenticationHandler(
        IOptionsMonitor<AuthenticationSchemeOptions> options,
        ILoggerFactory logger,
        UrlEncoder encoder)
        : base(options, logger, encoder)
    {
    }

    protected override Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        var requestHeader = Request.Headers["Authorization"];
        var authHeader = requestHeader.ToString();

        if (string.IsNullOrEmpty(authHeader) || !authHeader.StartsWith(SchemeName, StringComparison.OrdinalIgnoreCase))
        {
            Response.StatusCode = (int)HttpStatusCode.Unauthorized;
            Response.Headers.Add("WWW-Authenticate", $"Basic realm=\"NtStreamer\"");
            return Task.FromResult(AuthenticateResult.Fail("Invalid Authorization Header"));
        }

        var token = authHeader[(SchemeName.Length + 1)..].Trim();
        var base64 = Convert.FromBase64String(token);
        var credentials = Encoding.UTF8.GetString(base64).Split(':');

        var user = "admin";
        if (user == null)
            return Task.FromResult(AuthenticateResult.Fail("Invalid Authorization Header"));

        if (!user.Equals(credentials[1], StringComparison.Ordinal))
            return Task.FromResult(AuthenticateResult.Fail("Invalid Authorization Header"));

        var claims = new[] { new Claim("name", user), new Claim(ClaimTypes.Role, "Admin") };
        var identity = new ClaimsIdentity(claims, SchemeName);
        var claimsPrincipal = new ClaimsPrincipal(identity);
        return Task.FromResult(AuthenticateResult.Success(new AuthenticationTicket(claimsPrincipal, Scheme.Name)));
    }
}

