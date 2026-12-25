using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using TeamleadsBackend.Access;
using TeamleadsBackend.Data;
using TeamleadsBackend.Endpoints;
using TeamleadsBackend.Telegram;
using TeamleadsBackend.Tests.Support;
using Xunit;

namespace TeamleadsBackend.Tests;

// Paywalled meetup reports: who may ask, what the admin sees, the one-time link, the
// session cookie, and that no report byte leaves without a live session.
public class AccessTests
{
    private const long Admin = -100777;
    private const long Community = -1001234567890;
    private const long Member = 999;

    private const string IsMember = """{"status":"member","user":{"id":999}}""";
    private const string HasLeft = """{"status":"left","user":{"id":999}}""";

    private static async Task<TestHost> HostAsync()
    {
        var host = new TestHost();
        await host.SetSettingAsync("tg.admin_chat_id", Admin.ToString());
        await host.SetSettingAsync("tg.community_chat_id", Community.ToString());
        return host;
    }

    // ── request ─────────────────────────────────────────────────────────────

    [Fact]
    public async Task A_non_member_is_refused_before_any_admin_card()
    {
        using var host = await HostAsync();
        host.Api.RespondsOk(rawResult: HasLeft);

        var outcome = await host.Access().RequestAsync(Member, "Айгуль", default);

        Assert.Equal(AccessService.RequestOutcome.NotMember, outcome);
        var check = host.Api.Calls.Single(c => c.Method == "getChatMember");
        Assert.Equal(Community, check.Long("chat_id"));
        Assert.Equal(Member, check.Long("user_id"));
        Assert.Empty(host.NewDbContext().AccessRequests);
        Assert.Empty(host.NewDbContext().Outbox);
    }

    [Fact]
    public async Task A_failed_membership_check_creates_nothing()
    {
        using var host = await HostAsync();
        host.Api.RespondsError("Bad Request: chat not found");

        Assert.Equal(AccessService.RequestOutcome.CheckFailed, await host.Access().RequestAsync(Member, "Айгуль", default));
        Assert.Empty(host.NewDbContext().AccessRequests);
    }

    [Fact]
    public async Task A_member_gets_one_pending_request_and_one_admin_card()
    {
        using var host = await HostAsync();
        host.Api.RespondsOk(rawResult: IsMember).RespondsOk(rawResult: IsMember);
        var access = host.Access();

        Assert.Equal(AccessService.RequestOutcome.Created, await access.RequestAsync(Member, "Айгуль Н @aigul", default));
        Assert.Equal(AccessService.RequestOutcome.AlreadyPending, await access.RequestAsync(Member, "Айгуль Н @aigul", default));

        var row = Assert.Single(host.NewDbContext().AccessRequests);
        Assert.Equal("pending", row.Status);
        var card = Assert.Single(host.NewDbContext().Outbox);
        Assert.Equal("tg.admin_chat_id", card.ChatSetting);
        Assert.Contains("Айгуль Н @aigul", card.Text);
        Assert.Contains($"access:ok:{row.PublicId}", card.ReplyMarkupJson);
        Assert.Contains($"access:no:{row.PublicId}", card.ReplyMarkupJson);
    }

    [Fact]
    public async Task Nothing_is_accepted_while_the_chats_are_not_configured()
    {
        using var host = new TestHost();
        Assert.Equal(AccessService.RequestOutcome.NotConfigured, await host.Access().RequestAsync(Member, "Айгуль", default));
        Assert.Empty(host.Api.Calls);
    }

    // ── approval ────────────────────────────────────────────────────────────

    private static async Task<(TestHost Host, AccessRequest Row)> PendingAsync()
    {
        var host = await HostAsync();
        host.Api.RespondsOk(rawResult: IsMember);
        await host.Access().RequestAsync(Member, "Айгуль", default);
        return (host, host.Db.AccessRequests.Single());
    }

    private static string TokenFrom(ChatMessage dm)
    {
        using var markup = JsonDocument.Parse(dm.ReplyMarkupJson!);
        var url = markup.RootElement.GetProperty("inline_keyboard")[0][0].GetProperty("url").GetString()!;
        Assert.StartsWith("https://teamleads.kz/access/#t=", url);
        return url["https://teamleads.kz/access/#t=".Length..];
    }

