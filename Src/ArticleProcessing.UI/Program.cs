using ArticleProcessing.UI.Components;
using ArticleProcessing.UI.Services;
using Microsoft.AspNetCore.Authentication.Cookies;

var builder = WebApplication.CreateBuilder(args);
builder.Services.AddRazorComponents().AddInteractiveServerComponents();
builder.Services.AddAuthentication(CookieAuthenticationDefaults.AuthenticationScheme)
                .AddCookie(options =>
{
    options.LoginPath = "/login";
    options.Cookie.HttpOnly = true;
    options.Cookie.SecurePolicy = builder.Environment.IsDevelopment() ? CookieSecurePolicy.SameAsRequest : CookieSecurePolicy.Always;
    options.SlidingExpiration = false;
});

builder.Services.AddAuthorization();
builder.Services.AddCascadingAuthenticationState();
builder.Services.AddScoped<ArticleApiSession>();
builder.Services.AddScoped<ArticleWorkspace>();
builder.Services.AddScoped<ArticleCatalogClient>();

var api = builder.Configuration.GetRequiredSection("ArticleApi");
var apiUrl = api["BaseUrl"];
var requestTimeout = api.GetValue<int>("RequestTimeoutSeconds");
var trackingTimeout = api.GetValue<int>("SaveTrackingTimeoutSeconds");
var pollInterval = api.GetValue<int>("SavePollIntervalSeconds");

if (!Uri.TryCreate(apiUrl, UriKind.Absolute, out var baseAddress) ||
    (baseAddress.Scheme != Uri.UriSchemeHttp && baseAddress.Scheme != Uri.UriSchemeHttps) ||
    requestTimeout < 1 || trackingTimeout < 1 || pollInterval < 1 || pollInterval > trackingTimeout ||
    trackingTimeout > (uint.MaxValue - 1) / 1000)
{
    throw new InvalidOperationException("Configure an HTTP(S) ArticleApi base URL and valid request and save tracking intervals.");
}

builder.Services.AddSingleton(new SaveTrackingSettings(TimeSpan.FromSeconds(trackingTimeout), TimeSpan.FromSeconds(pollInterval)));
builder.Services.AddHttpClient("ArticleApi", client =>
{
    client.BaseAddress = baseAddress;
    client.Timeout = TimeSpan.FromSeconds(requestTimeout);
});

var catalog = builder.Configuration.GetRequiredSection("ArticleCatalog");
var pageSize = catalog.GetValue<int>("DefaultPageSize");
var pageSizes = catalog.GetSection("PageSizes").Get<int[]>() ?? [];
var maxSearchLength = catalog.GetValue<int>("MaxSearchLength");

if (pageSize < 1 || !pageSizes.Contains(pageSize) || pageSizes.Any(size => size < 1) || maxSearchLength < 1)
{
    throw new InvalidOperationException("Configure valid ArticleCatalog page sizes and a positive MaxSearchLength.");
}
builder.Services.AddSingleton(new ArticleCatalogSettings(pageSize, pageSizes.Distinct().Order().ToArray(), maxSearchLength));

var app = builder.Build();
app.UseAuthentication();
app.UseAuthorization();
app.UseAntiforgery();
app.MapAccountEndpoints();
app.MapStaticAssets();
app.MapRazorComponents<App>().AddInteractiveServerRenderMode();
app.Run();