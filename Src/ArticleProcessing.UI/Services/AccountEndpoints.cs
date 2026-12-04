using System.Net.Http.Json;
using System.Security.Claims;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;

namespace ArticleProcessing.UI.Services;

internal static class AccountEndpoints
{
    public static void MapAccountEndpoints(this WebApplication app)
    {
        app.MapPost("/session/login", (HttpContext context, IAntiforgery antiforgery, IHttpClientFactory clients) =>
            SignInAsync(context, antiforgery, clients, register: false));
        app.MapPost("/session/register", (HttpContext context, IAntiforgery antiforgery, IHttpClientFactory clients) =>
            SignInAsync(context, antiforgery, clients, register: true));
        app.MapPost("/session/logout", async (HttpContext context, IAntiforgery antiforgery) =>
        {
            if (!await antiforgery.IsRequestValidAsync(context)) return Results.BadRequest();
            await context.SignOutAsync();
            return Results.LocalRedirect("/login");
        }).RequireAuthorization();
    }

    private static async Task<IResult> SignInAsync(HttpContext context, IAntiforgery antiforgery,
        IHttpClientFactory clients, bool register)
    {
        if (!context.Request.HasFormContentType || !await antiforgery.IsRequestValidAsync(context))
        {
            return Results.BadRequest();
        }

        var token = context.RequestAborted;
        var form = await context.Request.ReadFormAsync(token);
        var credentials = new { Email = form["email"].ToString().Trim(), Password = form["password"].ToString() };
        var errorPath = register ? "/register?error=account" : "/login?error=account";
        if (string.IsNullOrWhiteSpace(credentials.Email) || string.IsNullOrWhiteSpace(credentials.Password))
        {
            return Results.LocalRedirect(errorPath);
        }

        using var client = clients.CreateClient("ArticleApi");
        try
        {
            if (register)
            {
                using var registration = await client.PostAsJsonAsync("/account/register", credentials, token);
                if (!registration.IsSuccessStatusCode) return Results.LocalRedirect(errorPath);
            }

            using var login = await client.PostAsJsonAsync("/account/login", credentials, token);
            if (!login.IsSuccessStatusCode) return Results.LocalRedirect(errorPath);

            var session = await login.Content.ReadFromJsonAsync<ApiSession>(token);
            if (session is null || string.IsNullOrEmpty(session.AccessToken) || session.ExpiresIn <= 0)
            {
                return Results.LocalRedirect(errorPath);
            }

            var identity = new ClaimsIdentity([
                new Claim(ClaimTypes.Name, credentials.Email),
                new Claim(ArticleApiSession.TokenClaim, session.AccessToken)
            ], CookieAuthenticationDefaults.AuthenticationScheme);
            await context.SignInAsync(new ClaimsPrincipal(identity), new AuthenticationProperties
            {
                ExpiresUtc = DateTimeOffset.UtcNow.AddSeconds(session.ExpiresIn),
                AllowRefresh = false
            });
            return Results.LocalRedirect("/");
        }
        catch (Exception exception) when (exception is HttpRequestException or TaskCanceledException or System.Text.Json.JsonException)
        {
            return Results.LocalRedirect(register ? "/register?error=unavailable" : "/login?error=unavailable");
        }
    }

    private sealed record ApiSession(string AccessToken, long ExpiresIn);
}