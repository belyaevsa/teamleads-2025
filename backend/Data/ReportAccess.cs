namespace TeamleadsBackend.Data;

// Paywalled meetup reports.
//
// The site repository is public, so the detail of a meeting – participants, topics, opinions,
// takeaways, chat threads, the audio URL, the transcript and the chat photos – never lives in
// it. The public page keeps a teaser (title, date, general description); the rest is uploaded
// here with PUT /api/admin/reports/{slug} and handed only to a browser holding a live access
// session. See Access/AccessService.cs for how a session comes to exist.

// One meeting's paywalled detail, stored as uploaded. The site renders it; the backend never
// reads inside it.
public class Report
{
    public string Slug { get; set; } = "";                     // "meetup-2026-12-24"
    public string Payload { get; set; } = "{}";                // jsonb
    public string? Transcript { get; set; }                    // jsonb { duration, segments }, null when none
    public DateTimeOffset UpdatedAt { get; set; }
}

// A file referenced by a report's payload (a chat photo). Small, few, and private, so it is
// kept next to the payload rather than in a public bucket.
public class ReportFile
{
    public string Slug { get; set; } = "";
    public string Name { get; set; } = "";
    public string ContentType { get; set; } = "";
    public byte[] Bytes { get; set; } = [];
    public DateTimeOffset UpdatedAt { get; set; }
}

// A member asking the bot for access. Status: pending → approved | rejected. The admin decides
// on a card in the admin chat; the requester's name is kept so the card can be re-rendered.
public class AccessRequest
{
    public long Id { get; set; }
    public string PublicId { get; set; } = "";                 // 6 chars, in callback_data
    public long UserTgId { get; set; }
    public string DisplayName { get; set; } = "";              // first + last name, @username
    public string Status { get; set; } = "pending";
    public long? AdminMessageId { get; set; }                  // the card, for editing after a decision
    public long? DecidedByTgId { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset? DecidedAt { get; set; }
}

// The one-time link an approval sends. Only the SHA-256 of the token is stored; the row is
// deleted the moment the link is opened, so a second open finds nothing.
public class AccessLinkToken
{
    public string TokenHash { get; set; } = "";                // hex SHA-256, 64 chars
    public long UserTgId { get; set; }
    public DateTimeOffset ExpiresAt { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
}

// What an opened link turns into: an HttpOnly cookie holding a random token. Only its hash is
// stored. Lives AccessService.SessionLifetime (2 days); then the member asks the bot again.
public class AccessSession
{
    public string TokenHash { get; set; } = "";                // hex SHA-256, 64 chars
    public long UserTgId { get; set; }
    public DateTimeOffset ExpiresAt { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
}
