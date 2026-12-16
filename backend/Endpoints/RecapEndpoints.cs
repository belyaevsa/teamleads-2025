using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;
using TeamleadsBackend.Recaps;
using TeamleadsBackend.Security;
using TeamleadsBackend.Telegram;

namespace TeamleadsBackend.Endpoints;

// «Итоги» – personal year recaps. See Recaps/ for the store and the auth, and
// 2026/plan/year-in-review-2026.md for the product.
//
//   PUT    /api/admin/recaps/{year}     X-Api-Key   whole recaps.json → upsert, counts back
//   DELETE /api/admin/recaps/{year}     X-Api-Key   the end-of-January purge
//   POST   /api/recap/me                initData | token → own recap (+ community), card ids
//   PUT    /api/recap/me/share          initData | token + publicCards (types)
//   GET    /api/recap/shared/{shareId}  public cards only
//   GET    /api/recap/card/{cardId}     one public card; 404 for private and unknown alike
//   GET    /api/recap/r/{id}            link-preview page (share id or card id), redirects to the site
//
// Every id in these URLs is random and carries nothing about the member.
public static class RecapEndpoints
{
    // recaps.json for ~200 authors is a few MB. Kestrel's default (30 MB) already covers
    // it; the explicit limit is so that stays true on this route whatever the global
    // default becomes, and so no other route inherits it.
    public const long UploadLimitBytes = 64L * 1024 * 1024;

    public sealed record AuthInput(string? InitData, string? Token);

    public sealed record ShareInput(string? InitData, string? Token, List<string>? PublicCards);

    public static IEndpointRouteBuilder MapRecaps(this IEndpointRouteBuilder api)
    {
        api.MapPut("/admin/recaps/{year:int}", UploadAsync)
            .RequireApiKey()
            .WithMetadata(new RequestSizeLimitAttribute(UploadLimitBytes))
            .WithName("UploadRecaps");

        api.MapDelete("/admin/recaps/{year:int}", async (int year, RecapService recaps, CancellationToken ct) =>
        {
            var (deleted, community, linkTokens) = await recaps.PurgeAsync(year, ct);
            return Results.Ok(new { year, deleted, community, linkTokens });
        })
        .RequireApiKey()
        .WithName("PurgeRecaps");

        api.MapPost("/recap/me", async (
            AuthInput input, RecapService recaps, IOptions<TelegramOptions> tg, ILoggerFactory lf, CancellationToken ct) =>
        {
            var log = lf.CreateLogger("Recap");
            var (auth, via) = await AuthenticateAsync(input.InitData, input.Token, recaps, tg.Value, ct);
            if (auth is not { } userId)
            {
                log.LogInformation("Recap request refused: bad or expired {Via}.", via);
                return Results.Unauthorized();
            }

            var me = await recaps.MeAsync(userId, ct);
            log.LogInformation("Recap served via {Via}: {Kind}.", via, me.Recap is null ? "community only" : "personal");
            return Results.Ok(Shape(me));
        })
        .RequireRateLimiting(Policies.RecapPost)
        .DisableAntiforgery()
        .WithName("MyRecap");

        api.MapPut("/recap/me/share", async (
            ShareInput input, RecapService recaps, IOptions<TelegramOptions> tg, ILoggerFactory lf, CancellationToken ct) =>
        {
            var log = lf.CreateLogger("Recap");
            var (auth, via) = await AuthenticateAsync(input.InitData, input.Token, recaps, tg.Value, ct);
            if (auth is not { } userId)
            {
                log.LogInformation("Recap share refused: bad or expired {Via}.", via);
                return Results.Unauthorized();
            }

            var (result, me) = await recaps.SetPublicCardsAsync(userId, input.PublicCards ?? [], ct);
            return result switch
            {
                RecapService.ShareResult.Saved => Results.Ok(Shape(me!)),
                RecapService.ShareResult.UnknownCard => Results.ValidationProblem(new Dictionary<string, string[]>
                {
                    ["publicCards"] = [$"Допустимые карточки: {string.Join(", ", RecapCards.CardTypes)}."],
                }),
                _ => Results.NotFound(new { error = "no_recap" }),
            };
        })
        .RequireRateLimiting(Policies.RecapPost)
        .DisableAntiforgery()
        .WithName("ShareMyRecap");

        api.MapGet("/recap/shared/{shareId}", async (string shareId, RecapService recaps, CancellationToken ct) =>
            await recaps.SharedAsync(shareId, ct) is { } shared
                ? Results.Ok(new
                {
                    year = shared.Year,
                    firstName = shared.FirstName,
                    archetype = shared.Archetype,
                    cards = shared.Cards,
                })
                : Results.NotFound())
        .WithName("SharedRecap");

        // One card by its random id. Unknown and private answer the same bare 404, so a
        // card id cannot be probed for existence.
        api.MapGet("/recap/card/{cardId}", async (string cardId, RecapService recaps, CancellationToken ct) =>
            await recaps.CardAsync(cardId, ct) is { } card
                ? Results.Ok(new
                {
                    year = card.Year,
                    type = card.Type,
                    firstName = card.FirstName,
                    archetype = card.Archetype,
                    data = card.Data,
                })
                : Results.NotFound())
        .WithName("SharedRecapCard");

        // What a messenger fetches when someone pastes a shared link: /r/<shareId> for "all my
        // public cards", /r/<cardId> for one card – the lengths differ (10 vs 12), so the id
        // says which it is. A 404 still carries a page: a link from before the January purge
        // should land on the site, not on an error.
        api.MapGet("/recap/r/{id}", async (string id, HttpContext http, RecapService recaps, CancellationToken ct) =>
        {
            (int Year, string Fragment, string? FirstName, string? Archetype, string? Type)? found = null;
            if (id.Length == RecapCards.CardIdLength)
            {
                if (await recaps.CardAsync(id, ct) is { } card)
                    found = (card.Year, $"c={id}", card.FirstName, card.Archetype, card.Type);
            }
            else if (await recaps.SharedAsync(id, ct) is { } shared)
            {
                found = (shared.Year, id, shared.FirstName, shared.Archetype, null);
            }

            var site = recaps.Options.SiteUrl;
            var html = found is { } f
                ? RecapCards.PreviewHtml(site, f.Year, f.Fragment, f.FirstName, f.Archetype, f.Type)
                : RecapCards.PreviewHtml(site, recaps.Options.Year, null, null, null);
            // Personal pages stay out of search even if someone links them publicly.
            http.Response.Headers["X-Robots-Tag"] = "noindex, nofollow";
            return Results.Content(html, "text/html; charset=utf-8", System.Text.Encoding.UTF8,
                found is null ? StatusCodes.Status404NotFound : StatusCodes.Status200OK);
        })
        .ExcludeFromDescription()
        .WithName("SharedRecapPreview");

        return api;
    }

