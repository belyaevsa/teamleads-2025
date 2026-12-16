using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using TeamleadsBackend.Data;
using TeamleadsBackend.Recaps;

namespace TeamleadsBackend.Challenges;

public sealed class ChallengeOptions
{
    public const string DefaultPackBaseUrl = "https://teamleads.kz/challenges";
    public string PackBaseUrl { get; init; } = DefaultPackBaseUrl;

    public static ChallengeOptions FromConfiguration(IConfiguration cfg) => new()
    {
        PackBaseUrl = (string.IsNullOrWhiteSpace(cfg["CHALLENGE_PACK_URL"]) ? DefaultPackBaseUrl : cfg["CHALLENGE_PACK_URL"]!).TrimEnd('/'),
    };
}

public sealed record ChallengeAssignResult(string Token, string Variant, string Lang, string Flavor, string PackUrl, string Mode);

public enum SubmitStatus { Accepted, Unauthorized, Closed, WrongPack, Invalid, TooMany }

public sealed record ChallengeSubmitResult(SubmitStatus Status, string Message, ChallengeScore? Score = null, string? Mode = null);

// Agent challenges: the answer keys (uploaded from the private repo), who got which pack, and scoring.
// No member data goes into a pack: the variant only picks a domain (from the member's top recap topic)
// and a set of defects.
public sealed class ChallengeService(AppDbContext db, ChallengeOptions options, ILogger<ChallengeService> log)
{
    public const int MaxFindings = 10;
    public const int MaxSubmissionsPerPack = 30;
    public static readonly string[] Langs = ["python", "typescript"];

    public ChallengeOptions Options => options;

    public static string? ParseLang(string? s) => s?.Trim().ToLowerInvariant() switch
    {
        "py" or "python" => "python",
        "ts" or "typescript" or "js" or "node" => "typescript",
        _ => null,
    };

    // ── the key upload ───────────────────────────────────────────────────────────

    public async Task<(int Variants, string Mode)> UploadAsync(string slug, string mode, JsonObject keys, CancellationToken ct, bool? publishResults = null)
    {
        var row = await db.Challenges.FirstOrDefaultAsync(c => c.Slug == slug, ct);
        if (row is null) db.Challenges.Add(row = new Challenge { Slug = slug });
        row.Mode = mode;
        if (publishResults is { } publish) row.ResultsPublished = publish;
        row.Keys = keys.ToJsonString();
        row.UpdatedAt = DateTimeOffset.UtcNow;
        await db.SaveChangesAsync(ct);
        var variants = (keys["variants"] as JsonObject)?.Count ?? 0;
        log.LogInformation("Challenge {Slug} uploaded: {Variants} variants, mode {Mode}.", slug, variants, mode);
        return (variants, mode);
    }

    // ── issuing a pack ───────────────────────────────────────────────────────────

    // /challenge in the bot. The same member and language keep their variant (their findings stay valid);
    // every call rotates the token. Null when the challenge is unknown or closed.
    public async Task<ChallengeAssignResult?> AssignAsync(string slug, long userId, string lang, CancellationToken ct)
    {
        var challenge = await db.Challenges.AsNoTracking().FirstOrDefaultAsync(c => c.Slug == slug, ct);
        if (challenge is null || challenge.Mode == ChallengeModes.Closed) return null;
        var keys = JsonNode.Parse(challenge.Keys) as JsonObject ?? [];
        var variants = keys["variants"] as JsonObject ?? [];
        if (variants.Count == 0) return null;

        var now = DateTimeOffset.UtcNow;
        var token = RecapAuth.NewLinkToken();
        var assignment = await db.ChallengeAssignments.FirstOrDefaultAsync(
            a => a.Slug == slug && a.UserTgId == userId && a.Lang == lang, ct);

        if (assignment is null || !variants.ContainsKey(assignment.Variant))
        {
            var flavor = await FlavorForAsync(userId, keys, ct);
            var variant = await PickVariantAsync(slug, lang, variants, flavor, ct);
            if (assignment is null)
            {
                assignment = new ChallengeAssignment { Slug = slug, UserTgId = userId, Lang = lang, CreatedAt = now };
                db.ChallengeAssignments.Add(assignment);
            }
            assignment.Variant = variant;
        }
        assignment.TokenHash = RecapAuth.HashLinkToken(token);
        assignment.TokenIssuedAt = now;
        await db.SaveChangesAsync(ct);

        var flavorName = variants[assignment.Variant]?["flavor"]?.GetValue<string>() ?? "";
        return new ChallengeAssignResult(token, assignment.Variant, lang, flavorName,
            $"{options.PackBaseUrl}/{slug}-{lang}-{assignment.Variant}.tar.gz", challenge.Mode);
    }

