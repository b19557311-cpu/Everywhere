using Everywhere.Server.Security;
using Microsoft.AspNetCore.Http;

namespace Everywhere.Server.Tests;

public sealed class ApiTokenAuthenticationTests
{
    [Test]
    public void TryGetToken_WhenBearerHeaderPresent_ReturnsToken()
    {
        var context = new DefaultHttpContext();
        context.Request.Headers.Authorization = "Bearer secret-token";

        var success = ApiTokenAuthenticationHandler.TryGetToken(context.Request, out var token);

        Assert.That(success, Is.True);
        Assert.That(token, Is.EqualTo("secret-token"));
    }

    [Test]
    public void TryGetToken_WhenCustomHeaderPresent_ReturnsToken()
    {
        var context = new DefaultHttpContext();
        context.Request.Headers["X-Everywhere-Token"] = "header-token";

        var success = ApiTokenAuthenticationHandler.TryGetToken(context.Request, out var token);

        Assert.That(success, Is.True);
        Assert.That(token, Is.EqualTo("header-token"));
    }

    [Test]
    public void TryGetToken_WhenMissing_ReturnsFalse()
    {
        var context = new DefaultHttpContext();

        var success = ApiTokenAuthenticationHandler.TryGetToken(context.Request, out _);

        Assert.That(success, Is.False);
    }
}