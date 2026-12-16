using System.Security.Cryptography;
using System.Text;

namespace TeamleadsBackend.Tests.Support;

// Builds a Mini App initData string the way Telegram signs it, independently of
// RecapAuth – so a test that passes is two implementations of the documented algorithm
// agreeing, not one implementation agreeing with itself.
//
// https://core.telegram.org/bots/webapps#validating-data-received-via-the-mini-app
public static class InitData
{
    public static string Signed(long userId, DateTimeOffset authDate, string botToken = "TEST:token",
        string firstName = "Айгуль")
    {
        var fields = new SortedDictionary<string, string>(StringComparer.Ordinal)
        {
            ["auth_date"] = authDate.ToUnixTimeSeconds().ToString(),
            ["query_id"] = "AAHdF6IQAAAAAN0XohDhrOrc",
            ["user"] = $$"""{"id":{{userId}},"first_name":"{{firstName}}","language_code":"ru"}""",
            // Bot API 8.0's third-party signature. It is part of the check string – only
            // `hash` is left out – so including it here keeps the test honest about that.
            ["signature"] = "c2lnbmF0dXJl",
        };

        var checkString = string.Join('\n', fields.Select(f => $"{f.Key}={f.Value}"));
        var secret = HMACSHA256.HashData(Encoding.UTF8.GetBytes("WebAppData"), Encoding.UTF8.GetBytes(botToken));
        var hash = Convert.ToHexStringLower(HMACSHA256.HashData(secret, Encoding.UTF8.GetBytes(checkString)));

        return string.Join('&', fields.Select(f => $"{f.Key}={Uri.EscapeDataString(f.Value)}"))
            + $"&hash={hash}";
    }
}
