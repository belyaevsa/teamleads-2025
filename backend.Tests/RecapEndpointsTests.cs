using System.Net;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using TeamleadsBackend.Data;
using TeamleadsBackend.Recaps;
using TeamleadsBackend.Tests.Support;
using Xunit;

namespace TeamleadsBackend.Tests;

// «Итоги» over HTTP: the admin upload, a member's own recap, sharing, and the link preview.
//
// Two promises are asserted again and again on purpose, because they are the ones a
// careless change breaks silently: no telegram id ever leaves in a response, and a shared
// link shows the cards its owner made public and nothing else.
public class RecapEndpointsTests
{
    private const long Aigul = 424242;
    private const long Erzhan = 555;
    private const long Andrii = 123;

    private static string Recaps(string aigulName = "Айгуль", bool withErzhan = true) => JsonSerializer.Serialize(new
    {
        community = new { messages = 44214, authors = 200, new_authors = 134, data_until = "2026-12-15" },
        users = new Dictionary<string, object>
        {
            [Aigul.ToString()] = new
            {
                name = aigulName + " Н",
                first_name = aigulName,
                member_since = "января 2025",
                voice = new { messages = 812, active_days = 140 },
                rhythm = new { peak_hour = 22, label = "ночная смена" },
                people = new object[]
                {
                    new { name = "Andrii", user_tgid = Andrii.ToString(), exchanges = 1674 },
                    new { name = "Ержан", user_tgid = Erzhan.ToString(), exchanges = 300 },
                },
                top_thread = new { message_id = "57725", replies = 6, thread_size = 72, date = "2026-07-06", excerpt = "Как вы считаете техдолг?" },
                trace = new { insight_mentions = new[] { new { week = "2026-05-12", title = "Зарплаты" } } },
                archetype = "Ветеран",
                vs_last_year = new { messages_2025 = 400 },
                topics = new { top = new[] { new { id = "t1", title = "Найм", share = 0.5 } }, line = "про людей" },
            },
            [Erzhan.ToString()] = withErzhan
                ? new { first_name = "Ержан", archetype = "Тихий голос", people = new[] { new { name = "Айгуль", user_tgid = Aigul.ToString(), exchanges = 300 } } }
                : null!,
        }.Where(kv => kv.Value is not null).ToDictionary(),
    });

    private static object Auth(long userId) => new { initData = InitData.Signed(userId, DateTimeOffset.UtcNow.AddMinutes(-1)) };

    private static string[] PublicTypes(JsonElement me) =>
        [.. me.GetProperty("cards").EnumerateArray().Where(c => c.GetProperty("public").GetBoolean()).Select(c => c.GetProperty("type").GetString()!)];

    private static string CardIdOf(JsonElement me, string type) =>
        me.GetProperty("cards").EnumerateArray().Single(c => c.GetProperty("type").GetString() == type).GetProperty("id").GetString()!;

    private static async Task<JsonElement> JsonOf(HttpResponseMessage response)
    {
        Assert.True(response.IsSuccessStatusCode, $"{(int)response.StatusCode}: {await response.Content.ReadAsStringAsync()}");
        return JsonDocument.Parse(await response.Content.ReadAsStringAsync()).RootElement.Clone();
    }

    // ── admin upload ────────────────────────────────────────────────────────

    [Theory]
    [InlineData(null)]
    [InlineData("wrong")]
    public async Task The_upload_needs_the_admin_key(string? key)
    {
        await using var web = await RecapHost.StartAsync();

        var response = await web.UploadAsync(2026, Recaps(), key);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Empty(web.Host.NewDbContext().Recaps);
    }

