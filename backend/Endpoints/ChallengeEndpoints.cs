using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Mvc;
using TeamleadsBackend.Challenges;
using TeamleadsBackend.Data;
using TeamleadsBackend.Security;

namespace TeamleadsBackend.Endpoints;

// Agent challenges (see Data/Challenge.cs).
//
//   PUT  /api/admin/challenges/{slug}        X-Api-Key   { mode, keys } – the private repo's keys.json
//   POST /api/challenge/{slug}/submit        Authorization: Bearer <token from /challenge>
//                                            { variant, lang, findings: [{file, line_start, line_end, failure, evidence}] }
//
// The pack's verify script is the client of the second one: it sends findings.json and nothing else.
public static class ChallengeEndpoints
{
    public sealed record UploadInput(string? Mode, JsonObject? Keys,
        [property: JsonPropertyName("publish_results")] bool? PublishResults = null);

    public sealed record FindingInput(
        [property: JsonPropertyName("file")] string? File,
        [property: JsonPropertyName("line_start")] int? LineStart,
        [property: JsonPropertyName("line_end")] int? LineEnd,
        [property: JsonPropertyName("failure")] string? Failure,
        [property: JsonPropertyName("evidence")] string? Evidence);

    public sealed record SubmitInput(string? Variant, string? Lang, List<FindingInput>? Findings);

    private static readonly string[] Modes = [ChallengeModes.Practice, ChallengeModes.Official, ChallengeModes.Closed];

    public static IEndpointRouteBuilder MapChallenges(this IEndpointRouteBuilder api)
    {
        api.MapPut("/admin/challenges/{slug}", async (string slug, UploadInput input, ChallengeService challenges, CancellationToken ct) =>
        {
            if (!IsSlug(slug)) return Results.BadRequest(new { error = "bad_slug" });
            var mode = input.Mode ?? ChallengeModes.Practice;
            if (!Modes.Contains(mode)) return Results.BadRequest(new { error = "bad_mode", allowed = Modes });
            if (input.Keys?["variants"] is not JsonObject { Count: > 0 })
                return Results.BadRequest(new { error = "keys_without_variants" });
            var (variants, m) = await challenges.UploadAsync(slug, mode, input.Keys, ct, input.PublishResults);
            return Results.Ok(new { slug, variants, mode = m });
        })
        .RequireApiKey()
        .WithMetadata(new RequestSizeLimitAttribute(8L * 1024 * 1024))
        .WithName("UploadChallenge");

        // The official ranking – 404 until the results are published (PUT … "publish_results": true).
        api.MapGet("/challenge/{slug}/results", async (string slug, HttpResponse response, ChallengeService challenges, CancellationToken ct) =>
        {
            if (!IsSlug(slug) || await challenges.ResultsAsync(slug, ct) is not { } r) return Results.NotFound();
            response.Headers.CacheControl = "public, max-age=60";
            return Results.Ok(new
            {
                slug = r.Slug,
                participants = r.Participants,
                anonymous = r.Anonymous,
                named = r.Named.Select(x => new { place = x.Place, name = x.Name, found = x.Found, total = x.Total, false_positives = x.FalsePositives }),
                defects = r.Defects.Select(d => new { id = d.Id, title = d.Title, found_by = d.FoundBy, had = d.Had }),
            });
        })
        .WithName("ChallengeResults");

        // The live counter on the challenge page and in the terminal: counts only, cached briefly.
        api.MapGet("/challenge/{slug}/stats", async (string slug, HttpResponse response, ChallengeService challenges, CancellationToken ct) =>
        {
            if (!IsSlug(slug) || await challenges.StatsAsync(slug, ct) is not { } s) return Results.NotFound();
            response.Headers.CacheControl = "public, max-age=15";
            return Results.Ok(new { mode = s.Mode, participants = s.Participants, packs = s.Packs, submissions = s.Submissions, cleared = s.Cleared });
        })
        .WithName("ChallengeStats");

        api.MapPost("/challenge/{slug}/submit", async (string slug, SubmitInput input, HttpRequest request, ChallengeService challenges, CancellationToken ct) =>
        {
            if (!IsSlug(slug)) return Results.NotFound();
            var auth = request.Headers.Authorization.ToString();
            var token = auth.StartsWith("Bearer ", StringComparison.Ordinal) ? auth["Bearer ".Length..].Trim() : null;
            var findings = input.Findings?
                .Select(f => new ChallengeFinding(f.File ?? "", f.LineStart ?? 0, f.LineEnd ?? 0, f.Failure ?? "", f.Evidence ?? ""))
                .ToList();

            var result = await challenges.SubmitAsync(slug, token, input.Variant, input.Lang, findings, ct);
            var body = new
            {
                message = result.Message,
                mode = result.Mode,
                found = result.Score?.Found,
                total = result.Score?.Total,
                false_positives = result.Score?.FalsePositives,
            };
            return result.Status switch
            {
                SubmitStatus.Accepted => Results.Ok(body),
                SubmitStatus.Unauthorized => Results.Json(body, statusCode: StatusCodes.Status401Unauthorized),
                SubmitStatus.Closed => Results.Json(body, statusCode: StatusCodes.Status410Gone),
                SubmitStatus.WrongPack => Results.Json(body, statusCode: StatusCodes.Status409Conflict),
                SubmitStatus.TooMany => Results.Json(body, statusCode: StatusCodes.Status429TooManyRequests),
                _ => Results.BadRequest(body),
            };
        })
        .RequireRateLimiting(Policies.ChallengeSubmit)
        .WithName("SubmitChallenge");

        return api;
    }

    private static bool IsSlug(string s) => s.Length is > 0 and <= 40 && s.All(c => char.IsAsciiLetterLower(c) || char.IsAsciiDigit(c) || c == '-');
}
