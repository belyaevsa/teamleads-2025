using System.Buffers.Text;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.WebUtilities;

namespace TeamleadsBackend.Recaps;

// Who is asking for their own recap. Two proofs:
//
//  · Telegram Mini App initData – Telegram signs it with a key derived from the bot token,
//    so a valid one proves the request comes from that Telegram user, inside our bot.
//  · A random link token – what `/itogi` puts in the «Открыть в браузере» button, for
//    people who want the recap on a desktop. Stored hashed, valid 30 days.
//
// Both resolve to the user id or null. No reason is returned on purpose: the endpoint answers
// every failure with the same 401, and a caller probing tokens learns nothing from it.
public static class RecapAuth
{
    public static readonly TimeSpan InitDataMaxAge = TimeSpan.FromHours(24);
    public static readonly TimeSpan LinkLifetime = TimeSpan.FromDays(30);

    // DateTimeOffset.FromUnixTimeSeconds throws past year 9999, so initData's auth_date is
    // range-checked before it is trusted.
    private const long MaxUnixSeconds = 253402300799;

    // A little slack for a phone whose clock runs ahead of ours.
    private static readonly TimeSpan ClockSkew = TimeSpan.FromMinutes(5);

    // ── Mini App initData ───────────────────────────────────────────────────
    // https://core.telegram.org/bots/webapps#validating-data-received-via-the-mini-app
    //
    //   data_check_string = every field except `hash`, as key=value with the value
    //                       URL-decoded, sorted by key, joined with '\n'
    //   secret_key        = HMAC_SHA256(key: "WebAppData", message: bot_token)
    //   hash              = hex(HMAC_SHA256(key: secret_key, message: data_check_string))
    //
    // `signature` (the Ed25519 one for third parties) stays IN the check string – only
    // `hash` is excluded.
    public static long? ValidateInitData(string? initData, string? botToken, DateTimeOffset now)
    {
        if (string.IsNullOrWhiteSpace(initData) || string.IsNullOrWhiteSpace(botToken)) return null;
        if (initData.Length > 8192) return null;

        Dictionary<string, Microsoft.Extensions.Primitives.StringValues> fields;
        try
        {
            fields = QueryHelpers.ParseQuery(initData);
        }
        catch (Exception)
        {
            return null;
        }

        // A repeated key is not something Telegram sends, and it makes "the value" ambiguous.
        if (fields.Values.Any(v => v.Count != 1)) return null;
        if (!fields.TryGetValue("hash", out var hashValue)) return null;

        var checkString = string.Join('\n', fields
            .Where(f => f.Key != "hash")
            .OrderBy(f => f.Key, StringComparer.Ordinal)
            .Select(f => $"{f.Key}={f.Value}"));

        var secret = HMACSHA256.HashData(Encoding.UTF8.GetBytes("WebAppData"), Encoding.UTF8.GetBytes(botToken));
        var expected = HMACSHA256.HashData(secret, Encoding.UTF8.GetBytes(checkString));

        byte[] provided;
        try
        {
            provided = Convert.FromHexString(hashValue.ToString());
        }
        catch (FormatException)
        {
            return null;
        }
        if (!CryptographicOperations.FixedTimeEquals(provided, expected)) return null;

        // Signed, but is it fresh? A captured initData must not work forever.
        if (!fields.TryGetValue("auth_date", out var authDateValue)
            || !long.TryParse(authDateValue.ToString(), out var authUnix)
            || authUnix is < 0 or > MaxUnixSeconds)
            return null;
        var authDate = DateTimeOffset.FromUnixTimeSeconds(authUnix);
        if (authDate < now - InitDataMaxAge || authDate > now + ClockSkew) return null;

        if (!fields.TryGetValue("user", out var userValue)) return null;
        try
        {
            using var user = JsonDocument.Parse(userValue.ToString());
            return user.RootElement.TryGetProperty("id", out var id) && id.TryGetInt64(out var userId) && userId > 0
                ? userId
                : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    // ── browser link token ──────────────────────────────────────────────────
    //
    //   token = base64url(32 random bytes)          43 chars, nothing inside it
    //   stored: hex(SHA-256(token)) → user id, expiry (RecapLinkTokens)
    //
    // The token carries no user id, no expiry and no signature: it is a random key into a
    // table, so reading it tells nobody anything, and the table alone (hashes only) opens
    // nothing. It travels in the URL fragment (#t=…), so it never reaches a server log on
    // its way to the site; the site posts it back to /api/recap/me. Issuing and lookup are
    // in RecapService – they need the database.
    public const int LinkTokenLength = 43;

    public static string NewLinkToken() => Base64Url.EncodeToString(RandomNumberGenerator.GetBytes(32));

    public static string HashLinkToken(string token) =>
        Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(token)));

    // Shape check before any query: anything that is not one of our tokens is a miss.
    public static bool IsLinkTokenShape(string? token) =>
        token is { Length: LinkTokenLength } && token.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_');
}