    // The domain follows the member's top topic of their recap, if there is one; otherwise any.
    private async Task<string?> FlavorForAsync(long userId, JsonObject keys, CancellationToken ct)
    {
        var payload = await db.Recaps.AsNoTracking()
            .Where(r => r.UserTgId == userId).OrderByDescending(r => r.Year)
            .Select(r => r.Payload).FirstOrDefaultAsync(ct);
        if (payload is null || keys["flavors"] is not JsonObject flavors) return null;
        try
        {
            var top = JsonNode.Parse(payload)?["topics"]?["top"] as JsonArray;
            foreach (var t in top ?? [])
            {
                var id = t?["id"]?.GetValue<string>();
                foreach (var (name, f) in flavors)
                    if ((f?["topics"] as JsonArray)?.Any(x => x?.GetValue<string>() == id) == true) return name;
            }
        }
        catch (Exception e) when (e is JsonException or InvalidOperationException)
        {
            // an odd payload is not a reason to refuse a pack
        }
        return null;
    }

    // Least-used variant of the flavour (all variants when there is no flavour); ties broken at random.
    private async Task<string> PickVariantAsync(string slug, string lang, JsonObject variants, string? flavor, CancellationToken ct)
    {
        var pool = variants
            .Where(v => flavor is null || v.Value?["flavor"]?.GetValue<string>() == flavor)
            .Select(v => v.Key).ToList();
        if (pool.Count == 0) pool = variants.Select(v => v.Key).ToList();
        var used = await db.ChallengeAssignments.AsNoTracking()
            .Where(a => a.Slug == slug && a.Lang == lang)
            .GroupBy(a => a.Variant).Select(g => new { g.Key, N = g.Count() })
            .ToDictionaryAsync(x => x.Key, x => x.N, ct);
        var min = pool.Min(v => used.GetValueOrDefault(v));
        var candidates = pool.Where(v => used.GetValueOrDefault(v) == min).ToList();
        return candidates[RandomNumberGenerator.GetInt32(candidates.Count)];
    }

    // ── names, «мой статус» and the published results ─────────────────────────────

    public const int MaxNameLength = 40;

    // `/challenge name <имя>` – null or empty makes the member anonymous again. Returns the stored name.
    public async Task<string?> SetNameAsync(long userId, string? name, CancellationToken ct)
    {
        var clean = string.Join(' ', (name ?? "").Split(default(char[]), StringSplitOptions.RemoveEmptyEntries));
        clean = new string(clean.Where(c => !char.IsControl(c) && c is not '<' and not '>').ToArray());
        if (clean.Length > MaxNameLength) clean = clean[..MaxNameLength].TrimEnd();
        var row = await db.ChallengeProfiles.FirstOrDefaultAsync(p => p.UserTgId == userId, ct);
        if (row is null) db.ChallengeProfiles.Add(row = new ChallengeProfile { UserTgId = userId });
        row.DisplayName = clean.Length == 0 ? null : clean;
        row.UpdatedAt = DateTimeOffset.UtcNow;
        await db.SaveChangesAsync(ct);
        return row.DisplayName;
    }

