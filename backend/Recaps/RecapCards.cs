using System.Net;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace TeamleadsBackend.Recaps;

// Everything the backend does to a recap payload on its way out. Pure functions over
// JsonNode, so they are tested without a host.
//
// The payload is treated as opaque except for the handful of fields named here. Anything
// the batch script adds later passes through to the member's own /me untouched, and never
// reaches a shared link unless a card below maps it.
public static class RecapCards
{
    // The card types the site can mark public, in the order the site shows them. "people" is
    // deliberately absent: it names other members, and opting out covers someone's own recap,
    // not a public link. It is shown on /me only, can never be shared and has no card id.
    public static readonly IReadOnlyList<string> CardTypes =
        ["cover", "voice", "rhythm", "topics", "thread", "trace", "archetype", "community", "summary"];

    private static readonly HashSet<string> CardTypeSet = [.. CardTypes];

    public static bool IsCardType(string type) => CardTypeSet.Contains(type);

    // Card ids and share ids: random, from RandomNumberGenerator, nothing derived from the
    // member. The lengths differ (12 vs 10), so /r/{id} tells them apart without a lookup,
    // and both fit nginx's ^/r/([A-Za-z0-9_-]{6,32})/?$.
    public const string IdAlphabet = "ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789";
    public const int CardIdLength = 12;

    public static string NewCardId() => RandomNumberGenerator.GetString(IdAlphabet, CardIdLength);

    public static bool IsIdShape(string? id, int length) => id is not null && id.Length == length && id.All(IdAlphabet.Contains);

    // A copy of the payload safe to hand to a browser:
    //  · people[] loses everyone who opted out – they asked not to appear on other people's
    //    cards, and the payload was computed before they asked;
    //  · every `user_tgid`, at any depth, is removed. Only people[] carries one today, but a
    //    telegram id is the one thing in here that identifies someone outside the chat, so
    //    the rule is "none leave", not "none leave from people[]".
    public static JsonObject Sanitize(string payloadJson, IReadOnlySet<long> optedOut)
    {
        var node = JsonNode.Parse(payloadJson) as JsonObject ?? [];

        if (node["people"] is JsonArray people)
        {
            for (var i = people.Count - 1; i >= 0; i--)
            {
                if (TgIdOf(people[i]) is { } id && optedOut.Contains(id))
                    people.RemoveAt(i);
            }
        }

        StripTgIds(node);
        return node;
    }

    // What /api/recap/shared/{shareId} shows under `cards`: the public cards and nothing
    // else. Built from an already sanitized payload. A card whose data is missing comes out
    // as null rather than being dropped, so the site can tell "not shared" from "nothing
    // to show".
    public static JsonObject SharedCards(JsonObject sanitized, JsonNode? community, IEnumerable<string> publicCards)
    {
        var cards = new JsonObject();
        foreach (var type in publicCards.Where(IsCardType).Distinct())
            cards[type] = CardData(type, sanitized, community);
        return cards;
    }

    // One card's data, as a shared link shows it. The caller checks the card is public.
    public static JsonNode? CardData(string type, JsonObject sanitized, JsonNode? community) =>
        type switch
        {
            "cover" => new JsonObject
            {
                ["first_name"] = Clone(sanitized["first_name"]),
                ["member_since"] = Clone(sanitized["member_since"]),
            },
            "voice" => Clone(sanitized["voice"]),
            "rhythm" => Clone(sanitized["rhythm"]),
            "topics" => Clone(sanitized["topics"]),
            "thread" => Clone(sanitized["top_thread"]),
            "trace" => Clone(sanitized["trace"]),
            "archetype" => Clone(sanitized["archetype"]),
            "community" => Clone(community),
            "summary" => Summary(sanitized),
            _ => null,
        };

    // The collage card: four numbers, nothing that is not already on another card.
    private static JsonObject Summary(JsonObject p)
    {
        var summary = new JsonObject
        {
            ["archetype"] = Clone(p["archetype"]),
            ["messages"] = Clone(p["voice"]?["messages"]),
            ["active_days"] = Clone(p["voice"]?["active_days"]),
        };
        if (p["topics"]?["top"] is JsonArray { Count: > 0 } top && top[0]?["title"] is { } title)
            summary["top_topic"] = Clone(title);
        return summary;
    }

    public static string? StringOf(JsonNode? node) =>
        node is JsonValue v && v.TryGetValue<string>(out var s) ? s : null;

    // ── link preview ────────────────────────────────────────────────────────

    public static string ArchetypeSlug(string? archetype) => archetype switch
    {
        "Ветеран" => "veteran",
        "Хаб" => "hub",
        "Спрашивающий" => "asker",
        "Библиотекарь" => "librarian",
        "Мудрец" => "sage",
        "Эксперт" => "expert",
        "Новичок года" => "rookie",
        "Собеседник" => "companion",
        "Точный выстрел" => "sniper",
        "Новый голос" => "new-voice",
        "Тихий голос" => "quiet-voice",
        _ => "community",
    };

