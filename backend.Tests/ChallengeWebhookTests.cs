using System.Text.Json;
using System.Text.Json.Nodes;
using TeamleadsBackend.Data;
using TeamleadsBackend.Tests.Support;
using Xunit;

namespace TeamleadsBackend.Tests;

// `/challenge` in Padavan: a personal pack and token in private chat, a button in a group.
public class ChallengeWebhookTests
{
    private const long Dm = 424242;
    private const long Community = -1001234567890;

    private static Task<WebhookHost> StartAsync(TestHost host) => WebhookHost.StartAsync(host, "[]");

    private static string Message(string text, long chatId = Dm, string chatType = "private") =>
        JsonSerializer.Serialize(new
        {
            message = new { message_id = 100, chat = new { id = chatId, type = chatType }, from = new { id = Dm, first_name = "Айгуль" }, text },
        });

    private static async Task OpenAsync(TestHost host, string mode = "practice")
    {
        await using var db = host.NewDbContext();
        db.Challenges.Add(new Challenge
        {
            Slug = "patch-01", Mode = mode, UpdatedAt = DateTimeOffset.UtcNow,
            Keys = """{"variants": {"abc123": {"flavor": "agents", "defects": ["D1"], "lines": {}}}}""",
        });
        await db.SaveChangesAsync();
    }

    [Fact]
    public async Task Without_a_language_it_asks_for_one()
    {
        var host = new TestHost();
        await using var web = await StartAsync(host);

        Assert.Equal(200, await web.PostAsync(Message("/challenge")));

        var call = Assert.Single(web.Host.Chat.Calls);
        Assert.Contains("/challenge py", call.Text);
        Assert.Contains("/challenge ts", call.Text);
        Assert.Empty(host.NewDbContext().ChallengeAssignments);
    }

    [Fact]
    public async Task It_hands_out_the_pack_and_a_token()
    {
        var host = new TestHost();
        await OpenAsync(host);
        await using var web = await StartAsync(host);

        Assert.Equal(200, await web.PostAsync(Message("/challenge ts")));

        var call = Assert.Single(web.Host.Chat.Calls);
        Assert.Contains("https://teamleads.kz/challenges/patch-01-typescript-abc123.tar.gz", call.Text);
        Assert.Contains("node verify.mjs --submit", call.Text);
        Assert.Contains("тренировочный", call.Text);
        Assert.Equal("https://teamleads.kz/challenges/patch-01-typescript-abc123.tar.gz",
            call.Markup!.Value.GetProperty("inline_keyboard")[0][0].GetProperty("url").GetString());
        // HTML: the token is one tap to copy, file names are code, not autolinked "sites"
        var sent = Assert.Single(web.Host.Chat.Sent);
        Assert.Equal("HTML", sent.ParseMode);
        Assert.Matches(@"<code>[A-Za-z0-9_-]{43}</code>", sent.Text);
        Assert.Contains("<code>CHALLENGE.md</code>", sent.Text);
        Assert.Contains("<code>node verify.mjs --submit</code>", sent.Text);
        var assignment = Assert.Single(host.NewDbContext().ChallengeAssignments);
        Assert.Equal(("typescript", "abc123", Dm), (assignment.Lang, assignment.Variant, assignment.UserTgId));
        Assert.DoesNotContain(assignment.TokenHash, call.Text);   // the message carries the token, the table only its hash
    }

    [Fact]
    public async Task Without_an_open_challenge_it_says_so()
    {
        var host = new TestHost();
        await using var web = await StartAsync(host);

        Assert.Equal(200, await web.PostAsync(Message("/challenge py")));

        Assert.Contains("открытого челленджа нет", Assert.Single(web.Host.Chat.Calls).Text);
    }

    [Fact]
    public async Task In_a_group_it_only_points_to_the_private_chat()
    {
        var host = new TestHost();
        await OpenAsync(host);
        await using var web = await StartAsync(host);

        Assert.Equal(200, await web.PostAsync(Message("/challenge ts", Community, "supergroup")));

        var call = Assert.Single(web.Host.Chat.Calls);
        Assert.Equal(Community, call.ChatId);
        Assert.Contains("https://t.me/temlead_helper_bot?start=challenge", call.Markup!.Value.GetRawText());
        Assert.DoesNotContain("tar.gz", call.Text + call.Markup!.Value.GetRawText());
        Assert.Empty(host.NewDbContext().ChallengeAssignments);
    }

    [Fact]
    public async Task Name_sets_and_clears_how_a_member_appears_in_results()
    {
        var host = new TestHost();
        await using var web = await StartAsync(host);

        await web.PostAsync(Message("/challenge name Айгуль С."));
        Assert.Equal("Айгуль С.", host.NewDbContext().ChallengeProfiles.Single().DisplayName);
        Assert.Contains("«Айгуль С.»", web.Host.Chat.Calls.Last().Text);

        await web.PostAsync(Message("/challenge name off"));
        Assert.Null(host.NewDbContext().ChallengeProfiles.Single().DisplayName);
        Assert.Contains("анонимны", web.Host.Chat.Calls.Last().Text);
    }

    [Fact]
    public async Task Me_shows_own_packs_and_whether_the_member_is_named()
    {
        var host = new TestHost();
        await OpenAsync(host);
        await using var web = await StartAsync(host);

        await web.PostAsync(Message("/challenge me"));
        Assert.Contains("пока нет пакета", web.Host.Chat.Calls.Last().Text);

        await web.PostAsync(Message("/challenge py"));
        await web.PostAsync(Message("/challenge me"));
        var text = web.Host.Chat.Calls.Last().Text;
        Assert.Contains("python, вариант abc123: отправок – 0", text);
        Assert.Contains("анонимны", text);
    }

    [Fact]
    public async Task The_start_challenge_deep_link_asks_for_a_language()
    {
        var host = new TestHost();
        await using var web = await StartAsync(host);

        Assert.Equal(200, await web.PostAsync(Message("/start challenge")));

        Assert.Contains("/challenge py", Assert.Single(web.Host.Chat.Calls).Text);
    }
}