    public sealed record MyPack(string Lang, string Variant, int Submissions, ChallengeScore? Best, string? LastMode);
    public sealed record MyStatus(string Mode, string? DisplayName, IReadOnlyList<MyPack> Packs);

    // `/challenge me`: the member's own packs and results. Practice shows the best score; an official
    // submission shows only that it was accepted.
    public async Task<MyStatus?> MeAsync(string slug, long userId, CancellationToken ct)
    {
        var challenge = await db.Challenges.AsNoTracking().FirstOrDefaultAsync(c => c.Slug == slug, ct);
        if (challenge is null) return null;
        var name = await db.ChallengeProfiles.AsNoTracking().Where(p => p.UserTgId == userId).Select(p => p.DisplayName).FirstOrDefaultAsync(ct);
        var packs = await db.ChallengeAssignments.AsNoTracking().Where(a => a.Slug == slug && a.UserTgId == userId).ToListAsync(ct);
        var result = new List<MyPack>();
        foreach (var a in packs.OrderBy(p => p.Lang, StringComparer.Ordinal))
        {
            var subs = await db.ChallengeSubmissions.AsNoTracking().Where(s => s.AssignmentId == a.Id).ToListAsync(ct);
            var best = subs.Where(s => s.Mode == ChallengeModes.Practice)
                .OrderByDescending(s => s.Found).ThenBy(s => s.FalsePositives).FirstOrDefault();
            result.Add(new MyPack(a.Lang, a.Variant, subs.Count,
                best is null ? null : new ChallengeScore(best.Found, best.Total, best.FalsePositives, 0),
                subs.OrderByDescending(s => s.CreatedAt).FirstOrDefault()?.Mode));
        }
        return new MyStatus(challenge.Mode, name, result);
    }

    public sealed record ResultRow(int Place, string? Name, int Found, int Total, int FalsePositives);
    public sealed record DefectShare(string Id, string Title, int FoundBy, int Had);
    public sealed record ChallengeResults(string Slug, int Participants, IReadOnlyList<ResultRow> Named, int Anonymous, IReadOnlyList<DefectShare> Defects);

    // The official ranking, once published: each member's last official submission (across languages,
    // their best), sorted by found, then fewer false positives; equal scores share a place. Only names
    // members chose are shown; everyone else is counted. Per defect: how many of those who had it found it.
    public async Task<ChallengeResults?> ResultsAsync(string slug, CancellationToken ct)
    {
        var challenge = await db.Challenges.AsNoTracking().FirstOrDefaultAsync(c => c.Slug == slug, ct);
        if (challenge is null || !challenge.ResultsPublished) return null;
        var subs = await db.ChallengeSubmissions.AsNoTracking()
            .Where(s => s.Slug == slug && s.Mode == ChallengeModes.Official).ToListAsync(ct);
        var assignments = await db.ChallengeAssignments.AsNoTracking().Where(a => a.Slug == slug)
            .ToDictionaryAsync(a => a.Id, ct);
        // last official submission per pack, then the best pack per member
        var perMember = subs.GroupBy(s => s.AssignmentId)
            .Select(g => g.OrderByDescending(s => s.CreatedAt).First())
            .GroupBy(s => s.UserTgId)
            .Select(g => g.OrderByDescending(s => s.Found).ThenBy(s => s.FalsePositives).First())
            .ToList();
        var names = await db.ChallengeProfiles.AsNoTracking().Where(p => p.DisplayName != null)
            .ToDictionaryAsync(p => p.UserTgId, p => p.DisplayName!, ct);

        var ordered = perMember
            .OrderByDescending(s => s.Found).ThenBy(s => s.FalsePositives)
            .ThenBy(s => names.TryGetValue(s.UserTgId, out var n) ? n : "", StringComparer.Ordinal)
            .ToList();
        var rows = new List<ResultRow>();
        int place = 0, index = 0;
        (int, int)? previous = null;
        foreach (var s in ordered)
        {
            index++;
            if (previous != (s.Found, s.FalsePositives)) place = index;
            previous = (s.Found, s.FalsePositives);
            if (names.TryGetValue(s.UserTgId, out var name)) rows.Add(new ResultRow(place, name, s.Found, s.Total, s.FalsePositives));
        }

        var keys = JsonNode.Parse(challenge.Keys);
        var defects = new List<DefectShare>();
        foreach (var (id, info) in keys?["defects"] as JsonObject ?? [])
        {
            var had = perMember.Where(s => assignments.TryGetValue(s.AssignmentId, out var a)
                && (keys?["variants"]?[a.Variant]?["defects"] as JsonArray)?.Any(d => d?.GetValue<string>() == id) == true).ToList();
            if (had.Count == 0) continue;
            defects.Add(new DefectShare(id, info?["title_ru"]?.GetValue<string>() ?? id, had.Count(s => s.FoundDefects.Contains(id)), had.Count));
        }
        return new ChallengeResults(slug, perMember.Count, rows, perMember.Count - rows.Count, defects);
    }

