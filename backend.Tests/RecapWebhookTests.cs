using System.Text.Json;
using TeamleadsBackend.Data;
using TeamleadsBackend.Recaps;
using TeamleadsBackend.Tests.Support;
using Xunit;

namespace TeamleadsBackend.Tests;

// `/itogi`, `/itogi off`, `/itogi on` – driven by a real update over HTTP, asserted on the
// port. Private chats only: the reply carries a personal link, and in a group anyone could
// tap it.
public class RecapWebhookTests
{
    private const long Dm = 424242;
    private const long Community = -1001234567890;
    private static Task<WebhookHost> StartAsync(TestHost? host = null) =>
        WebhookHost.StartAsync(host ?? new TestHost(), "[]", [("RECAP_SITE_URL", "https://2026.teamleads.kz")]);

    private static string Message(string text, long chatId = Dm, string chatType = "private", long fromId = Dm) =>
        JsonSerializer.Serialize(new
        {
            message = new
            {
                message_id = 100,
                chat = new { id = chatId, type = chatType },
                from = new { id = fromId, first_name = "Айгуль" },
                text,
            },
        });

    [Fact]
    public async Task Itogi_sends_a_mini_app_button_and_a_random_browser_link()
    {
        await using var web = await StartAsync();

        Assert.Equal(200, await web.PostAsync(Message("/itogi")));

        var call = Assert.Single(web.Host.Chat.Calls);
        Assert.Equal("sendMessage", call.Method);
        Assert.Equal(Dm, call.ChatId);
        Assert.Contains("языковая модель", call.Text);
        Assert.Contains("/itogi off", call.Text);
        Assert.DoesNotContain("\u2014", call.Text);   // house style: en-dashes only

        var rows = call.Markup!.Value.GetProperty("inline_keyboard");
        var app = rows[0][0];
        Assert.Equal("Открыть мой 2026", app.GetProperty("text").GetString());
        Assert.Equal("https://2026.teamleads.kz/me/", app.GetProperty("web_app").GetProperty("url").GetString());

        var browser = rows[1][0];
        Assert.Equal("Открыть в браузере", browser.GetProperty("text").GetString());
        var url = browser.GetProperty("url").GetString()!;
        Assert.StartsWith("https://2026.teamleads.kz/me/#t=", url);

        // The token is random, carries no user id, and is stored only as a hash that maps
        // to the sender.
        var token = url[(url.IndexOf("#t=", StringComparison.Ordinal) + 3)..];
        Assert.True(RecapAuth.IsLinkTokenShape(token));
        Assert.DoesNotContain(Dm.ToString(), url);
        var stored = Assert.Single(web.Host.NewDbContext().RecapLinkTokens);
        Assert.Equal(RecapAuth.HashLinkToken(token), stored.TokenHash);
        Assert.Equal(Dm, stored.UserTgId);
    }

    [Fact]
    public async Task Each_itogi_hands_out_a_new_token()
    {
        await using var web = await StartAsync();

        await web.PostAsync(Message("/itogi"));
        await web.PostAsync(Message("/itogi"));

        var urls = web.Host.Chat.Calls
            .Select(c => c.Markup!.Value.GetProperty("inline_keyboard")[1][0].GetProperty("url").GetString())
            .ToList();
        Assert.Equal(2, urls.Distinct().Count());
        Assert.Equal(2, web.Host.NewDbContext().RecapLinkTokens.Count());
    }

    // The site's buttons are t.me/<bot>?start=itogi deep links: they must open the recap,
    // not the help text.
    [Fact]
    public async Task The_start_itogi_deep_link_answers_like_itogi()
    {
        await using var web = await StartAsync();

        Assert.Equal(200, await web.PostAsync(Message("/start itogi")));

        var call = Assert.Single(web.Host.Chat.Calls);
        Assert.Equal(Dm, call.ChatId);
        Assert.DoesNotContain("Я Падаван", call.Text);
        var app = call.Markup!.Value.GetProperty("inline_keyboard")[0][0];
        Assert.Equal("https://2026.teamleads.kz/me/", app.GetProperty("web_app").GetProperty("url").GetString());
    }

