using System.Security.Claims;
using System.Text.Encodings.Web;
using Microsoft.AspNetCore.Authentication;
using Microsoft.Extensions.Options;

namespace Everywhere.Server.Security;

/// <summary>
/// Validates a static API token from the Authorization header or X-Everywhere-Token.
/// </summary>
public sealed class ApiTokenAuthenticationHandler : AuthenticationHandler<AuthenticationSchemeOptions>
{
    public const string SchemeName = "EverywhereApiToken";

    private readonly string _expectedToken;

    public ApiTokenAuthenticationHandler(
        IOptionsMonitor<AuthenticationSchemeOptions> options,
        ILoggerFactory logger,
        UrlEncoder encoder,
        ApiTokenOptions tokenOptions
    ) : base(options, logger, encoder)
    {
        _expectedToken = tokenOptions.Token ?? string.Empty;
    }

    protected override Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        if (string.IsNullOrEmpty(_expectedToken))
        {
            return Task.FromResult(AuthenticateResult.Fail("Server API token is not configured."));
        }

        if (!TryGetToken(Request, out var token))
        {
            return Task.FromResult(AuthenticateResult.Fail("Missing API token."));
        }

        if (!string.Equals(token, _expectedToken, StringComparison.Ordinal))
        {
            return Task.FromResult(AuthenticateResult.Fail("Invalid API token."));
        }

        var identity = new ClaimsIdentity(SchemeName);
        identity.AddClaim(new Claim(ClaimTypes.Name, "server-client"));
        var principal = new ClaimsPrincipal(identity);
        var ticket = new AuthenticationTicket(principal, SchemeName);
        return Task.FromResult(AuthenticateResult.Success(ticket));
    }

    internal static bool TryGetToken(HttpRequest request, out string token)
    {
        token = string.Empty;
        if (request.Headers.TryGetValue("Authorization", out var auth))
        {
            var value = auth.ToString();
            const string prefix = "Bearer ";
            if (value.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
            {
                token = value[prefix.Length..].Trim();
                return token.Length > 0;
            }
        }

        if (request.Headers.TryGetValue("X-Everywhere-Token", out var headerToken))
        {
            token = headerToken.ToString();
            return token.Length > 0;
        }

        return false;
    }
}

public sealed class ApiTokenOptions
{
    public string? Token { get; set; }
}