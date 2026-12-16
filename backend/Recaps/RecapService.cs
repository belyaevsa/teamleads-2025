using System.Security.Cryptography;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Unicode;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using TeamleadsBackend.Data;

namespace TeamleadsBackend.Recaps;

// The «Итоги» store: the admin upload, a member's own recap, the shared view and the
// `/itogi off|on` switch. Endpoints and the webhook both go through here.
//
// Logging rule, same as the webhook's: counts and outcomes only. A telegram id, a name, a
// share id, a card id or a link token would turn the log into a membership list (or a key).
//
// Every id handed out here – share id, card id, link token – comes from RandomNumberGenerator
// and is never derived from the member's data.
public sealed class RecapService(AppDbContext db, IOptions<RecapOptions> options, ILogger<RecapService> log)
{
    public const int ShareIdLength = 10;

    public RecapOptions Options => options.Value;

    // Stored as readable text rather than \u-escaped Cyrillic. This is the database's copy,
    // never HTML – what reaches a browser is re-serialized by the endpoint.
    private static readonly JsonSerializerOptions StoreJson = new()
    {
        Encoder = JavaScriptEncoder.Create(UnicodeRanges.All),
    };

    // ── admin upload ────────────────────────────────────────────────────────

    public sealed record UploadResult(int Year, int Created, int Updated, int Deleted, int SkippedOptedOut, int Invalid);

    // Upserts recaps.json for one year. The payload of every member is replaced; their
    // ShareId, card ids and PublicCards are kept, so links already shared keep working after
    // the January recompute. Members who opted out are skipped, and rows for members no longer
    // in the file are deleted – the file is the whole truth for its year.
    public async Task<UploadResult> UploadAsync(int year, JsonObject community, JsonObject users, CancellationToken ct)
    {
        var now = DateTimeOffset.UtcNow;
        var optedOut = await OptedOutAsync(ct);
        var existing = await db.Recaps.Include(r => r.Cards).Where(r => r.Year == year).ToDictionaryAsync(r => r.UserTgId, ct);
        var takenShareIds = new HashSet<string>(existing.Values.Select(r => r.ShareId), StringComparer.Ordinal);
        // Every card id ever issued, all years: a few thousand short strings. The primary key
        // refuses a duplicate anyway; checking here means a collision costs a retry, not the
        // whole upload.
        var takenCardIds = new HashSet<string>(await db.RecapCards.Select(c => c.Id).ToListAsync(ct), StringComparer.Ordinal);

        int created = 0, updated = 0, skipped = 0, invalid = 0;
        var present = new HashSet<long>();

        foreach (var (key, value) in users)
        {
            if (!long.TryParse(key, out var userId) || userId <= 0 || value is not JsonObject payload)
            {
                invalid++;
                continue;
            }
            if (optedOut.Contains(userId))
            {
                skipped++;
                continue;
            }

            present.Add(userId);
            var json = payload.ToJsonString(StoreJson);

            if (existing.TryGetValue(userId, out var row))
            {
                row.Payload = json;
                row.UpdatedAt = now;
                AddMissingCards(row, takenCardIds);
                updated++;
            }
            else
            {
                var shareId = await NewShareIdAsync(takenShareIds, ct);
                takenShareIds.Add(shareId);
                var fresh = new Recap
                {
                    Year = year,
                    UserTgId = userId,
                    Payload = json,
                    ShareId = shareId,
                    PublicCards = [],
                    CreatedAt = now,
                    UpdatedAt = now,
                };
                AddMissingCards(fresh, takenCardIds);
                db.Recaps.Add(fresh);
                created++;
            }
        }

        var gone = existing.Values.Where(r => !present.Contains(r.UserTgId)).ToList();
        db.Recaps.RemoveRange(gone);

        var communityRow = await db.RecapCommunities.FirstOrDefaultAsync(c => c.Year == year, ct);
        if (communityRow is null) db.RecapCommunities.Add(communityRow = new RecapCommunity { Year = year });
        communityRow.Payload = community.ToJsonString(StoreJson);
        communityRow.UpdatedAt = now;

        await db.SaveChangesAsync(ct);

        var result = new UploadResult(year, created, updated, gone.Count, skipped, invalid);
        log.LogInformation(
            "Recaps {Year} uploaded: {Created} created, {Updated} updated, {Deleted} deleted, {Skipped} skipped (opted out), {Invalid} invalid.",
            year, created, updated, gone.Count, skipped, invalid);
        return result;
    }

    // The end-of-January purge: every payload for the year with its card ids, the community
    // block, and every browser link token (they are not year-scoped, and there is nothing
    // left to open). Opt-outs stay – they are a standing decision, not part of one year's data.
    public async Task<(int Recaps, int Community, int LinkTokens)> PurgeAsync(int year, CancellationToken ct)
    {
        var recaps = await db.Recaps.Include(r => r.Cards).Where(r => r.Year == year).ToListAsync(ct);
        var community = await db.RecapCommunities.Where(c => c.Year == year).ToListAsync(ct);
        var tokens = await db.RecapLinkTokens.ToListAsync(ct);
        db.Recaps.RemoveRange(recaps);
        db.RecapCommunities.RemoveRange(community);
        db.RecapLinkTokens.RemoveRange(tokens);
        await db.SaveChangesAsync(ct);

        log.LogWarning("Recaps {Year} purged: {Recaps} recaps, {Community} community rows, {Tokens} link tokens.",
            year, recaps.Count, community.Count, tokens.Count);
        return (recaps.Count, community.Count, tokens.Count);
    }

