using System.Buffers.Text;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using TeamleadsBackend.Data;
using TeamleadsBackend.Settings;
using TeamleadsBackend.Telegram;

namespace TeamleadsBackend.Access;

// Access to the paywalled meetup reports.
//
//   1. A member sends /access to the bot (or taps «Получить доступ» on a report page, which
//      deep-links to /start access). The bot checks they are in the community chat
//      (tg.community_chat_id); anyone else is refused before an admin is bothered.
//   2. A card with ✅ / 🚫 goes to the admin chat.
//   3. ✅ issues a one-time link token and DMs the member a button to
//      <site>/access/#t=<token>. The token is 32 random bytes; only its SHA-256 is stored, and
//      it is sent straight from the webhook rather than through the outbox, because the outbox
//      keeps message text in a column and a link sitting there in plain text would undo the
//      hashing.
//   4. The site posts the token to /api/access/redeem. The row is deleted on the spot, so the
//      link works once; it also dies unused after LinkLifetime. Redeeming creates a session:
//      another random token, hashed the same way, handed to the browser as an HttpOnly cookie
//      for SessionLifetime.
//
// Logs never carry telegram ids, names or tokens: an access list in a log file is a
// membership list.
public sealed class AccessService(
    AppDbContext db,
    IChatSender chat,
    Outbox outbox,
    SettingsService settings,
    TelegramClient tg,
    IOptions<AccessOptions> options,
    ILogger<AccessService> log)
{
    public static readonly TimeSpan LinkLifetime = TimeSpan.FromMinutes(30);
    public static readonly TimeSpan SessionLifetime = TimeSpan.FromDays(2);
    public const int TokenLength = 43;   // base64url of 32 bytes

    private static readonly TimeSpan AlmatyOffset = TimeSpan.FromHours(5);
    private const string IdAlphabet = "ABCDEFGHJKLMNPQRSTUVWXYZ23456789";

    public AccessOptions Options => options.Value;

    public enum RequestOutcome { Created, AlreadyPending, NotMember, CheckFailed, NotConfigured }

    // ── request ─────────────────────────────────────────────────────────────

    public async Task<RequestOutcome> RequestAsync(long userId, string displayName, CancellationToken ct)
    {
        var community = await settings.GetLongAsync("tg.community_chat_id", ct);
        var admin = await settings.GetLongAsync("tg.admin_chat_id", ct);
        if (community == 0 || admin == 0)
        {
            log.LogWarning("Access request refused: tg.community_chat_id or tg.admin_chat_id is not set.");
            return RequestOutcome.NotConfigured;
        }

        // Asked every time, not cached: someone who left the chat yesterday must not get in today.
        var member = await tg.IsChatMemberAsync(community, userId, ct);
        if (member is null)
        {
            log.LogWarning("Access request: membership check failed.");
            return RequestOutcome.CheckFailed;
        }
        if (member is false)
        {
            log.LogInformation("Access request refused: not a community member.");
            return RequestOutcome.NotMember;
        }

        if (await db.AccessRequests.AnyAsync(r => r.UserTgId == userId && r.Status == "pending", ct))
        {
            log.LogInformation("Access request: one is already pending for this member.");
            return RequestOutcome.AlreadyPending;
        }

        var row = new AccessRequest
        {
            PublicId = await NewPublicIdAsync(ct),
            UserTgId = userId,
            DisplayName = Truncate(displayName.Trim(), 200),
            Status = "pending",
            CreatedAt = DateTimeOffset.UtcNow,
        };
        db.AccessRequests.Add(row);
        await db.SaveChangesAsync(ct);

        // The card holds no secret, so it can go through the outbox and survive an outage.
        await outbox.EnqueueAsync("access_card", 0, CardText(row), PendingKeyboard(row.PublicId),
            relatedKind: "access", relatedKey: row.PublicId, chatSetting: "tg.admin_chat_id", ct: ct);

        log.LogInformation("Access request {PublicId} created.", row.PublicId);
        return RequestOutcome.Created;
    }

    public Task<AccessRequest?> FindAsync(string publicId, CancellationToken ct) =>
        db.AccessRequests.FirstOrDefaultAsync(r => r.PublicId == publicId, ct);

    // ── decisions ───────────────────────────────────────────────────────────

    // Idempotent: a second tap on a decided request changes nothing.
    public async Task<string> ApproveAsync(AccessRequest row, long byTgId, CancellationToken ct)
    {
        if (row.Status != "pending") return $"Уже {StatusRu(row.Status)}.";

        var token = NewToken();
        var now = DateTimeOffset.UtcNow;
        await PurgeExpiredAsync(now, ct);
        var link = new AccessLinkToken
        {
            TokenHash = Hash(token),
            UserTgId = row.UserTgId,
            CreatedAt = now,
            ExpiresAt = now + LinkLifetime,
        };
        db.AccessLinkTokens.Add(link);
        await db.SaveChangesAsync(ct);

        var keyboard = JsonSerializer.Serialize(new
        {
            inline_keyboard = new object[][]
            {
                [new { text = "Открыть отчеты", url = $"{Options.SiteUrl}/access/#t={token}" }],
            },
        });
        var sent = await chat.SendMessageAsync(new ChatMessage(row.UserTgId, LinkText, keyboard, DisablePreview: true), ct);
        if (!sent.Ok)
        {
            // Most often the member has blocked the bot. Keep the request pending and the
            // buttons live, so the admin can approve again once they are back.
            db.AccessLinkTokens.Remove(link);
            await db.SaveChangesAsync(ct);
            log.LogWarning("Access {PublicId}: the link could not be delivered: {Error}", row.PublicId, sent.Error);
            await UpdateCardAsync(row, $"{CardText(row)}\n\n⚠️ Ссылка не доставлена: {sent.Error}", PendingKeyboard(row.PublicId), ct);
            return $"Не отправилось: {sent.Error}";
        }

        row.Status = "approved";
        row.DecidedAt = now;
        row.DecidedByTgId = byTgId;
        await db.SaveChangesAsync(ct);

        log.LogInformation("Access {PublicId} approved; one-time link sent.", row.PublicId);
        await UpdateCardAsync(row, $"✅ Доступ выдан · {row.PublicId}\n{row.DisplayName}", null, ct);
        return "Ссылка отправлена.";
    }

    public async Task<string> RejectAsync(AccessRequest row, long byTgId, CancellationToken ct)
    {
        if (row.Status != "pending") return $"Уже {StatusRu(row.Status)}.";

        row.Status = "rejected";
        row.DecidedAt = DateTimeOffset.UtcNow;
        row.DecidedByTgId = byTgId;
        await db.SaveChangesAsync(ct);

        // Nothing secret in it, so the outbox may keep and retry it.
        await outbox.EnqueueAsync("access_rejected", row.UserTgId,
            "Запрос доступа к отчетам встреч отклонен. Если это ошибка, напишите админам чата.", ct: ct);

        log.LogInformation("Access {PublicId} rejected.", row.PublicId);
        await UpdateCardAsync(row, $"🚫 Отклонено · {row.PublicId}\n{row.DisplayName}", null, ct);
        return "Отклонено.";
    }

    // ── link → session ──────────────────────────────────────────────────────

    // Null for every failure – wrong shape, unknown, already used, expired – so a caller
    // probing tokens learns nothing from the difference.
    public async Task<(string Token, DateTimeOffset ExpiresAt)?> RedeemAsync(string? linkToken, CancellationToken ct)
    {
        if (!IsTokenShape(linkToken)) return null;

        var hash = Hash(linkToken!);
        var row = await db.AccessLinkTokens.FirstOrDefaultAsync(t => t.TokenHash == hash, ct);
        if (row is null) return null;

        var now = DateTimeOffset.UtcNow;
        db.AccessLinkTokens.Remove(row);
        if (row.ExpiresAt <= now)
        {
            await db.SaveChangesAsync(ct);
            log.LogInformation("Access link redeemed too late; discarded.");
            return null;
        }

        var session = NewToken();
        var expires = now + SessionLifetime;
        db.AccessSessions.Add(new AccessSession
        {
            TokenHash = Hash(session),
            UserTgId = row.UserTgId,
            CreatedAt = now,
            ExpiresAt = expires,
        });

        try
        {
            // The delete and the insert are one SaveChanges. Two browsers opening the same
            // link at once both load the row, but only one delete affects it: the other gets a
            // concurrency exception and no session.
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateConcurrencyException)
        {
            log.LogInformation("Access link opened twice at once; the second open was refused.");
            return null;
        }

        log.LogInformation("Access link redeemed; session opened for {Hours}h.", SessionLifetime.TotalHours);
        return (session, expires);
    }

    public async Task<DateTimeOffset?> SessionExpiryAsync(string? sessionToken, CancellationToken ct)
    {
        if (!IsTokenShape(sessionToken)) return null;
        var hash = Hash(sessionToken!);
        var now = DateTimeOffset.UtcNow;
        var row = await db.AccessSessions.AsNoTracking().FirstOrDefaultAsync(s => s.TokenHash == hash, ct);
        return row is not null && row.ExpiresAt > now ? row.ExpiresAt : null;
    }

    public async Task EndSessionAsync(string? sessionToken, CancellationToken ct)
    {
        if (!IsTokenShape(sessionToken)) return;
        var hash = Hash(sessionToken!);
        var row = await db.AccessSessions.FirstOrDefaultAsync(s => s.TokenHash == hash, ct);
        if (row is null) return;
        db.AccessSessions.Remove(row);
        await db.SaveChangesAsync(ct);
    }

    private async Task PurgeExpiredAsync(DateTimeOffset now, CancellationToken ct)
    {
        foreach (var t in await db.AccessLinkTokens.Where(t => t.ExpiresAt <= now).ToListAsync(ct)) db.Remove(t);
        foreach (var s in await db.AccessSessions.Where(s => s.ExpiresAt <= now).ToListAsync(ct)) db.Remove(s);
    }

    // ── tokens ──────────────────────────────────────────────────────────────

    public static string NewToken() => Base64Url.EncodeToString(RandomNumberGenerator.GetBytes(32));

    public static string Hash(string token) =>
        Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(token)));

    public static bool IsTokenShape(string? token) =>
        token is { Length: TokenLength } && token.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_');

    // ── rendering ───────────────────────────────────────────────────────────

    public const string LinkText = """
        Доступ к отчетам встреч одобрен.

        Ссылка ниже одноразовая и действует 30 минут. Откройте ее в браузере, где будете читать: после входа отчеты открыты 2 дня. Дальше – снова /access.
        Не пересылайте ссылку: она сработает только один раз.
        """;

    private async Task UpdateCardAsync(AccessRequest row, string text, string? keyboardJson, CancellationToken ct)
    {
        if (row.AdminMessageId is not { } messageId) return;
        var adminChat = await settings.GetLongAsync("tg.admin_chat_id", ct);
        if (adminChat == 0) return;
        await chat.EditMessageTextAsync(new ChatEdit(adminChat, messageId, text, keyboardJson), ct);
    }

    private static string CardText(AccessRequest row)
    {
        var when = row.CreatedAt.ToOffset(AlmatyOffset).ToString("dd.MM HH:mm");
        return $"""
            🔑 Запрос доступа к отчетам · {row.PublicId}
            {row.DisplayName}
            id: {row.UserTgId} · в чате: да · {when}
            """;
    }

    private static string PendingKeyboard(string publicId) => JsonSerializer.Serialize(new
    {
        inline_keyboard = new[]
        {
            new[]
            {
                new { text = "✅ Одобрить", callback_data = $"access:ok:{publicId}" },
                new { text = "🚫 Отклонить", callback_data = $"access:no:{publicId}" },
            },
        },
    });

    public static string StatusRu(string status) => status switch
    {
        "pending" => "на рассмотрении",
        "approved" => "одобрено",
        "rejected" => "отклонено",
        _ => status,
    };

    private async Task<string> NewPublicIdAsync(CancellationToken ct)
    {
        for (var attempt = 0; attempt < 5; attempt++)
        {
            var id = RandomId(6);
            if (!await db.AccessRequests.AnyAsync(r => r.PublicId == id, ct)) return id;
        }
        return RandomId(10);
    }

    private static string RandomId(int length)
    {
        var chars = new char[length];
        for (var i = 0; i < length; i++)
            chars[i] = IdAlphabet[RandomNumberGenerator.GetInt32(IdAlphabet.Length)];
        return new string(chars);
    }

    private static string Truncate(string s, int max) => s.Length <= max ? s : s[..max];
}

// ACCESS_SITE_URL (default https://teamleads.kz): where /access/ lives, without a trailing slash.
public sealed class AccessOptions
{
    public string SiteUrl { get; init; } = "https://teamleads.kz";

    public static AccessOptions FromConfiguration(IConfiguration cfg) => new()
    {
        SiteUrl = (string.IsNullOrWhiteSpace(cfg["ACCESS_SITE_URL"]) ? "https://teamleads.kz" : cfg["ACCESS_SITE_URL"]!).TrimEnd('/'),
    };
}
