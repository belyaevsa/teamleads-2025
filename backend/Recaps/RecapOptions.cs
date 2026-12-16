namespace TeamleadsBackend.Recaps;

// «Итоги» settings, flat env vars like TelegramOptions (see backend.env.example).
//
// SiteUrl is where the recap site lives – the Mini App, the browser link and the link
// preview all point there. The browser link needs no key: its token is random and looked
// up by hash in RecapLinkTokens (see RecapAuth).
public sealed class RecapOptions
{
    public const string DefaultSiteUrl = "https://2026.teamleads.kz";

    public string SiteUrl { get; init; } = DefaultSiteUrl;

    // The year /api/recap/me answers for when nothing has been uploaded yet. Once a year
    // is uploaded, the latest uploaded one wins.
    public int Year { get; init; } = 2026;

    public static RecapOptions FromConfiguration(IConfiguration cfg) => new()
    {
        SiteUrl = (string.IsNullOrWhiteSpace(cfg["RECAP_SITE_URL"]) ? DefaultSiteUrl : cfg["RECAP_SITE_URL"]!).TrimEnd('/'),
        Year = int.TryParse(cfg["RECAP_YEAR"], out var y) ? y : 2026,
    };
}
