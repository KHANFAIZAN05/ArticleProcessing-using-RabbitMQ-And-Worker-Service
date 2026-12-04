using System.Net.Http.Headers;
using Microsoft.AspNetCore.Components.Authorization;

namespace ArticleProcessing.UI.Services;

public sealed class ArticleApiSession(IHttpClientFactory clients, AuthenticationStateProvider authentication)
{
    internal const string TokenClaim = "article_api_access";

    public async Task<HttpClient> CreateClientAsync()
    {
        var user = (await authentication.GetAuthenticationStateAsync()).User;
        var token = user.FindFirst(TokenClaim)?.Value;
        var client = clients.CreateClient("ArticleApi");
        if (!string.IsNullOrEmpty(token))
        {
            client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        }
        return client;
    }
}