using System.Net.Http.Json;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using TeamleadsBackend.Endpoints;
using TeamleadsBackend.Recaps;

namespace TeamleadsBackend.Tests.Support;

// The «Итоги» endpoints, served for real over the TestHost's in-memory store – the same
// approach as WebhookHost, for the same reason: the admin key filter, the body binding and
// the JSON a browser actually receives are the behaviour under test, and only a request
// over a socket exercises all three.
//
// The rate limiter is registered with the real policy name and no limit, so the route's
// RequireRateLimiting resolves without the test depending on a per-minute budget.
public sealed class RecapHost : IAsyncDisposable
{
    public const string AdminKey = "test-admin-key";
    public const string SiteUrl = "https://2026.teamleads.kz";

    private readonly WebApplication _app;

    public TestHost Host { get; }
    public HttpClient Client { get; }

    private RecapHost(TestHost host, WebApplication app, HttpClient client)
    {
        Host = host;
        _app = app;
        Client = client;
    }

    public static async Task<RecapHost> StartAsync(TestHost? host = null)
    {
        host ??= new TestHost();
        var builder = WebApplication.CreateSlimBuilder(new WebApplicationOptions
        {
            ContentRootPath = AppContext.BaseDirectory,
        });

        builder.Logging.ClearProviders();
        builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["ADMIN_API_KEY"] = AdminKey,
            ["RECAP_SITE_URL"] = SiteUrl,
        });
        builder.WebHost.UseUrls("http://127.0.0.1:0");

        builder.Services.AddScoped(_ => host.NewDbContext());
        builder.Services.AddSingleton(Options.Create(host.TgOptions));
        builder.Services.AddSingleton(Options.Create(RecapOptions.FromConfiguration(builder.Configuration)));
        builder.Services.AddScoped<RecapService>();
        builder.Services.AddProblemDetails();
        builder.Services.AddRateLimiter(o =>
            o.AddPolicy(Policies.RecapPost, _ => RateLimitPartition.GetNoLimiter("test")));

        var app = builder.Build();
        app.UseRateLimiter();
        app.MapGroup("/api").MapRecaps();
        await app.StartAsync();

        var address = app.Services.GetRequiredService<IServer>()
            .Features.Get<IServerAddressesFeature>()!.Addresses.First();

        return new RecapHost(host, app, new HttpClient { BaseAddress = new Uri(address) });
    }

    public Task<HttpResponseMessage> UploadAsync(int year, string json, string? apiKey = AdminKey)
    {
        var request = new HttpRequestMessage(HttpMethod.Put, $"/api/admin/recaps/{year}")
        {
            Content = new StringContent(json, System.Text.Encoding.UTF8, "application/json"),
        };
        if (apiKey is not null) request.Headers.Add("X-Api-Key", apiKey);
        return Client.SendAsync(request);
    }

    public Task<HttpResponseMessage> PurgeAsync(int year)
    {
        var request = new HttpRequestMessage(HttpMethod.Delete, $"/api/admin/recaps/{year}");
        request.Headers.Add("X-Api-Key", AdminKey);
        return Client.SendAsync(request);
    }

    public Task<HttpResponseMessage> MeAsync(object body) => Client.PostAsJsonAsync("/api/recap/me", body);

    public Task<HttpResponseMessage> ShareAsync(object body) => Client.PutAsJsonAsync("/api/recap/me/share", body);

    public Task<HttpResponseMessage> CardAsync(string cardId) => Client.GetAsync($"/api/recap/card/{cardId}");

    // The store the endpoints use, in its own scope – for what the webhook does in
    // production (issuing a link token, `/itogi off`), without standing up the webhook.
    public async Task<T> WithServiceAsync<T>(Func<RecapService, Task<T>> action)
    {
        await using var scope = _app.Services.CreateAsyncScope();
        return await action(scope.ServiceProvider.GetRequiredService<RecapService>());
    }

    public async ValueTask DisposeAsync()
    {
        Client.Dispose();
        await _app.StopAsync();
        await _app.DisposeAsync();
    }
}