    // ── the live counter ─────────────────────────────────────────────────────────

    public sealed record ChallengeStats(string Mode, int Participants, int Packs, int Submissions, int? Cleared);

    // Counts only – no names, no scores. Cleared (found everything, no false positives) is shown in
    // practice; in the official round it would hint at the scoring, so it stays null until results.
    public async Task<ChallengeStats?> StatsAsync(string slug, CancellationToken ct)
    {
        var challenge = await db.Challenges.AsNoTracking().FirstOrDefaultAsync(c => c.Slug == slug, ct);
        if (challenge is null) return null;
        var submissions = db.ChallengeSubmissions.AsNoTracking().Where(s => s.Slug == slug);
        var participants = await submissions.Select(s => s.UserTgId).Distinct().CountAsync(ct);
        var packs = await db.ChallengeAssignments.AsNoTracking().Where(a => a.Slug == slug).Select(a => a.UserTgId).Distinct().CountAsync(ct);
        var total = await submissions.CountAsync(ct);
        int? cleared = challenge.Mode == ChallengeModes.Practice
            ? await submissions.Where(s => s.Total > 0 && s.Found == s.Total && s.FalsePositives == 0)
                .Select(s => s.UserTgId).Distinct().CountAsync(ct)
            : null;
        return new ChallengeStats(challenge.Mode, participants, packs, total, cleared);
    }

    // ── submissions ──────────────────────────────────────────────────────────────

