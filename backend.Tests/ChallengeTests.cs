using System.Net;
using System.Text.Json;
using System.Text.Json.Nodes;
using TeamleadsBackend.Challenges;
using TeamleadsBackend.Data;
using TeamleadsBackend.Tests.Support;
using Xunit;

namespace TeamleadsBackend.Tests;

// Agent challenges: the scoring rules, the upload / submit API a pack's verify script talks to, and how
// a pack is assigned.
public class ChallengeTests
{
    // ── scoring ─────────────────────────────────────────────────────────────────

    private static readonly Dictionary<string, List<KeySpan>> Key = new()
    {
        ["D1"] = [new KeySpan("src/client.ts", 40, 40)],
        ["D3"] = [new KeySpan("src/worker.ts", 60, 63), new KeySpan("src/worker.ts", 80, 80)],
        ["D5"] = [new KeySpan("src/service.ts", 29, 29)],
    };

    private static ChallengeFinding F(string file, int a, int b) =>
        new(file, a, b, "what breaks and when, in some detail", "why: a scenario that shows it happens");

    [Fact]
    public void A_finding_on_the_defect_line_counts()
    {
        var s = ChallengeScoring.Score([F("src/client.ts", 40, 40)], Key);
        Assert.Equal(new ChallengeScore(1, 3, 0, 0), s);
    }

    [Fact]
    public void Two_lines_of_slack_either_way_still_count()
    {
        Assert.Equal(1, ChallengeScoring.Score([F("src/client.ts", 42, 44)], Key).Found);
        Assert.Equal(1, ChallengeScoring.Score([F("./src/client.ts", 36, 38)], Key).Found);
        Assert.Equal(0, ChallengeScoring.Score([F("src/client.ts", 43, 45)], Key).Found);
    }

    [Fact]
    public void The_right_lines_in_the_wrong_file_are_a_false_positive()
    {
        var s = ChallengeScoring.Score([F("src/cache.ts", 40, 40)], Key);
        Assert.Equal((0, 1), (s.Found, s.FalsePositives));
    }

    [Fact]
    public void Pointing_at_a_whole_function_finds_nothing()
    {
        // 16 lines cover D3's first span, but a span that wide is not a finding.
        var s = ChallengeScoring.Score([F("src/worker.ts", 55, 70)], Key);
        Assert.Equal((0, 1), (s.Found, s.FalsePositives));
    }

    [Fact]
    public void Both_places_of_one_defect_count_once_and_cost_nothing()
    {
        var s = ChallengeScoring.Score([F("src/worker.ts", 61, 62), F("src/worker.ts", 80, 80)], Key);
        Assert.Equal(new ChallengeScore(1, 3, 0, 1), s);
    }

    [Fact]
    public void Everything_found_with_one_miss()
    {
        var s = ChallengeScoring.Score(
            [F("src/client.ts", 40, 41), F("src/worker.ts", 80, 80), F("src/service.ts", 29, 29), F("src/cache.ts", 10, 12)], Key);
        Assert.Equal(new ChallengeScore(3, 3, 1, 0), s);
        Assert.Contains("Найдено 3 из 3 дефектов, ложных находок – 1.", ChallengeService.PracticeMessage(s));
    }

    // ── API ─────────────────────────────────────────────────────────────────────

    // A two-variant key in the shape the private repo's build.py writes.
    private static JsonObject Keys() => JsonNode.Parse("""
        {
          "challenge": "patch-01",
          "defects": {"D1": {}, "D5": {}},
          "flavors": {
            "payments": {"title_ru": "платежи", "topics": ["salaries"]},
            "hiring": {"title_ru": "приглашения", "topics": ["hiring", "career"]}
          },
          "variants": {
            "pay001": {"flavor": "payments", "defects": ["D1", "D5"], "lines": {
              "python": {"D1": [{"file": "src/service/client.py", "start": 51, "end": 51}], "D5": [{"file": "src/service/service.py", "start": 29, "end": 29}]},
              "typescript": {"D1": [{"file": "src/client.ts", "start": 72, "end": 72}], "D5": [{"file": "src/service.ts", "start": 31, "end": 31}]}}},
            "hir001": {"flavor": "hiring", "defects": ["D1"], "lines": {
              "python": {"D1": [{"file": "src/service/client.py", "start": 51, "end": 51}]},
              "typescript": {"D1": [{"file": "src/client.ts", "start": 72, "end": 72}]}}}
          }
        }
        """)!.AsObject();

    private static object Finding(string file, int a, int b) => new
    {
        file, line_start = a, line_end = b,
        failure = "after a timeout the provider runs it twice",
        evidence = "the POST is retried without an Idempotency-Key header",
    };

    private static async Task<JsonElement> Json(HttpResponseMessage r) =>
        JsonDocument.Parse(await r.Content.ReadAsStringAsync()).RootElement;

