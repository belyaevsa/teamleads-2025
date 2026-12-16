namespace TeamleadsBackend.Data;

// One member's «Итоги» for one year: the batch script's payload for them, stored as is.
//
// The backend never reads the chat. 2026/scripts/recaps.py computes everything offline and
// PUT /api/admin/recaps/{year} loads the result, so this table is a cache of a file, not a
// source of truth: a re-upload replaces Payload wholesale. What survives a re-upload is what
// the member decided – ShareId and Cards (links already sent must keep working) and
// PublicCards.
//
// Every id that leaves the server is random (RandomNumberGenerator) and carries nothing
// about the member: no telegram id, no counts, no archetype. ShareId names "all my public
// cards", RecapCard.Id names one card.
//
// Payload is opaque on purpose. The site renders it; the backend only reaches into it for
// the few fields it has to act on (people[].user_tgid for opt-outs, first_name and
// archetype for the link preview) – see Recaps/RecapCards.cs.
//
// Payload still holds people[].user_tgid as uploaded. It is needed at read time – someone
// can opt out after the upload – so it is stripped on the way out, never on the way in.
//
// Everything here is deleted at the end of January (DELETE /api/admin/recaps/{year}).
public class Recap
{
    public long Id { get; set; }
    public int Year { get; set; }
    public long UserTgId { get; set; }
    public string Payload { get; set; } = "{}";                // jsonb
    public string ShareId { get; set; } = "";                  // 10 chars, [A-Za-z0-9]
    public List<string> PublicCards { get; set; } = [];        // jsonb array of card types; empty = nothing shared
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }

    public List<RecapCard> Cards { get; set; } = [];
}

// The random id of one shareable card of one recap – what a single-card link carries
// (/r/#c=<id>). Id is the primary key, so the database itself refuses a duplicate across
// all members and years. "people" never gets one: it cannot be shared.
public class RecapCard
{
    public string Id { get; set; } = "";                       // 12 chars, [A-Za-z0-9]
    public long RecapId { get; set; }
    public string Type { get; set; } = "";                     // one of RecapCards.CardTypes
    public Recap? Recap { get; set; }
}

// The «Открыть в браузере» link /itogi hands out. The token itself is 32 random bytes and
// is never stored – only its SHA-256, so a copy of this table opens nobody's recap. Each
// /itogi issues a new one; `/itogi off` and the January purge delete them.
public class RecapLinkToken
{
    public string TokenHash { get; set; } = "";                // hex SHA-256 of the token, 64 chars
    public long UserTgId { get; set; }
    public DateTimeOffset ExpiresAt { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
}

// The community block of recaps.json – one row per year, shown to everyone, including
// readers who never wrote and so have no Recap row.
public class RecapCommunity
{
    public int Year { get; set; }
    public string Payload { get; set; } = "{}";                // jsonb
    public DateTimeOffset UpdatedAt { get; set; }
}

// `/itogi off`. Two effects, both enforced here rather than in the batch script: the
// member's own Recap rows are deleted (and skipped by every later upload), and they are
// dropped from other people's "Твои люди" card at read time. Not year-scoped – a member
// who said no once should not reappear next December.
public class RecapOptOut
{
    public long UserTgId { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
}