    [Fact]
    public async Task Approval_sends_the_member_a_one_time_link_and_stores_only_its_hash()
    {
        var (host, row) = await PendingAsync();
        using var _ = host;

        var answer = await host.Access().ApproveAsync(row, byTgId: 555, default);

        Assert.Equal("Ссылка отправлена.", answer);
        var dm = host.Chat.Sent.Single(m => m.ChatId == Member);
        var token = TokenFrom(dm);
        Assert.True(AccessService.IsTokenShape(token));

        var db = host.NewDbContext();
        var stored = Assert.Single(db.AccessLinkTokens);
        Assert.Equal(AccessService.Hash(token), stored.TokenHash);
        Assert.Equal("approved", db.AccessRequests.Single().Status);
        // The link never sits in the outbox, whose rows keep the message text.
        Assert.DoesNotContain(db.Outbox, m => m.Text.Contains(token) || (m.ReplyMarkupJson ?? "").Contains(token));

        // A second tap changes nothing and sends nothing.
        var again = await host.Access().ApproveAsync(host.Db.AccessRequests.Single(), 555, default);
        Assert.Equal("Уже одобрено.", again);
        Assert.Single(host.Chat.Sent, m => m.ChatId == Member);
    }

    [Fact]
    public async Task An_undeliverable_link_leaves_the_request_pending_and_no_token_behind()
    {
        var (host, row) = await PendingAsync();
        using var _ = host;
        host.Chat.Fails("Forbidden: bot was blocked by the user");

        var answer = await host.Access().ApproveAsync(row, 555, default);

        Assert.StartsWith("Не отправилось", answer);
        var db = host.NewDbContext();
        Assert.Equal("pending", db.AccessRequests.Single().Status);
        Assert.Empty(db.AccessLinkTokens);
    }

    [Fact]
    public async Task Rejection_tells_the_member_and_issues_nothing()
    {
        var (host, row) = await PendingAsync();
        using var _ = host;

        Assert.Equal("Отклонено.", await host.Access().RejectAsync(row, 555, default));

        var db = host.NewDbContext();
        Assert.Equal("rejected", db.AccessRequests.Single().Status);
        Assert.Empty(db.AccessLinkTokens);
        Assert.Contains(db.Outbox, m => m.Kind == "access_rejected" && m.ChatId == Member);
    }

    // ── redeem ──────────────────────────────────────────────────────────────

    private static async Task<(TestHost Host, string Token)> ApprovedAsync()
    {
        var (host, row) = await PendingAsync();
        await host.Access().ApproveAsync(row, 555, default);
        return (host, TokenFrom(host.Chat.Sent.Single(m => m.ChatId == Member)));
    }

    [Fact]
    public async Task A_link_opens_a_two_day_session_exactly_once()
    {
        var (host, token) = await ApprovedAsync();
        using var _ = host;

        var first = await host.Access().RedeemAsync(token, default);
        Assert.NotNull(first);
        var (session, expires) = first.Value;
        Assert.InRange(expires - DateTimeOffset.UtcNow, TimeSpan.FromHours(47), TimeSpan.FromHours(48.1));
        Assert.NotNull(await host.Access().SessionExpiryAsync(session, default));

        Assert.Null(await host.Access().RedeemAsync(token, default));
        var db = host.NewDbContext();
        Assert.Empty(db.AccessLinkTokens);
        Assert.Equal(AccessService.Hash(session), Assert.Single(db.AccessSessions).TokenHash);
    }

    [Fact]
    public async Task An_expired_link_opens_nothing()
    {
        var (host, token) = await ApprovedAsync();
        using var _ = host;
        var link = host.Db.AccessLinkTokens.Single();
        link.ExpiresAt = DateTimeOffset.UtcNow.AddMinutes(-1);
        await host.Db.SaveChangesAsync();

        Assert.Null(await host.Access().RedeemAsync(token, default));
        Assert.Empty(host.NewDbContext().AccessSessions);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("short")]
    [InlineData("not a token at all, but exactly forty-three")]
    public async Task Anything_that_is_not_a_token_opens_nothing(string? token)
    {
        using var host = await HostAsync();
        Assert.Null(await host.Access().RedeemAsync(token, default));
        Assert.Null(await host.Access().SessionExpiryAsync(token, default));
    }

    [Fact]
    public async Task An_expired_session_is_no_session()
    {
        var (host, token) = await ApprovedAsync();
        using var _ = host;
        var (session, _) = (await host.Access().RedeemAsync(token, default))!.Value;

        var row = host.Db.AccessSessions.Single();
        row.ExpiresAt = DateTimeOffset.UtcNow.AddSeconds(-1);
        await host.Db.SaveChangesAsync();

        Assert.Null(await host.Access().SessionExpiryAsync(session, default));
    }

    // ── the webhook ─────────────────────────────────────────────────────────

    private static readonly JsonSerializerOptions Json =
        new() { DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull };

    private static string Message(string text, long chatId, string chatType) => JsonSerializer.Serialize(new
    {
        message = new
        {
            message_id = 100,
            chat = new { id = chatId, type = chatType },
            from = new { id = Member, first_name = "Айгуль", last_name = "Н", username = "aigul" },
            text,
        },
    }, Json);