    public async Task<ChallengeSubmitResult> SubmitAsync(
        string slug, string? token, string? variant, string? lang, IReadOnlyList<ChallengeFinding>? findings, CancellationToken ct)
    {
        if (!RecapAuth.IsLinkTokenShape(token))
            return new(SubmitStatus.Unauthorized, "Нужен токен: напиши /challenge боту @temlead_helper_bot.");
        var hash = RecapAuth.HashLinkToken(token!);
        var assignment = await db.ChallengeAssignments.FirstOrDefaultAsync(a => a.Slug == slug && a.TokenHash == hash, ct);
        if (assignment is null)
            return new(SubmitStatus.Unauthorized, "Токен не подходит или устарел: возьми новый командой /challenge.");

        var challenge = await db.Challenges.AsNoTracking().FirstOrDefaultAsync(c => c.Slug == slug, ct);
        if (challenge is null || challenge.Mode == ChallengeModes.Closed)
            return new(SubmitStatus.Closed, "Раунд закрыт – разбор будет на встрече сообщества.");

        if (variant != assignment.Variant || lang != assignment.Lang)
            return new(SubmitStatus.WrongPack,
                $"Этот токен выдан для пакета {assignment.Lang}-{assignment.Variant}, а находки из {lang}-{variant}. Скачай свой пакет из /challenge.");

        if (findings is null || findings.Count == 0 || findings.Count > MaxFindings)
            return new(SubmitStatus.Invalid, $"Нужно от 1 до {MaxFindings} находок.");
        foreach (var f in findings)
        {
            if (string.IsNullOrWhiteSpace(f.File) || f.File.Length > 200 || f.LineStart < 1 || f.LineEnd < f.LineStart || f.LineEnd > 10_000)
                return new(SubmitStatus.Invalid, "У каждой находки нужен файл и строки: line_start ≤ line_end.");
            if (f.Failure.Trim().Length < 20 || f.Evidence.Trim().Length < 20 || f.Failure.Length > 4000 || f.Evidence.Length > 4000)
                return new(SubmitStatus.Invalid, "Поля failure и evidence – от 20 до 4000 символов.");
        }

        var count = await db.ChallengeSubmissions.CountAsync(s => s.AssignmentId == assignment.Id, ct);
        if (count >= MaxSubmissionsPerPack)
            return new(SubmitStatus.TooMany, $"Лимит {MaxSubmissionsPerPack} отправок на пакет исчерпан.");

        var key = KeyFor(challenge.Keys, assignment.Variant, assignment.Lang);
        var (score, foundIds) = ChallengeScoring.ScoreWithIds(findings, key);
        db.ChallengeSubmissions.Add(new ChallengeSubmission
        {
            AssignmentId = assignment.Id,
            Slug = slug,
            UserTgId = assignment.UserTgId,
            Mode = challenge.Mode,
            Findings = JsonSerializer.Serialize(findings),
            Found = score.Found,
            Total = score.Total,
            FalsePositives = score.FalsePositives,
            FoundDefects = foundIds,
            CreatedAt = DateTimeOffset.UtcNow,
        });
        await db.SaveChangesAsync(ct);
        log.LogInformation("Challenge {Slug}: submission {Found}/{Total}, {False} false, mode {Mode}.",
            slug, score.Found, score.Total, score.FalsePositives, challenge.Mode);

        return challenge.Mode == ChallengeModes.Official
            ? new(SubmitStatus.Accepted,
                $"Принято: {findings.Count} {Plural(findings.Count, "находка", "находки", "находок")}. Засчитывается последняя отправка; результаты – после закрытия раунда.",
                null, challenge.Mode)
            : new(SubmitStatus.Accepted, PracticeMessage(score), score, challenge.Mode);
    }

    public static string PracticeMessage(ChallengeScore s)
    {
        var text = $"Найдено {s.Found} из {s.Total} {Plural(s.Total, "дефекта", "дефектов", "дефектов")}";
        text += s.FalsePositives == 0 ? ", ложных находок нет." : $", ложных находок – {s.FalsePositives}.";
        if (s.Found == s.Total && s.FalsePositives == 0) text += " Чисто.";
        else if (s.Found < s.Total) text += " Какие именно – не скажем: ищи дальше.";
        return text;
    }

    public static Dictionary<string, List<KeySpan>> KeyFor(string keysJson, string variant, string lang)
    {
        var result = new Dictionary<string, List<KeySpan>>(StringComparer.Ordinal);
        if (JsonNode.Parse(keysJson)?["variants"]?[variant]?["lines"]?[lang] is not JsonObject lines) return result;
        foreach (var (defect, spans) in lines)
            result[defect] = (spans as JsonArray ?? [])
                .Select(s => new KeySpan(s!["file"]!.GetValue<string>(), s["start"]!.GetValue<int>(), s["end"]!.GetValue<int>()))
                .ToList();
        return result;
    }

    private static string Plural(int n, string one, string few, string many)
    {
        int m10 = n % 10, m100 = n % 100;
        return m10 == 1 && m100 != 11 ? one : m10 is >= 2 and <= 4 && m100 is < 12 or > 14 ? few : many;
    }
}
