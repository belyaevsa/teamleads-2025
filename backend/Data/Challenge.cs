namespace TeamleadsBackend.Data;

// Agent challenges («Патч, который выглядит отлично» and later ones). The challenge itself – the code with
// its hidden defects and the generator – lives in a private repo; members download the built packs from
// teamleads.kz. The backend only holds what it needs to score: the answer key, uploaded through
// PUT /api/admin/challenges/{slug}, and who got which variant.
//
// Keys is the private repo's keys.json as is: per variant, its defects and the line ranges where they sit
// in each language's pack. It never leaves the server; members only see counts.
public class Challenge
{
    public string Slug { get; set; } = "";                     // "patch-01"
    public string Mode { get; set; } = ChallengeModes.Practice; // practice: instant score; official: "принято"
    public string Keys { get; set; } = "{}";                   // jsonb
    // The official results page (GET /api/challenge/{slug}/results) answers only once this is set –
    // after the round closes, so there is no race and no peeking.
    public bool ResultsPublished { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
}

// How a member appears in published results. No row, or DisplayName null, means anonymous: they are
// counted, never named. `/challenge name <имя>` sets it, `/challenge name off` clears it. One per member,
// for every challenge.
public class ChallengeProfile
{
    public long UserTgId { get; set; }
    public string? DisplayName { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
}

public static class ChallengeModes
{
    public const string Practice = "practice";
    public const string Official = "official";
    public const string Closed = "closed";
}

// One member's pack of one challenge in one language: which variant they got and the token their
// verify script submits with. /challenge again keeps the variant (their findings stay valid) and
// rotates the token. As with the recap link, the token is never stored – only its SHA-256.
public class ChallengeAssignment
{
    public long Id { get; set; }
    public string Slug { get; set; } = "";
    public long UserTgId { get; set; }
    public string Lang { get; set; } = "";                     // python | typescript
    public string Variant { get; set; } = "";                  // 6 chars, from keys.json
    public string TokenHash { get; set; } = "";                // hex SHA-256 of the current token
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset TokenIssuedAt { get; set; }
}

// Every submission, kept for the official results and the meetup walkthrough. Findings are the member's
// own text (what fails, the evidence); Found / FalsePositives are computed at submit time against the key.
public class ChallengeSubmission
{
    public long Id { get; set; }
    public long AssignmentId { get; set; }
    public string Slug { get; set; } = "";
    public long UserTgId { get; set; }
    public string Mode { get; set; } = "";
    public string Findings { get; set; } = "[]";               // jsonb
    public int Found { get; set; }
    public int Total { get; set; }
    public int FalsePositives { get; set; }
    public List<string> FoundDefects { get; set; } = [];       // jsonb: which defects this submission found (for the per-defect table)
    public DateTimeOffset CreatedAt { get; set; }
}
