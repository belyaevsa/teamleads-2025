using TeamleadsBackend.Recaps;
using TeamleadsBackend.Tests.Support;
using Xunit;

namespace TeamleadsBackend.Tests;

// The two ways a member proves who they are to /api/recap/me. Each answer is a user id
// or nothing – the endpoint turns nothing into one indistinguishable 401.
public class RecapAuthTests
{
    private const string Bot = "TEST:token";
    private static readonly DateTimeOffset Now = DateTimeOffset.UtcNow;

    // ── Mini App initData ───────────────────────────────────────────────────

    [Fact]
    public void Valid_init_data_yields_the_user_id_from_the_user_field()
    {
        var initData = InitData.Signed(424242, Now.AddMinutes(-5));

        Assert.Equal(424242, RecapAuth.ValidateInitData(initData, Bot, Now));
    }

    // The attack this exists to stop: someone edits the user id to read another member's recap.
    [Fact]
    public void Init_data_with_a_swapped_user_is_refused()
    {
        var initData = InitData.Signed(424242, Now.AddMinutes(-5))
            .Replace(Uri.EscapeDataString("\"id\":424242"), Uri.EscapeDataString("\"id\":777"));

        Assert.Contains("777", Uri.UnescapeDataString(initData));
        Assert.Null(RecapAuth.ValidateInitData(initData, Bot, Now));
    }

    [Fact]
    public void Init_data_with_a_tampered_hash_is_refused()
    {
        var initData = InitData.Signed(424242, Now.AddMinutes(-5));
        var hashAt = initData.IndexOf("hash=", StringComparison.Ordinal) + 5;
        var flipped = initData[hashAt] == 'a' ? 'b' : 'a';
        var tampered = string.Concat(initData.AsSpan(0, hashAt), flipped.ToString(), initData.AsSpan(hashAt + 1));

        Assert.Null(RecapAuth.ValidateInitData(tampered, Bot, Now));
    }

    // Signed by another bot: the secret key is derived from the token, so it cannot verify.
    [Fact]
    public void Init_data_signed_for_another_bot_is_refused()
    {
        var initData = InitData.Signed(424242, Now.AddMinutes(-5), botToken: "OTHER:token");

        Assert.Null(RecapAuth.ValidateInitData(initData, Bot, Now));
    }

    // A captured initData must not work forever.
    [Fact]
    public void Init_data_older_than_a_day_is_refused()
    {
        var initData = InitData.Signed(424242, Now.AddHours(-25));

        Assert.Null(RecapAuth.ValidateInitData(initData, Bot, Now));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("garbage")]
    [InlineData("auth_date=1&user=%7B%7D")]
    [InlineData("hash=zz&auth_date=1")]
    public void Malformed_init_data_is_refused(string? initData)
    {
        Assert.Null(RecapAuth.ValidateInitData(initData, Bot, Now));
    }

    [Fact]
    public void Without_a_bot_token_nothing_validates()
    {
        Assert.Null(RecapAuth.ValidateInitData(InitData.Signed(424242, Now), null, Now));
    }

    // ── browser link token ──────────────────────────────────────────────────
    // Issuing, lookup, expiry and revocation need the database: RecapEndpointsTests.

    // The token is 32 random bytes and nothing else: no user id, no expiry, no signature
    // that anything could be parsed out of.
    [Fact]
    public void A_link_token_is_random_bytes_with_nothing_inside()
    {
        var tokens = Enumerable.Range(0, 50).Select(_ => RecapAuth.NewLinkToken()).ToList();

        Assert.Equal(50, tokens.Distinct().Count());
        foreach (var token in tokens)
        {
            Assert.Equal(RecapAuth.LinkTokenLength, token.Length);
            Assert.Matches("^[A-Za-z0-9_-]{43}$", token);
            Assert.DoesNotContain('.', token);
            var bytes = System.Buffers.Text.Base64Url.DecodeFromChars(token);
            Assert.Equal(32, bytes.Length);
            // Not text with an id in it: random bytes are not valid UTF-8 digits and dots.
            Assert.DoesNotMatch(@"^\d+(\.\d+)?$", System.Text.Encoding.UTF8.GetString(bytes));
        }
    }

    [Fact]
    public void Only_the_hash_of_a_token_is_stored_and_it_reveals_nothing()
    {
        var token = RecapAuth.NewLinkToken();
        var hash = RecapAuth.HashLinkToken(token);

        Assert.Matches("^[0-9a-f]{64}$", hash);
        Assert.Equal(hash, RecapAuth.HashLinkToken(token));
        Assert.NotEqual(hash, RecapAuth.HashLinkToken(RecapAuth.NewLinkToken()));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("abc")]
    [InlineData("NDI0MjQyLjE3OTk5OTk5OTk.c2lnbmF0dXJl")]                // the old <userId.expiry>.<sig> shape
    [InlineData("!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!")]          // right length, wrong alphabet
    public void Malformed_link_tokens_are_not_even_looked_up(string? token)
    {
        Assert.False(RecapAuth.IsLinkTokenShape(token));
    }
}