    [Fact]
    public async Task An_upload_without_community_or_users_is_refused()
    {
        await using var web = await RecapHost.StartAsync();

        var response = await web.UploadAsync(2026, """{"users":{}}""");

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    // The January recompute: numbers change, links already shared keep working and what
    // the member chose to share stays chosen.
    [Fact]
    public async Task A_reupload_replaces_the_payload_and_keeps_share_id_and_public_cards()
    {
        await using var web = await RecapHost.StartAsync();

        var first = await JsonOf(await web.UploadAsync(2026, Recaps()));
        Assert.Equal(2, first.GetProperty("created").GetInt32());

        var shareId = web.Host.NewDbContext().Recaps.Single(r => r.UserTgId == Aigul).ShareId;
        Assert.Matches("^[A-Za-z0-9]{10}$", shareId);
        await JsonOf(await web.ShareAsync(new { initData = InitData.Signed(Aigul, DateTimeOffset.UtcNow), publicCards = new[] { "voice", "archetype" } }));

        var second = await JsonOf(await web.UploadAsync(2026, Recaps(aigulName: "Айгерим", withErzhan: false)));

        Assert.Equal(0, second.GetProperty("created").GetInt32());
        Assert.Equal(1, second.GetProperty("updated").GetInt32());
        Assert.Equal(1, second.GetProperty("deleted").GetInt32());   // Ержан is no longer in the file

        var row = Assert.Single(web.Host.NewDbContext().Recaps.Include(r => r.Cards));
        Assert.Equal(shareId, row.ShareId);
        Assert.Equal(["voice", "archetype"], row.PublicCards);
        Assert.Contains("Айгерим", row.Payload);
    }

    [Fact]
    public async Task An_upload_skips_members_who_opted_out()
    {
        var host = new TestHost();
        host.Db.RecapOptOuts.Add(new RecapOptOut { UserTgId = Erzhan, CreatedAt = DateTimeOffset.UtcNow });
        await host.Db.SaveChangesAsync();
        await using var web = await RecapHost.StartAsync(host);

        var result = await JsonOf(await web.UploadAsync(2026, Recaps()));

        Assert.Equal(1, result.GetProperty("created").GetInt32());
        Assert.Equal(1, result.GetProperty("skippedOptedOut").GetInt32());
        Assert.Equal(Aigul, Assert.Single(web.Host.NewDbContext().Recaps).UserTgId);
    }

    [Fact]
    public async Task The_purge_deletes_the_year_and_keeps_opt_outs()
    {
        var host = new TestHost();
        host.Db.RecapOptOuts.Add(new RecapOptOut { UserTgId = 1, CreatedAt = DateTimeOffset.UtcNow });
        await host.Db.SaveChangesAsync();
        await using var web = await RecapHost.StartAsync(host);
        await JsonOf(await web.UploadAsync(2026, Recaps()));

        var purged = await JsonOf(await web.PurgeAsync(2026));

        Assert.Equal(2, purged.GetProperty("deleted").GetInt32());
        var db = web.Host.NewDbContext();
        Assert.Empty(db.Recaps);
        Assert.Empty(db.RecapCards);
        Assert.Empty(db.RecapCommunities);
        Assert.Single(db.RecapOptOuts);
    }

    // ── /api/recap/me ───────────────────────────────────────────────────────

    [Fact]
    public async Task Me_returns_the_members_own_recap_and_the_community()
    {
        await using var web = await RecapHost.StartAsync();
        await JsonOf(await web.UploadAsync(2026, Recaps()));

        var me = await JsonOf(await web.MeAsync(Auth(Aigul)));

        Assert.Equal(2026, me.GetProperty("year").GetInt32());
        Assert.Equal(44214, me.GetProperty("community").GetProperty("messages").GetInt32());
        Assert.Equal("Ветеран", me.GetProperty("recap").GetProperty("archetype").GetString());
        Assert.Matches("^[A-Za-z0-9]{10}$", me.GetProperty("shareId").GetString());
        Assert.False(me.TryGetProperty("publicCards", out _));

        // Every shareable card, in the site's order, each with its own id, none public yet.
        var cards = me.GetProperty("cards").EnumerateArray().ToList();
        Assert.Equal(RecapCards.CardTypes, cards.Select(c => c.GetProperty("type").GetString()!).ToArray());
        Assert.All(cards, c => Assert.Matches("^[A-Za-z0-9]{12}$", c.GetProperty("id").GetString()));
        Assert.All(cards, c => Assert.False(c.GetProperty("public").GetBoolean()));
    }

    // ── browser link tokens ─────────────────────────────────────────────────

    [Fact]
    public async Task Me_accepts_an_issued_link_token_and_the_token_carries_no_user_id()
    {
        await using var web = await RecapHost.StartAsync();
        await JsonOf(await web.UploadAsync(2026, Recaps()));
        var token = await web.WithServiceAsync(s => s.IssueLinkTokenAsync(Aigul, CancellationToken.None));

        var me = await JsonOf(await web.MeAsync(new { token }));

        Assert.Equal("Айгуль", me.GetProperty("recap").GetProperty("first_name").GetString());
        Assert.DoesNotContain(Aigul.ToString(), token);
        Assert.DoesNotContain(Aigul.ToString(), System.Text.Encoding.Latin1.GetString(System.Buffers.Text.Base64Url.DecodeFromChars(token)));

        // Stored only as a hash: the table never holds the token itself.
        var stored = Assert.Single(web.Host.NewDbContext().RecapLinkTokens);
        Assert.Equal(RecapAuth.HashLinkToken(token), stored.TokenHash);
        Assert.NotEqual(token, stored.TokenHash);
        Assert.Equal(Aigul, stored.UserTgId);
    }

    [Fact]
    public async Task Each_itogi_issues_a_new_token_and_both_work()
    {
        await using var web = await RecapHost.StartAsync();
        await JsonOf(await web.UploadAsync(2026, Recaps()));

        var first = await web.WithServiceAsync(s => s.IssueLinkTokenAsync(Aigul, CancellationToken.None));
        var second = await web.WithServiceAsync(s => s.IssueLinkTokenAsync(Aigul, CancellationToken.None));

        Assert.NotEqual(first, second);
        await JsonOf(await web.MeAsync(new { token = first }));
        await JsonOf(await web.MeAsync(new { token = second }));
    }

    [Fact]
    public async Task An_expired_link_token_is_refused()
    {
        await using var web = await RecapHost.StartAsync();
        await JsonOf(await web.UploadAsync(2026, Recaps()));
        var token = await web.WithServiceAsync(s => s.IssueLinkTokenAsync(Aigul, CancellationToken.None));

        var db = web.Host.NewDbContext();
        var row = db.RecapLinkTokens.Single();
        Assert.Equal(TimeSpan.FromDays(30), row.ExpiresAt - row.CreatedAt);
        row.ExpiresAt = DateTimeOffset.UtcNow.AddSeconds(-1);
        await db.SaveChangesAsync();

        Assert.Equal(HttpStatusCode.Unauthorized, (await web.MeAsync(new { token })).StatusCode);
    }

    [Fact]
    public async Task Itogi_off_revokes_the_members_link_tokens_and_no_one_elses()
    {
        await using var web = await RecapHost.StartAsync();
        await JsonOf(await web.UploadAsync(2026, Recaps()));
        var aigul = await web.WithServiceAsync(s => s.IssueLinkTokenAsync(Aigul, CancellationToken.None));
        var erzhan = await web.WithServiceAsync(s => s.IssueLinkTokenAsync(Erzhan, CancellationToken.None));
        await JsonOf(await web.MeAsync(new { token = aigul }));

        await web.WithServiceAsync(s => s.OptOutAsync(Aigul, CancellationToken.None));

        Assert.Equal(HttpStatusCode.Unauthorized, (await web.MeAsync(new { token = aigul })).StatusCode);
        await JsonOf(await web.MeAsync(new { token = erzhan }));
        Assert.Equal(Erzhan, Assert.Single(web.Host.NewDbContext().RecapLinkTokens).UserTgId);
    }

    [Fact]
    public async Task The_purge_revokes_every_link_token()
    {
        await using var web = await RecapHost.StartAsync();
        await JsonOf(await web.UploadAsync(2026, Recaps()));
        var token = await web.WithServiceAsync(s => s.IssueLinkTokenAsync(Aigul, CancellationToken.None));

        var purged = await JsonOf(await web.PurgeAsync(2026));

        Assert.Equal(1, purged.GetProperty("linkTokens").GetInt32());
        Assert.Empty(web.Host.NewDbContext().RecapLinkTokens);
        Assert.Equal(HttpStatusCode.Unauthorized, (await web.MeAsync(new { token })).StatusCode);
    }

    // Someone who reads the chat and never wrote: no row, still a page.
    [Fact]
    public async Task Me_for_a_reader_without_a_recap_is_the_community_version()
    {
        await using var web = await RecapHost.StartAsync();
        await JsonOf(await web.UploadAsync(2026, Recaps()));

        var me = await JsonOf(await web.MeAsync(Auth(999)));

        Assert.Equal(JsonValueKind.Null, me.GetProperty("recap").ValueKind);
        Assert.Equal(JsonValueKind.Null, me.GetProperty("shareId").ValueKind);
        Assert.Equal(200, me.GetProperty("community").GetProperty("authors").GetInt32());
    }

    [Fact]
    public async Task Me_refuses_bad_auth_with_401()
    {
        await using var web = await RecapHost.StartAsync();

        Assert.Equal(HttpStatusCode.Unauthorized, (await web.MeAsync(new { })).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await web.MeAsync(new { token = "abc.def" })).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await web.MeAsync(new
        {
            initData = InitData.Signed(Aigul, DateTimeOffset.UtcNow.AddDays(-2)),
        })).StatusCode);
    }

    // Both rules of sanitizing in one response: ids are gone, and someone who opted out
    // after the upload is no longer among "Твои люди".
    [Fact]
    public async Task Me_carries_no_telegram_ids_and_drops_people_who_opted_out()
    {
        var host = new TestHost();
        await using var web = await RecapHost.StartAsync(host);
        await JsonOf(await web.UploadAsync(2026, Recaps()));
        host.Db.RecapOptOuts.Add(new RecapOptOut { UserTgId = Erzhan, CreatedAt = DateTimeOffset.UtcNow });
        await host.Db.SaveChangesAsync();

        var response = await web.MeAsync(Auth(Aigul));
        var raw = await response.Content.ReadAsStringAsync();

        Assert.DoesNotContain("user_tgid", raw);
        Assert.DoesNotContain(Andrii.ToString(), raw);
        Assert.DoesNotContain(Aigul.ToString(), raw);
        var people = JsonDocument.Parse(raw).RootElement.GetProperty("recap").GetProperty("people");
        var person = Assert.Single(people.EnumerateArray());
        Assert.Equal("Andrii", person.GetProperty("name").GetString());
    }

    // ── sharing ─────────────────────────────────────────────────────────────

    [Fact]
    public async Task Share_refuses_an_unknown_card_id()
    {
        await using var web = await RecapHost.StartAsync();
        await JsonOf(await web.UploadAsync(2026, Recaps()));

        var response = await web.ShareAsync(new
        {
            initData = InitData.Signed(Aigul, DateTimeOffset.UtcNow),
            publicCards = new[] { "voice", "payload" },
        });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Empty(web.Host.NewDbContext().Recaps.Single(r => r.UserTgId == Aigul).PublicCards);
    }

    [Fact]
    public async Task Share_without_a_recap_is_404_and_bad_auth_is_401()
    {
        await using var web = await RecapHost.StartAsync();
        await JsonOf(await web.UploadAsync(2026, Recaps()));

        Assert.Equal(HttpStatusCode.NotFound, (await web.ShareAsync(new
        {
            initData = InitData.Signed(999, DateTimeOffset.UtcNow),
            publicCards = new[] { "voice" },
        })).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await web.ShareAsync(new
        {
            token = "nope",
            publicCards = new[] { "voice" },
        })).StatusCode);
    }

    [Fact]
    public async Task The_people_card_can_never_be_made_public()
    {
        var host = new TestHost();
        await using var web = await RecapHost.StartAsync(host);
        await JsonOf(await web.UploadAsync(2026, Recaps()));

        var response = await web.ShareAsync(new
        {
            initData = InitData.Signed(Aigul, DateTimeOffset.UtcNow),
            publicCards = new[] { "summary", "people" },
        });

        Assert.Equal(System.Net.HttpStatusCode.BadRequest, response.StatusCode);
        var stored = host.Db.Recaps.Single(r => r.UserTgId == Aigul);
        Assert.DoesNotContain("people", stored.PublicCards);
    }

    [Fact]
    public async Task A_shared_link_shows_only_the_public_cards()
    {
        var host = new TestHost();
        await using var web = await RecapHost.StartAsync(host);
        await JsonOf(await web.UploadAsync(2026, Recaps()));
        host.Db.RecapOptOuts.Add(new RecapOptOut { UserTgId = Erzhan, CreatedAt = DateTimeOffset.UtcNow });
        await host.Db.SaveChangesAsync();

        var me = await JsonOf(await web.ShareAsync(new
        {
            initData = InitData.Signed(Aigul, DateTimeOffset.UtcNow),
            publicCards = new[] { "summary", "cover", "summary" },
        }));
        // Stored as a set, in the site's card order.
        Assert.Equal(["cover", "summary"], PublicTypes(me));

        var response = await web.Client.GetAsync($"/api/recap/shared/{me.GetProperty("shareId").GetString()}");
        var raw = await response.Content.ReadAsStringAsync();
        var shared = await JsonOf(response);

        Assert.Equal(2026, shared.GetProperty("year").GetInt32());
        Assert.Equal("Айгуль", shared.GetProperty("firstName").GetString());
        Assert.Equal("Ветеран", shared.GetProperty("archetype").GetString());

        var cards = shared.GetProperty("cards");
        Assert.Equal(["cover", "summary"], cards.EnumerateObject().Select(p => p.Name).ToArray());
        Assert.Equal("января 2025", cards.GetProperty("cover").GetProperty("member_since").GetString());
        Assert.Equal(812, cards.GetProperty("summary").GetProperty("messages").GetInt32());
        Assert.Equal(140, cards.GetProperty("summary").GetProperty("active_days").GetInt32());
        Assert.Equal("Найм", cards.GetProperty("summary").GetProperty("top_topic").GetString());
        Assert.DoesNotContain("\"Andrii\"", raw);         // people stays on /me

        // Nothing from the cards that stayed private, and no ids at all.
        Assert.DoesNotContain("user_tgid", raw);
        Assert.DoesNotContain(Andrii.ToString(), raw);
        Assert.DoesNotContain("ночная смена", raw);        // rhythm
        Assert.DoesNotContain("техдолг", raw);             // top_thread excerpt
        Assert.DoesNotContain("Зарплаты", raw);            // trace
        Assert.DoesNotContain("44214", raw);               // community
        Assert.DoesNotContain("messages_2025", raw);       // vs_last_year, which no card maps
    }

    [Fact]
    public async Task A_recap_with_nothing_public_shares_no_cards()
    {
        await using var web = await RecapHost.StartAsync();
        await JsonOf(await web.UploadAsync(2026, Recaps()));
        var shareId = web.Host.NewDbContext().Recaps.Single(r => r.UserTgId == Aigul).ShareId;

        var shared = await JsonOf(await web.Client.GetAsync($"/api/recap/shared/{shareId}"));

        Assert.Empty(shared.GetProperty("cards").EnumerateObject());
    }

    [Theory]
    [InlineData("AAAAAAAAAA")]
    [InlineData("short")]
    [InlineData("..%2F..%2Fx")]
    public async Task An_unknown_share_id_is_404(string shareId)
    {
        await using var web = await RecapHost.StartAsync();
        await JsonOf(await web.UploadAsync(2026, Recaps()));

        Assert.Equal(HttpStatusCode.NotFound, (await web.Client.GetAsync($"/api/recap/shared/{shareId}")).StatusCode);
    }

    // ── per-card ids ────────────────────────────────────────────────────────

    [Fact]
    public async Task Card_ids_are_random_distinct_across_members_and_people_has_none()
    {
        await using var web = await RecapHost.StartAsync();
        await JsonOf(await web.UploadAsync(2026, Recaps()));

        var aigul = await JsonOf(await web.MeAsync(Auth(Aigul)));
        var erzhan = await JsonOf(await web.MeAsync(Auth(Erzhan)));
        var ids = new[] { aigul, erzhan }
            .SelectMany(me => me.GetProperty("cards").EnumerateArray())
            .Select(c => c.GetProperty("id").GetString()!)
            .ToList();

        Assert.Equal(2 * RecapCards.CardTypes.Count, ids.Count);
        Assert.Equal(ids.Count, ids.Distinct().Count());
        Assert.All(ids, id => Assert.Matches("^[A-Za-z0-9]{12}$", id));
        // Nothing derived from the member: no telegram id, no archetype, no count in any id.
        Assert.All(ids, id => Assert.DoesNotContain(Aigul.ToString(), id));
        Assert.All(ids, id => Assert.DoesNotContain("812", id));
        Assert.DoesNotContain(aigul.GetProperty("cards").EnumerateArray(), c => c.GetProperty("type").GetString() == "people");
        Assert.DoesNotContain(web.Host.NewDbContext().RecapCards, c => c.Type == "people");
    }

    [Fact]
    public async Task Card_ids_survive_a_reupload()
    {
        await using var web = await RecapHost.StartAsync();
        await JsonOf(await web.UploadAsync(2026, Recaps()));
        var before = (await JsonOf(await web.MeAsync(Auth(Aigul)))).GetProperty("cards").GetRawText();

        await JsonOf(await web.UploadAsync(2026, Recaps(aigulName: "Айгерим")));
        var after = (await JsonOf(await web.MeAsync(Auth(Aigul)))).GetProperty("cards").GetRawText();

        Assert.Equal(before, after);
        Assert.Equal(2 * RecapCards.CardTypes.Count, web.Host.NewDbContext().RecapCards.Count());
    }

    [Fact]
    public async Task A_member_dropped_from_the_file_loses_their_card_ids()
    {
        await using var web = await RecapHost.StartAsync();
        await JsonOf(await web.UploadAsync(2026, Recaps()));

        await JsonOf(await web.UploadAsync(2026, Recaps(withErzhan: false)));

        Assert.Equal(RecapCards.CardTypes.Count, web.Host.NewDbContext().RecapCards.Count());
    }

    [Fact]
    public async Task Share_returns_the_cards_with_their_ids_and_flags()
    {
        await using var web = await RecapHost.StartAsync();
        await JsonOf(await web.UploadAsync(2026, Recaps()));
        var me = await JsonOf(await web.MeAsync(Auth(Aigul)));

        var shared = await JsonOf(await web.ShareAsync(new { initData = InitData.Signed(Aigul, DateTimeOffset.UtcNow), publicCards = new[] { "voice" } }));

        Assert.Equal(["voice"], PublicTypes(shared));
        Assert.Equal(CardIdOf(me, "voice"), CardIdOf(shared, "voice"));
        Assert.Equal(me.GetProperty("shareId").GetString(), shared.GetProperty("shareId").GetString());
    }

    [Fact]
    public async Task A_public_card_is_served_by_its_id()
    {
        await using var web = await RecapHost.StartAsync();
        await JsonOf(await web.UploadAsync(2026, Recaps()));
        var me = await JsonOf(await web.ShareAsync(new { initData = InitData.Signed(Aigul, DateTimeOffset.UtcNow), publicCards = new[] { "summary" } }));

        var response = await web.CardAsync(CardIdOf(me, "summary"));
        var raw = await response.Content.ReadAsStringAsync();
        var card = await JsonOf(response);

        Assert.Equal(2026, card.GetProperty("year").GetInt32());
        Assert.Equal("summary", card.GetProperty("type").GetString());
        Assert.Equal("Айгуль", card.GetProperty("firstName").GetString());
        Assert.Equal("Ветеран", card.GetProperty("archetype").GetString());
        Assert.Equal(812, card.GetProperty("data").GetProperty("messages").GetInt32());
        Assert.Equal(["year", "type", "firstName", "archetype", "data"], card.EnumerateObject().Select(p => p.Name).ToArray());

        // One card and nothing else: no other card's data, no ids.
        Assert.DoesNotContain("user_tgid", raw);
        Assert.DoesNotContain(Aigul.ToString(), raw);
        Assert.DoesNotContain(Andrii.ToString(), raw);
        Assert.DoesNotContain("ночная смена", raw);
        Assert.DoesNotContain("\"Andrii\"", raw);
        Assert.DoesNotContain(me.GetProperty("shareId").GetString()!, raw);
    }

    // A private card and a card that never existed must be indistinguishable.
    [Fact]
    public async Task A_private_card_and_an_unknown_card_get_the_same_404()
    {
        await using var web = await RecapHost.StartAsync();
        await JsonOf(await web.UploadAsync(2026, Recaps()));
        var me = await JsonOf(await web.ShareAsync(new { initData = InitData.Signed(Aigul, DateTimeOffset.UtcNow), publicCards = new[] { "summary" } }));

        var @private = await web.CardAsync(CardIdOf(me, "voice"));
        var unknown = await web.CardAsync("AAAAAAAAAAAA");
        var malformed = await web.CardAsync("short");

        foreach (var response in new[] { @private, unknown, malformed })
        {
            Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
            Assert.Equal(await unknown.Content.ReadAsStringAsync(), await response.Content.ReadAsStringAsync());
            Assert.Equal(unknown.Content.Headers.ContentType?.ToString(), response.Content.Headers.ContentType?.ToString());
        }
    }

    [Fact]
    public async Task A_card_made_private_again_stops_being_served()
    {
        await using var web = await RecapHost.StartAsync();
        await JsonOf(await web.UploadAsync(2026, Recaps()));
        var me = await JsonOf(await web.ShareAsync(new { initData = InitData.Signed(Aigul, DateTimeOffset.UtcNow), publicCards = new[] { "voice" } }));
        var voice = CardIdOf(me, "voice");
        await JsonOf(await web.CardAsync(voice));

        await JsonOf(await web.ShareAsync(new { initData = InitData.Signed(Aigul, DateTimeOffset.UtcNow), publicCards = Array.Empty<string>() }));

        Assert.Equal(HttpStatusCode.NotFound, (await web.CardAsync(voice)).StatusCode);
    }

    // ── link preview page ───────────────────────────────────────────────────

    [Fact]
    public async Task The_preview_page_has_og_tags_and_redirects_to_the_site()
    {
        await using var web = await RecapHost.StartAsync();
        await JsonOf(await web.UploadAsync(2026, Recaps()));
        var shareId = web.Host.NewDbContext().Recaps.Single(r => r.UserTgId == Aigul).ShareId;

        var response = await web.Client.GetAsync($"/api/recap/r/{shareId}");
        var html = await response.Content.ReadAsStringAsync();

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("text/html", response.Content.Headers.ContentType?.MediaType);
        Assert.Contains("""<meta property="og:title" content="Итоги 2026 – Айгуль: С нами с первого года">""", html);
        Assert.Contains($"""<meta property="og:image" content="{RecapHost.SiteUrl}/img/og/veteran.png">""", html);
        Assert.Contains($"url={RecapHost.SiteUrl}/r/#{shareId}", html);
        Assert.Contains($"location.replace(\"{RecapHost.SiteUrl}/r/#{shareId}\")", html);
    }

    // first_name is whatever someone typed into their Telegram profile.
    [Fact]
    public async Task The_preview_page_encodes_the_name()
    {
        await using var web = await RecapHost.StartAsync();
        await JsonOf(await web.UploadAsync(2026, Recaps(aigulName: "\"><script>alert(1)</script>")));
        var shareId = web.Host.NewDbContext().Recaps.Single(r => r.UserTgId == Aigul).ShareId;

        var html = await (await web.Client.GetAsync($"/api/recap/r/{shareId}")).Content.ReadAsStringAsync();

        Assert.DoesNotContain("<script>alert", html);
        Assert.DoesNotContain("\"><", html);
        Assert.Contains("&lt;script&gt;alert(1)&lt;/script&gt;", html);
    }

    [Fact]
    public async Task A_dead_preview_link_still_lands_on_the_site()
    {
        await using var web = await RecapHost.StartAsync();

        var response = await web.Client.GetAsync("/api/recap/r/AAAAAAAAAA");
        var html = await response.Content.ReadAsStringAsync();

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Contains($"url={RecapHost.SiteUrl}/", html);
        Assert.Contains("/img/og/community.png", html);
    }

    [Fact]
    public async Task The_preview_page_for_a_card_id_redirects_to_that_card()
    {
        await using var web = await RecapHost.StartAsync();
        await JsonOf(await web.UploadAsync(2026, Recaps()));
        var me = await JsonOf(await web.ShareAsync(new { initData = InitData.Signed(Aigul, DateTimeOffset.UtcNow), publicCards = new[] { "voice" } }));
        var cardId = CardIdOf(me, "voice");
        Assert.Matches("^[A-Za-z0-9_-]{6,32}$", cardId);                 // nginx's /r/ pattern

        var response = await web.Client.GetAsync($"/api/recap/r/{cardId}");
        var html = await response.Content.ReadAsStringAsync();

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Contains("""<meta property="og:title" content="Итоги 2026 – Айгуль: С нами с первого года">""", html);
        Assert.Contains($"""<meta property="og:image" content="{RecapHost.SiteUrl}/img/og/veteran.png">""", html);
        Assert.Contains($"url={RecapHost.SiteUrl}/r/#c={cardId}", html);
        Assert.Contains($"location.replace(\"{RecapHost.SiteUrl}/r/#c={cardId}\")", html);
        // A link preview needs a card-specific description and a sized image; search engines stay out.
        Assert.Contains("""<meta property="og:description" content="Сколько сообщений и дней в разговоре за год. Итоги 2026 в чате сообщества """, html);
        Assert.Contains("""<meta property="og:image:width" content="1200">""", html);
        Assert.Contains("""<meta name="twitter:image" """, html);
        Assert.Contains("""<meta name="robots" content="noindex">""", html);
        Assert.Equal("noindex, nofollow", response.Headers.GetValues("X-Robots-Tag").Single());
    }

    [Fact]
    public async Task The_preview_page_for_a_private_card_is_the_generic_one()
    {
        await using var web = await RecapHost.StartAsync();
        await JsonOf(await web.UploadAsync(2026, Recaps()));
        var me = await JsonOf(await web.MeAsync(Auth(Aigul)));

        var response = await web.Client.GetAsync($"/api/recap/r/{CardIdOf(me, "voice")}");
        var html = await response.Content.ReadAsStringAsync();

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.DoesNotContain("Айгуль", html);
        Assert.Contains("/img/og/community.png", html);
    }

    [Theory]
    [InlineData("Ветеран", "veteran")]
    [InlineData("Новичок года", "rookie")]
    [InlineData("Точный выстрел", "sniper")]
    [InlineData("Тихий голос", "quiet-voice")]
    [InlineData("что-то новое", "community")]
    [InlineData(null, "community")]
    public void Archetypes_map_to_their_og_image_slug(string? archetype, string slug)
    {
        Assert.Equal(slug, RecapCards.ArchetypeSlug(archetype));
    }
}
