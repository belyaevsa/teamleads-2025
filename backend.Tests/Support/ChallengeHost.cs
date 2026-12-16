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
using TeamleadsBackend.Challenges;
using TeamleadsBackend.Endpoints;

namespace TeamleadsBackend.Tests.Support;

// The challenge endpoints over a real socket, like RecapHost: the admin key filter, the snake_case body
// a pack's verify script sends and the status codes it reads are the behaviour under test.
public sealed class ChallengeHost : IAsyncDisposable
{
    public const string AdminKey = "test-admin-key";

    private readonly WebApplication _app;

    public TestHost Host { get; }
    public HttpClient Client { get; }

    private ChallengeHost(TestHost host, WebApplication app, HttpClient client)
    {
        Host = host;
        _app = app;
        Client = client;
    }

    public static async Task<ChallengeHost> StartAsync(TestHost? host = null)
    {
        host ??= new TestHost();
        var builder = WebApplication.CreateSlimBuilder(new WebApplicationOptions { ContentRootPath = AppContext.BaseDirectory });
        builder.Logging.ClearProviders();
        builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?> { ["ADMIN_API_KEY"] = AdminKey });
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Services.AddScoped(_ => host.NewDbContext());
        builder.Services.AddSingleton(ChallengeOptions.FromConfiguration(builder.Configuration));
        builder.Services.AddScoped<ChallengeService>();
        builder.Services.AddProblemDetails();
        builder.Services.AddRateLimiter(o => o.AddPolicy(Policies.ChallengeSubmit, _ => RateLimitPartition.GetNoLimiter("test")));

        var app = builder.Build();
        app.UseRateLimiter();
        app.MapGroup("/api").MapChallenges();
        await app.StartAsync();
        var address = app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.First();
        return new ChallengeHost(host, app, new HttpClient { BaseAddress = new Uri(address) });
    }

    public Task<HttpResponseMessage> UploadAsync(object body, string? apiKey = AdminKey)
    {
        var request = new HttpRequestMessage(HttpMethod.Put, "/api/admin/challenges/patch-01") { Content = JsonContent.Create(body) };
        if (apiKey is not null) request.Headers.Add("X-Api-Key", apiKey);
        return Client.SendAsync(request);
    }

    public Task<HttpResponseMessage> SubmitAsync(object body, string? token)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, "/api/challenge/patch-01/submit") { Content = JsonContent.Create(body) };
        if (token is not null) request.Headers.Add("Authorization", $"Bearer {token}");
        return Client.SendAsync(request);
    }

    public async Task<T> WithServiceAsync<T>(Func<ChallengeService, Task<T>> action)
    {
        await using var scope = _app.Services.CreateAsyncScope();
        return await action(scope.ServiceProvider.GetRequiredService<ChallengeService>());
    }

    public async ValueTask DisposeAsync()
    {
        Client.Dispose();
        await _app.StopAsync();
        await _app.DisposeAsync();
    }
}