    // ── a member's own recap ────────────────────────────────────────────────

    public sealed record CardInfo(string Type, string Id, bool Public);

    public sealed record MyRecap(int Year, JsonNode? Community, JsonObject? Recap, string? ShareId, IReadOnlyList<CardInfo> Cards);

    // Recap is null for a reader who never wrote: they get the community-only version.
    public async Task<MyRecap> MeAsync(long userId, CancellationToken ct)
    {
        var year = await CurrentYearAsync(ct);
        var community = await db.RecapCommunities.FirstOrDefaultAsync(c => c.Year == year, ct);
        var row = await db.Recaps.Include(r => r.Cards)
            .FirstOrDefaultAsync(r => r.Year == year && r.UserTgId == userId, ct);

        var sanitized = row is null ? null : RecapCards.Sanitize(row.Payload, await OptedOutAsync(ct));
        return new MyRecap(
            year,
            community is null ? null : JsonNode.Parse(community.Payload),
            sanitized,
            row?.ShareId,
            row is null ? [] : CardsOf(row));
    }

    public enum ShareResult { Saved, NoRecap, UnknownCard }

    public async Task<(ShareResult Result, MyRecap? Recap)> SetPublicCardsAsync(
        long userId, IReadOnlyList<string> cards, CancellationToken ct)
    {
        if (cards.Any(c => !RecapCards.IsCardType(c))) return (ShareResult.UnknownCard, null);

        var year = await CurrentYearAsync(ct);
        var row = await db.Recaps.FirstOrDefaultAsync(r => r.Year == year && r.UserTgId == userId, ct);
        if (row is null) return (ShareResult.NoRecap, null);

        // Canonical order, no duplicates: the stored list is a set, whatever order the
        // site happened to send it in.
        row.PublicCards = [.. RecapCards.CardTypes.Where(cards.Contains)];
        row.UpdatedAt = DateTimeOffset.UtcNow;
        await db.SaveChangesAsync(ct);

        log.LogInformation("Recap sharing changed: {Count} public cards.", row.PublicCards.Count);
        return (ShareResult.Saved, await MeAsync(userId, ct));
    }

    // ── shared links ────────────────────────────────────────────────────────

    public sealed record SharedRecap(int Year, string? FirstName, string? Archetype, JsonObject Cards);

    public async Task<SharedRecap?> SharedAsync(string shareId, CancellationToken ct)
    {
        var row = await FindByShareIdAsync(shareId, ct);
        if (row is null) return null;

        var sanitized = RecapCards.Sanitize(row.Payload, await OptedOutAsync(ct));
        JsonNode? community = null;
        if (row.PublicCards.Contains("community"))
        {
            var c = await db.RecapCommunities.FirstOrDefaultAsync(x => x.Year == row.Year, ct);
            community = c is null ? null : JsonNode.Parse(c.Payload);
        }

        return new SharedRecap(
            row.Year,
            RecapCards.StringOf(sanitized["first_name"]),
            RecapCards.StringOf(sanitized["archetype"]),
            RecapCards.SharedCards(sanitized, community, row.PublicCards));
    }

    public async Task<Recap?> FindByShareIdAsync(string shareId, CancellationToken ct)
    {
        // Shape check before the query: anything that is not one of our ids is a miss.
        if (!RecapCards.IsIdShape(shareId, ShareIdLength)) return null;
        return await db.Recaps.FirstOrDefaultAsync(r => r.ShareId == shareId, ct);
    }

    public sealed record SharedCard(int Year, string Type, string? FirstName, string? Archetype, JsonNode? Data);

    // One card by its own id. Null for an unknown id and for a card that is not public –
    // the same null, so a caller cannot tell a private card from one that does not exist.
    public async Task<SharedCard?> CardAsync(string cardId, CancellationToken ct)
    {
        if (!RecapCards.IsIdShape(cardId, RecapCards.CardIdLength)) return null;
        var card = await db.RecapCards.Include(c => c.Recap).FirstOrDefaultAsync(c => c.Id == cardId, ct);
        if (card?.Recap is not { } row || !row.PublicCards.Contains(card.Type) || !RecapCards.IsCardType(card.Type))
            return null;

        var sanitized = RecapCards.Sanitize(row.Payload, await OptedOutAsync(ct));
        JsonNode? community = null;
        if (card.Type == "community")
        {
            var c = await db.RecapCommunities.FirstOrDefaultAsync(x => x.Year == row.Year, ct);
            community = c is null ? null : JsonNode.Parse(c.Payload);
        }

        return new SharedCard(
            row.Year,
            card.Type,
            RecapCards.StringOf(sanitized["first_name"]),
            RecapCards.StringOf(sanitized["archetype"]),
            RecapCards.CardData(card.Type, sanitized, community));
    }