    // What people see instead of the archetype key, which is internal: present tense, no
    // gendered forms. Keep in step with 2026/site/data/archetypes.yaml.
    // One line per card type for the link preview; a share link of several cards gets the general line.
    public static string CardBlurb(string? cardType) => cardType switch
    {
        "cover" => "Каким был год в чате – одной фразой.",
        "voice" => "Сколько сообщений и дней в разговоре за год.",
        "rhythm" => "Когда пишется в чат: часы и дни недели.",
        "topics" => "О чем был год в чате: главные темы.",
        "thread" => "Самый большой тред года.",
        "trace" => "Что осталось в базе знаний сообщества.",
        "community" => "Как сообщество прожило год.",
        "summary" => "Весь год в чате на одной карточке.",
        _ => "Год в чате: голос, ритм, темы.",
    };

    public static string? ArchetypeTitle(string? archetype) => archetype switch
    {
        "Ветеран" => "С нами с первого года",
        "Хаб" => "Соединяешь людей",
        "Спрашивающий" => "Задаешь вопросы",
        "Библиотекарь" => "Приносишь находки",
        "Мудрец" => "Пишешь редко и глубоко",
        "Эксперт" => "Отвечаешь по делу",
        "Новичок года" => "Входишь и остаешься",
        "Собеседник" => "Держишь разговор",
        "Точный выстрел" => "Попадаешь в тему",
        "Новый голос" => "Подаешь голос",
        "Тихий голос" => "Читаешь и вступаешь",
        _ => null,
    };

    // The page a shared link resolves to when a messenger fetches it for a preview: OG tags
    // and an immediate redirect to the site, which renders the cards. Every value is
    // HTML-encoded – first_name is whatever the member typed into Telegram.
    //
    // fragment is what follows /r/# on the site: a share id ("Ab3…") or a card id
    // ("c=Xk3…"). null means "no such link" (unknown, private, opted out, or the January
    // purge): a generic preview that sends the visitor to the site's front page instead of a
    // dead end.
    public static string PreviewHtml(string siteUrl, int year, string? fragment, string? firstName, string? archetype,
        string? cardType = null)
    {
        var title = fragment is null || string.IsNullOrWhiteSpace(firstName)
            ? $"Итоги {year} – «Тимлид не кодит»"
            : ArchetypeTitle(archetype) is not { } shown
                ? $"Итоги {year} – {firstName}"
                : $"Итоги {year} – {firstName}: {shown}";
        var description = fragment is null
            ? $"Как сообщество тимлидов Казахстана прожило {year} год: сообщения, люди, темы."
            : $"{CardBlurb(cardType)} Итоги {year} в чате сообщества «Тимлид не кодит».";
        var image = $"{siteUrl}/img/og/{ArchetypeSlug(fragment is null ? null : archetype)}.png";
        var target = fragment is null ? $"{siteUrl}/" : $"{siteUrl}/r/#{fragment}";

        string H(string s) => WebUtility.HtmlEncode(s);
        // JsonSerializer's default encoder escapes <, >, & and quotes, so the literal cannot
        // close the <script> element it sits in.
        var js = JsonSerializer.Serialize(target);

        return $"""
            <!DOCTYPE html>
            <html lang="ru">
            <head>
            <meta charset="utf-8">
            <title>{H(title)}</title>
            <meta name="robots" content="noindex">
            <meta property="og:type" content="website">
            <meta property="og:site_name" content="Тимлид не кодит">
            <meta property="og:title" content="{H(title)}">
            <meta property="og:description" content="{H(description)}">
            <meta property="og:image" content="{H(image)}">
            <meta property="og:image:width" content="1200">
            <meta property="og:image:height" content="630">
            <meta property="og:image:alt" content="{H(title)}">
            <meta property="og:locale" content="ru_RU">
            <meta name="description" content="{H(description)}">
            <meta property="og:url" content="{H(target)}">
            <meta name="twitter:card" content="summary_large_image">
            <meta name="twitter:title" content="{H(title)}">
            <meta name="twitter:description" content="{H(description)}">
            <meta name="twitter:image" content="{H(image)}">
            <meta http-equiv="refresh" content="0; url={H(target)}">
            <script>location.replace({js});</script>
            </head>
            <body>
            <p><a href="{H(target)}">{H(title)}</a></p>
            </body>
            </html>
            """;
    }

    // ── helpers ─────────────────────────────────────────────────────────────

    // user_tgid arrives as a string from the batch script; a number is accepted too.
    private static long? TgIdOf(JsonNode? person)
    {
        if (person?["user_tgid"] is not JsonValue v) return null;
        if (v.TryGetValue<long>(out var n)) return n;
        return v.TryGetValue<string>(out var s) && long.TryParse(s, out var parsed) ? parsed : null;
    }

    private static void StripTgIds(JsonNode? node)
    {
        switch (node)
        {
            case JsonObject obj:
                obj.Remove("user_tgid");
                foreach (var (_, child) in obj.ToList()) StripTgIds(child);
                break;
            case JsonArray arr:
                foreach (var child in arr) StripTgIds(child);
                break;
        }
    }

    private static JsonNode? Clone(JsonNode? node) => node?.DeepClone();
}