    // ── handlers ────────────────────────────────────────────────────────────

    private static async Task<IResult> UploadAsync(
        int year, HttpRequest request, RecapService recaps, ILoggerFactory lf, CancellationToken ct)
    {
        var log = lf.CreateLogger("Recap");
        if (year is < 2000 or > 2100) return Results.BadRequest(new { error = "bad_year" });

        JsonNode? root;
        try
        {
            root = await JsonNode.ParseAsync(request.Body, cancellationToken: ct);
        }
        catch (JsonException ex)
        {
            log.LogWarning("Recap upload rejected: body is not valid JSON ({Message}).", ex.Message);
            return Results.BadRequest(new { error = "invalid_json" });
        }

        if (root?["community"] is not JsonObject community || root["users"] is not JsonObject users)
        {
            log.LogWarning("Recap upload rejected: `community` and `users` objects are required.");
            return Results.BadRequest(new { error = "community_and_users_required" });
        }

        var r = await recaps.UploadAsync(year, community, users, ct);
        return Results.Ok(new
        {
            year = r.Year,
            created = r.Created,
            updated = r.Updated,
            deleted = r.Deleted,
            skippedOptedOut = r.SkippedOptedOut,
            invalid = r.Invalid,
        });
    }

    // initData wins when both are sent: inside Telegram it is the fresher proof.
    private static async Task<(long? UserId, string Via)> AuthenticateAsync(
        string? initData, string? token, RecapService recaps, TelegramOptions tg, CancellationToken ct)
    {
        if (!string.IsNullOrWhiteSpace(initData))
            return (RecapAuth.ValidateInitData(initData, tg.BotToken, DateTimeOffset.UtcNow), "initData");
        if (string.IsNullOrWhiteSpace(token)) return (null, "nothing");
        return (await recaps.ResolveLinkTokenAsync(token, ct), "token");
    }

    private static object Shape(RecapService.MyRecap me) => new
    {
        year = me.Year,
        community = me.Community,
        recap = me.Recap,
        cards = me.Cards.Select(c => new { type = c.Type, id = c.Id, @public = c.Public }),
        shareId = me.ShareId,
    };
}