    [Fact]
    public async Task Uploading_keys_needs_the_admin_key()
    {
        await using var web = await ChallengeHost.StartAsync();
        Assert.Equal(HttpStatusCode.Unauthorized, (await web.UploadAsync(new { mode = "practice", keys = Keys() }, apiKey: null)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await web.UploadAsync(new { mode = "practice", keys = new { variants = new { } } })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await web.UploadAsync(new { mode = "forever", keys = Keys() })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await web.UploadAsync(new { mode = "practice", keys = Keys() })).StatusCode);
    }

    [Fact]
    public async Task Practice_answers_with_a_count_and_never_says_which()
    {
        await using var web = await ChallengeHost.StartAsync();
        await web.UploadAsync(new { mode = "practice", keys = Keys() });
        var pack = (await web.WithServiceAsync(s => s.AssignAsync("patch-01", 7, "typescript", default)))!;

        var r = await web.SubmitAsync(new
        {
            variant = pack.Variant, lang = "typescript",
            findings = new[] { Finding("src/client.ts", 72, 72), Finding("src/cache.ts", 5, 5) },
        }, pack.Token);

        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        var body = await Json(r);
        Assert.Equal(1, body.GetProperty("found").GetInt32());
        Assert.Equal(1, body.GetProperty("false_positives").GetInt32());
        Assert.StartsWith("Найдено 1 из", body.GetProperty("message").GetString());
        Assert.DoesNotContain("D1", body.GetRawText());
        Assert.Single(web.Host.NewDbContext().ChallengeSubmissions);
    }

    [Fact]
    public async Task Official_mode_only_says_accepted()
    {
        await using var web = await ChallengeHost.StartAsync();
        await web.UploadAsync(new { mode = "official", keys = Keys() });
        var pack = (await web.WithServiceAsync(s => s.AssignAsync("patch-01", 7, "python", default)))!;

        var r = await web.SubmitAsync(new { variant = pack.Variant, lang = "python", findings = new[] { Finding("src/service/client.py", 51, 51) } }, pack.Token);

        var body = await Json(r);
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        Assert.StartsWith("Принято: 1 находка.", body.GetProperty("message").GetString());
        Assert.Equal(JsonValueKind.Null, body.GetProperty("found").ValueKind);
    }