    private static string Callback(string data, long chatId) => JsonSerializer.Serialize(new
    {
        callback_query = new
        {
            id = "cb1",
            from = new { id = 555L, first_name = "Админ" },
            data,
            message = new { message_id = 4242, chat = new { id = chatId, type = "supergroup" }, text = "card" },
        },
    }, Json);

    [Theory]
    [InlineData("/access")]
    [InlineData("/start access")]
    public async Task Access_in_a_dm_files_a_request(string command)
    {
        using var host = await HostAsync();
        host.Api.RespondsOk(rawResult: IsMember);
        await using var web = await WebhookHost.StartAsync(host);

        Assert.Equal(200, await web.PostAsync(Message(command, Member, "private")));

        var row = Assert.Single(host.NewDbContext().AccessRequests);
        Assert.Equal("Айгуль Н @aigul", row.DisplayName);
        Assert.Contains("Запрос отправлен админам", host.Chat.Sent.Single(m => m.ChatId == Member).Text);
    }

    [Fact]
    public async Task Access_in_a_group_points_to_the_dm_and_files_nothing()
    {
        using var host = await HostAsync();
        await using var web = await WebhookHost.StartAsync(host);

        Assert.Equal(200, await web.PostAsync(Message("/access", Community, "supergroup")));

        Assert.Empty(host.NewDbContext().AccessRequests);
        var reply = host.Chat.Sent.Single();
        Assert.Equal(Community, reply.ChatId);
        Assert.Contains("start=access", reply.ReplyMarkupJson);
        Assert.DoesNotContain(host.Api.Calls, c => c.Method == "getChatMember");
    }

    [Fact]
    public async Task Approve_works_from_the_admin_chat_only()
    {
        var (host, row) = await PendingAsync();
        using var _ = host;
        await using var web = await WebhookHost.StartAsync(host);

        Assert.Equal(200, await web.PostAsync(Callback($"access:ok:{row.PublicId}", chatId: Community)));
        Assert.Equal("pending", host.NewDbContext().AccessRequests.Single().Status);
        Assert.DoesNotContain(host.Chat.Sent, m => m.ChatId == Member);

        Assert.Equal(200, await web.PostAsync(Callback($"access:ok:{row.PublicId}", chatId: Admin)));
        Assert.Equal("approved", host.NewDbContext().AccessRequests.Single().Status);
        Assert.Single(host.Chat.Sent, m => m.ChatId == Member);
    }

    // ── the HTTP side ───────────────────────────────────────────────────────

    private const string AdminKey = "test-admin-key";

    private sealed class ReportHost : IAsyncDisposable
    {
        private readonly WebApplication _app;
        public HttpClient Client { get; }

        private ReportHost(WebApplication app, HttpClient client) { _app = app; Client = client; }

        public static async Task<ReportHost> StartAsync(TestHost host)
        {
            var builder = WebApplication.CreateSlimBuilder(new WebApplicationOptions { ContentRootPath = AppContext.BaseDirectory });
            builder.Logging.ClearProviders();
            builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?> { ["ADMIN_API_KEY"] = AdminKey });
            builder.WebHost.UseUrls("http://127.0.0.1:0");
            builder.Services.AddScoped(_ => host.NewDbContext());
            builder.Services.AddScoped(_ => host.Access());
            builder.Services.AddProblemDetails();
            builder.Services.AddRateLimiter(o =>
            {
                o.AddPolicy(Policies.ReportRead, _ => RateLimitPartition.GetNoLimiter("test"));
                o.AddPolicy(Policies.AccessRedeem, _ => RateLimitPartition.GetNoLimiter("test"));
            });

            var app = builder.Build();
            app.UseRateLimiter();
            app.MapGroup("/api").MapReports();
            await app.StartAsync();
            var address = app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.First();
            return new ReportHost(app, new HttpClient(new HttpClientHandler { UseCookies = false }) { BaseAddress = new Uri(address) });
        }