    // ── the browser link ────────────────────────────────────────────────────

    // A fresh token per /itogi. Only its hash is stored. Expired tokens of anyone are
    // swept here, so the table never grows past the tokens that still work.
    public async Task<string> IssueLinkTokenAsync(long userId, CancellationToken ct)
    {
        var now = DateTimeOffset.UtcNow;
        var expired = await db.RecapLinkTokens.Where(t => t.ExpiresAt <= now).ToListAsync(ct);
        db.RecapLinkTokens.RemoveRange(expired);

        var token = RecapAuth.NewLinkToken();
        db.RecapLinkTokens.Add(new RecapLinkToken
        {
            TokenHash = RecapAuth.HashLinkToken(token),
            UserTgId = userId,
            ExpiresAt = now + RecapAuth.LinkLifetime,
            CreatedAt = now,
        });
        await db.SaveChangesAsync(ct);
        return token;
    }

    // The member a link token belongs to, or null: unknown, expired, revoked by
    // `/itogi off` or purged – all the same null.
    public async Task<long?> ResolveLinkTokenAsync(string? token, CancellationToken ct)
    {
        if (!RecapAuth.IsLinkTokenShape(token)) return null;
        var hash = RecapAuth.HashLinkToken(token!);
        var row = await db.RecapLinkTokens.FirstOrDefaultAsync(t => t.TokenHash == hash, ct);
        return row is not null && row.ExpiresAt > DateTimeOffset.UtcNow ? row.UserTgId : null;
    }

    // ── /itogi off | on ─────────────────────────────────────────────────────

    // Returns how many recap rows were deleted. Their card ids go with them, and so do the
    // member's browser link tokens. Idempotent: a second `/itogi off` is a no-op.
    public async Task<int> OptOutAsync(long userId, CancellationToken ct)
    {
        if (!await db.RecapOptOuts.AnyAsync(o => o.UserTgId == userId, ct))
            db.RecapOptOuts.Add(new RecapOptOut { UserTgId = userId, CreatedAt = DateTimeOffset.UtcNow });

        var rows = await db.Recaps.Include(r => r.Cards).Where(r => r.UserTgId == userId).ToListAsync(ct);
        db.Recaps.RemoveRange(rows);
        db.RecapLinkTokens.RemoveRange(await db.RecapLinkTokens.Where(t => t.UserTgId == userId).ToListAsync(ct));
        await db.SaveChangesAsync(ct);

        log.LogInformation("Recap opt-out recorded: {Deleted} recap rows deleted.", rows.Count);
        return rows.Count;
    }

    // The recap itself does not come back here – the payload is gone. It returns with the
    // next upload, which no longer skips this member.
    public async Task<bool> OptInAsync(long userId, CancellationToken ct)
    {
        var row = await db.RecapOptOuts.FirstOrDefaultAsync(o => o.UserTgId == userId, ct);
        if (row is null) return false;

        db.RecapOptOuts.Remove(row);
        await db.SaveChangesAsync(ct);
        log.LogInformation("Recap opt-out withdrawn.");
        return true;
    }

    // ── helpers ─────────────────────────────────────────────────────────────

    // The latest uploaded year, or the configured one before any upload.
    private async Task<int> CurrentYearAsync(CancellationToken ct) =>
        await db.RecapCommunities.Select(c => (int?)c.Year).MaxAsync(ct) ?? Options.Year;

    private async Task<HashSet<long>> OptedOutAsync(CancellationToken ct) =>
        [.. await db.RecapOptOuts.Select(o => o.UserTgId).ToListAsync(ct)];

    private async Task<string> NewShareIdAsync(HashSet<string> taken, CancellationToken ct)
    {
        // 62^10 ≈ 8·10^17: a collision is not expected in this table's lifetime, but the
        // index is unique, so check anyway rather than fail the whole upload on one.
        while (true)
        {
            var id = RandomNumberGenerator.GetString(RecapCards.IdAlphabet, ShareIdLength);
            if (!taken.Contains(id) && !await db.Recaps.AnyAsync(r => r.ShareId == id, ct)) return id;
        }
    }

    // One random id per shareable card type, for the types this recap does not have yet.
    // Ids already issued are never changed: a card link stays valid across re-uploads.
    private static void AddMissingCards(Recap row, HashSet<string> taken)
    {
        foreach (var type in RecapCards.CardTypes)
        {
            if (row.Cards.Any(c => c.Type == type)) continue;
            string id;
            do id = RecapCards.NewCardId(); while (!taken.Add(id));   // 62^12: a retry is theoretical
            row.Cards.Add(new RecapCard { Id = id, Type = type });
        }
    }

    // The member's cards in the site's order, each with its id and whether it is public.
    private static IReadOnlyList<CardInfo> CardsOf(Recap row) =>
    [
        .. RecapCards.CardTypes
            .Select(type => row.Cards.FirstOrDefault(c => c.Type == type))
            .OfType<RecapCard>()
            .Select(c => new CardInfo(c.Type, c.Id, row.PublicCards.Contains(c.Type))),
    ];
}