    [Theory]
    [InlineData("/itogi")]
    [InlineData("/itogi off")]
    [InlineData("/itogi on")]
    [InlineData("/itogi@temlead_helper_bot")]
    public async Task In_a_group_itogi_only_points_to_the_private_chat(string command)
    {
        var host = new TestHost();
        await using var web = await StartAsync(host);

        Assert.Equal(200, await web.PostAsync(Message(command, chatId: Community, chatType: "supergroup")));

        // One answer in the group, under the asker's message: a deep link into the private
        // chat, never the personal browser link; and /itogi off does not run from a group.
        var sent = Assert.Single(web.Host.Chat.Calls);
        Assert.Equal("sendMessage", sent.Method);
        Assert.Equal(Community, sent.ChatId);
        Assert.NotNull(sent.ReplyToMessageId);
        var markup = sent.Markup!.Value.GetRawText();
        Assert.Contains("https://t.me/temlead_helper_bot?start=itogi", markup);
        Assert.DoesNotContain("#t=", markup);
        Assert.DoesNotContain("web_app", markup);
        Assert.Empty(web.Host.NewDbContext().RecapOptOuts);
        Assert.Empty(web.Host.NewDbContext().RecapLinkTokens);
    }

    [Fact]
    public async Task In_a_group_other_commands_stay_silent()
    {
        var host = new TestHost();
        await using var web = await StartAsync(host);

        Assert.Equal(200, await web.PostAsync(Message("/status", chatId: Community, chatType: "supergroup")));

        Assert.Empty(web.Host.Chat.Calls);
    }

    [Fact]
    public async Task Itogi_off_records_the_opt_out_and_deletes_the_recap()
    {
        var host = new TestHost();
        host.Db.Recaps.Add(new Recap
        {
            Year = 2026, UserTgId = Dm, ShareId = "AAAAAAAAAA", Payload = "{}",
            Cards = [new RecapCard { Id = "AAAAAAAAAAAA", Type = "voice" }],
        });
        host.Db.Recaps.Add(new Recap
        {
            Year = 2026, UserTgId = 1, ShareId = "BBBBBBBBBB", Payload = "{}",
            Cards = [new RecapCard { Id = "BBBBBBBBBBBB", Type = "voice" }],
        });
        await host.Db.SaveChangesAsync();
        await using var web = await StartAsync(host);
        await web.PostAsync(Message("/itogi"));                 // a browser link to revoke
        web.Host.Chat.Calls.Clear();

        await web.PostAsync(Message("/itogi off"));

        var db = web.Host.NewDbContext();
        Assert.Equal(Dm, Assert.Single(db.RecapOptOuts).UserTgId);
        Assert.Equal(1, Assert.Single(db.Recaps).UserTgId);   // someone else's recap is untouched
        Assert.Equal("BBBBBBBBBBBB", Assert.Single(db.RecapCards).Id);
        Assert.Empty(db.RecapLinkTokens);

        var call = Assert.Single(web.Host.Chat.Calls);
        Assert.Equal(Dm, call.ChatId);
        Assert.Contains("удалены", call.Text);
        Assert.Contains("/itogi on", call.Text);
        Assert.Null(call.ReplyMarkupJson);
    }

    [Fact]
    public async Task Itogi_off_twice_is_one_opt_out()
    {
        await using var web = await StartAsync();

        await web.PostAsync(Message("/itogi off"));
        await web.PostAsync(Message("/itogi off"));

        Assert.Single(web.Host.NewDbContext().RecapOptOuts);
        Assert.Equal(2, web.Host.Chat.Calls.Count);
    }

    [Fact]
    public async Task Itogi_on_withdraws_the_opt_out_and_promises_the_next_recompute()
    {
        var host = new TestHost();
        host.Db.RecapOptOuts.Add(new RecapOptOut { UserTgId = Dm, CreatedAt = DateTimeOffset.UtcNow });
        await host.Db.SaveChangesAsync();
        await using var web = await StartAsync(host);

        await web.PostAsync(Message("/itogi on"));

        Assert.Empty(web.Host.NewDbContext().RecapOptOuts);
        var call = Assert.Single(web.Host.Chat.Calls);
        Assert.Contains("следующим пересчетом", call.Text);
    }

    [Fact]
    public async Task The_help_text_mentions_itogi()
    {
        await using var web = await StartAsync();

        await web.PostAsync(Message("/start"));

        Assert.Contains("/itogi", Assert.Single(web.Host.Chat.Calls).Text);
    }
}