        public async ValueTask DisposeAsync()
        {
            Client.Dispose();
            await _app.StopAsync();
            await _app.DisposeAsync();
        }
    }

    private static HttpRequestMessage Get(string path, string? cookie = null)
    {
        var request = new HttpRequestMessage(HttpMethod.Get, path);
        if (cookie is not null) request.Headers.Add("Cookie", $"{ReportEndpoints.CookieName}={cookie}");
        return request;
    }

    private static async Task UploadAsync(HttpClient client, string slug, string json, string? key = AdminKey)
    {
        var request = new HttpRequestMessage(HttpMethod.Put, $"/api/admin/reports/{slug}")
        {
            Content = new StringContent(json, Encoding.UTF8, "application/json"),
        };
        if (key is not null) request.Headers.Add("X-Api-Key", key);
        var response = await client.SendAsync(request);
        Assert.Equal(key == AdminKey ? HttpStatusCode.NoContent : HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task Reports_are_served_only_with_a_live_session_and_never_cached()
    {
        var (host, token) = await ApprovedAsync();
        using var _ = host;
        await using var web = await ReportHost.StartAsync(host);

        await UploadAsync(web.Client, "meetup-2026-12-24", """{"payload":{"topics":[{"title":"Секрет"}]},"transcript":{"duration":1,"segments":[]}}""", key: null);
        await UploadAsync(web.Client, "meetup-2026-12-24", """{"payload":{"topics":[{"title":"Секрет"}]},"transcript":{"duration":1,"segments":[]}}""");

        var anonymous = await web.Client.SendAsync(Get("/api/reports/meetup-2026-12-24"));
        Assert.Equal(HttpStatusCode.Unauthorized, anonymous.StatusCode);
        Assert.DoesNotContain("Секрет", await anonymous.Content.ReadAsStringAsync());

        var redeem = await web.Client.PostAsJsonAsync("/api/access/redeem", new { token });
        Assert.Equal(HttpStatusCode.NoContent, redeem.StatusCode);
        var setCookie = redeem.Headers.GetValues("Set-Cookie").Single();
        Assert.Contains("httponly", setCookie, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("secure", setCookie, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("path=/api/", setCookie, StringComparison.OrdinalIgnoreCase);
        var session = setCookie.Split(';')[0].Split('=', 2)[1];

        var report = await web.Client.SendAsync(Get("/api/reports/meetup-2026-12-24", session));
        Assert.Equal(HttpStatusCode.OK, report.StatusCode);
        Assert.Contains("Секрет", await report.Content.ReadAsStringAsync());
        Assert.Contains("no-store", report.Headers.CacheControl!.ToString());
        Assert.Contains("noindex", report.Headers.GetValues("X-Robots-Tag").Single());

        var transcript = await web.Client.SendAsync(Get("/api/reports/meetup-2026-12-24/transcript", session));
        Assert.Equal(HttpStatusCode.OK, transcript.StatusCode);

        Assert.Equal(HttpStatusCode.NotFound, (await web.Client.SendAsync(Get("/api/reports/meetup-1999-01-01", session))).StatusCode);

        // The same link a second time: refused.
        Assert.Equal(HttpStatusCode.Unauthorized, (await web.Client.PostAsJsonAsync("/api/access/redeem", new { token })).StatusCode);

        var me = await (await web.Client.SendAsync(Get("/api/access/me", session))).Content.ReadFromJsonAsync<JsonElement>();
        Assert.True(me.GetProperty("active").GetBoolean());

        // Logout ends it server-side, not only in the browser.
        var logout = new HttpRequestMessage(HttpMethod.Post, "/api/access/logout");
        logout.Headers.Add("Cookie", $"{ReportEndpoints.CookieName}={session}");
        Assert.Equal(HttpStatusCode.NoContent, (await web.Client.SendAsync(logout)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await web.Client.SendAsync(Get("/api/reports/meetup-2026-12-24", session))).StatusCode);
    }

    [Fact]
    public async Task Files_need_a_session_and_an_allowed_image_type()
    {
        var (host, token) = await ApprovedAsync();
        using var _ = host;
        await using var web = await ReportHost.StartAsync(host);

        var bad = new HttpRequestMessage(HttpMethod.Put, "/api/admin/reports/meetup-2026-11-05/files/x.html")
        {
            Content = new ByteArrayContent("<script>"u8.ToArray()),
        };
        bad.Content.Headers.ContentType = new("text/html");
        bad.Headers.Add("X-Api-Key", AdminKey);
        Assert.Equal(HttpStatusCode.BadRequest, (await web.Client.SendAsync(bad)).StatusCode);

        var put = new HttpRequestMessage(HttpMethod.Put, "/api/admin/reports/meetup-2026-11-05/files/71548-title.jpg")
        {
            Content = new ByteArrayContent([0xFF, 0xD8, 0xFF, 0xD9]),
        };
        put.Content.Headers.ContentType = new("image/jpeg");
        put.Headers.Add("X-Api-Key", AdminKey);
        Assert.Equal(HttpStatusCode.NoContent, (await web.Client.SendAsync(put)).StatusCode);

        Assert.Equal(HttpStatusCode.Unauthorized,
            (await web.Client.SendAsync(Get("/api/reports/meetup-2026-11-05/files/71548-title.jpg"))).StatusCode);

        var (session, _) = (await host.Access().RedeemAsync(token, default))!.Value;
        var file = await web.Client.SendAsync(Get("/api/reports/meetup-2026-11-05/files/71548-title.jpg", session));
        Assert.Equal(HttpStatusCode.OK, file.StatusCode);
        Assert.Equal("image/jpeg", file.Content.Headers.ContentType!.MediaType);
        Assert.Equal(4, (await file.Content.ReadAsByteArrayAsync()).Length);
    }
}