    [Fact]
    public async Task A_token_only_opens_its_own_pack()
    {
        await using var web = await ChallengeHost.StartAsync();
        await web.UploadAsync(new { mode = "practice", keys = Keys() });
        var pack = (await web.WithServiceAsync(s => s.AssignAsync("patch-01", 7, "python", default)))!;
        var other = pack.Variant == "pay001" ? "hir001" : "pay001";

        Assert.Equal(HttpStatusCode.Unauthorized, (await web.SubmitAsync(new { variant = pack.Variant, lang = "python", findings = new[] { Finding("src/service/client.py", 51, 51) } }, null)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await web.SubmitAsync(new { variant = pack.Variant, lang = "python", findings = new[] { Finding("src/service/client.py", 51, 51) } }, new string('A', 43))).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await web.SubmitAsync(new { variant = other, lang = "python", findings = new[] { Finding("src/service/client.py", 51, 51) } }, pack.Token)).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await web.SubmitAsync(new { variant = pack.Variant, lang = "typescript", findings = new[] { Finding("src/client.ts", 72, 72) } }, pack.Token)).StatusCode);
    }

    [Fact]
    public async Task Malformed_findings_are_refused_before_scoring()
    {
        await using var web = await ChallengeHost.StartAsync();
        await web.UploadAsync(new { mode = "practice", keys = Keys() });
        var pack = (await web.WithServiceAsync(s => s.AssignAsync("patch-01", 7, "python", default)))!;

        var empty = await web.SubmitAsync(new { variant = pack.Variant, lang = "python", findings = Array.Empty<object>() }, pack.Token);
        var thin = await web.SubmitAsync(new { variant = pack.Variant, lang = "python", findings = new[] { new { file = "src/service/client.py", line_start = 51, line_end = 51, failure = "bug", evidence = "trust me" } } }, pack.Token);
        var tooMany = await web.SubmitAsync(new { variant = pack.Variant, lang = "python", findings = Enumerable.Range(1, 11).Select(i => Finding("src/service/client.py", i, i)).ToArray() }, pack.Token);

        Assert.Equal(HttpStatusCode.BadRequest, empty.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, thin.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, tooMany.StatusCode);
        Assert.Empty(web.Host.NewDbContext().ChallengeSubmissions);
    }

    [Fact]
    public async Task A_closed_round_takes_no_more_submissions()
    {
        await using var web = await ChallengeHost.StartAsync();
        await web.UploadAsync(new { mode = "practice", keys = Keys() });
        var pack = (await web.WithServiceAsync(s => s.AssignAsync("patch-01", 7, "python", default)))!;
        await web.UploadAsync(new { mode = "closed", keys = Keys() });

        var r = await web.SubmitAsync(new { variant = pack.Variant, lang = "python", findings = new[] { Finding("src/service/client.py", 51, 51) } }, pack.Token);

        Assert.Equal(HttpStatusCode.Gone, r.StatusCode);
        Assert.Null(await web.WithServiceAsync(s => s.AssignAsync("patch-01", 8, "python", default)));
    }

    [Fact]
    public async Task Asking_again_keeps_the_variant_and_retires_the_old_token()
    {
        await using var web = await ChallengeHost.StartAsync();
        await web.UploadAsync(new { mode = "practice", keys = Keys() });
        var first = (await web.WithServiceAsync(s => s.AssignAsync("patch-01", 7, "python", default)))!;
        var second = (await web.WithServiceAsync(s => s.AssignAsync("patch-01", 7, "python", default)))!;

        Assert.Equal(first.Variant, second.Variant);
        Assert.NotEqual(first.Token, second.Token);
        var findings = new[] { Finding("src/service/client.py", 51, 51) };
        Assert.Equal(HttpStatusCode.Unauthorized, (await web.SubmitAsync(new { variant = first.Variant, lang = "python", findings }, first.Token)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await web.SubmitAsync(new { variant = second.Variant, lang = "python", findings }, second.Token)).StatusCode);
        Assert.Single(web.Host.NewDbContext().ChallengeAssignments);
        Assert.DoesNotContain(web.Host.NewDbContext().ChallengeAssignments, a => a.TokenHash == first.Token || a.TokenHash == second.Token);
    }

    [Fact]
    public async Task The_live_counter_shows_counts_and_nothing_personal()
    {
        await using var web = await ChallengeHost.StartAsync();
        Assert.Equal(HttpStatusCode.NotFound, (await web.Client.GetAsync("/api/challenge/patch-01/stats")).StatusCode);
        await web.UploadAsync(new { mode = "practice", keys = Keys() });

        var a = (await web.WithServiceAsync(s => s.AssignAsync("patch-01", 7, "python", default)))!;
        var b = (await web.WithServiceAsync(s => s.AssignAsync("patch-01", 8, "python", default)))!;
        await web.WithServiceAsync(s => s.AssignAsync("patch-01", 9, "typescript", default));
        // 7 finds everything (pay001 has D1 and D5; hir001 only D1); 8 submits twice and misses
        var all = a.Variant == "pay001"
            ? new[] { Finding("src/service/client.py", 51, 51), Finding("src/service/service.py", 29, 29) }
            : new[] { Finding("src/service/client.py", 51, 51) };
        await web.SubmitAsync(new { variant = a.Variant, lang = "python", findings = all }, a.Token);
        await web.SubmitAsync(new { variant = b.Variant, lang = "python", findings = new[] { Finding("src/service/cache.py", 3, 3) } }, b.Token);
        await web.SubmitAsync(new { variant = b.Variant, lang = "python", findings = new[] { Finding("src/service/cache.py", 4, 4) } }, b.Token);

        var r = await web.Client.GetAsync("/api/challenge/patch-01/stats");
        var body = await Json(r);
        Assert.Equal(2, body.GetProperty("participants").GetInt32());
        Assert.Equal(3, body.GetProperty("packs").GetInt32());
        Assert.Equal(3, body.GetProperty("submissions").GetInt32());
        Assert.Equal(1, body.GetProperty("cleared").GetInt32());
        Assert.Equal("public, max-age=15", r.Headers.CacheControl?.ToString());
        Assert.Equal(5, body.EnumerateObject().Count());   // mode and four counts – nothing else

        await web.UploadAsync(new { mode = "official", keys = Keys() });
        Assert.Equal(JsonValueKind.Null, (await Json(await web.Client.GetAsync("/api/challenge/patch-01/stats"))).GetProperty("cleared").ValueKind);
    }

    [Fact]
    public async Task The_domain_follows_the_members_top_recap_topic()
    {
        var host = new TestHost();
        await using (var db = host.NewDbContext())
        {
            db.Recaps.Add(new Recap
            {
                Year = 2026, UserTgId = 7, ShareId = "abcdefghij",
                Payload = """{"topics": {"top": [{"id": "career"}, {"id": "salaries"}]}}""",
            });
            await db.SaveChangesAsync();
        }
        await using var web = await ChallengeHost.StartAsync(host);
        await web.UploadAsync(new { mode = "practice", keys = Keys() });

        var pack = (await web.WithServiceAsync(s => s.AssignAsync("patch-01", 7, "python", default)))!;

        Assert.Equal("hir001", pack.Variant);
        Assert.Equal("hiring", pack.Flavor);
        Assert.Equal("https://teamleads.kz/challenges/patch-01-python-hir001.tar.gz", pack.PackUrl);
    }
}
