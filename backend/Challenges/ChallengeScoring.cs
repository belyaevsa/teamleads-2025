namespace TeamleadsBackend.Challenges;

// What a member submits: one finding per defect – where it is and what fails.
public sealed record ChallengeFinding(string File, int LineStart, int LineEnd, string Failure, string Evidence);

// Where a defect sits in a pack (from the private key). A defect can have several spans (D3 lives in two
// places of the worker).
public sealed record KeySpan(string File, int Start, int End);

public sealed record ChallengeScore(int Found, int Total, int FalsePositives, int Duplicates);

// Scoring is deliberately about place and nothing else: the wording of `failure` and `evidence` is for
// people (the meetup walkthrough), not for the counter, and no LLM judges anything.
//
//  – a finding hits a defect when it names the same file and its lines overlap one of the defect's spans,
//    give or take Slack lines (agents and people count lines a little differently);
//  – a finding wider than MaxSpan lines hits nothing: pointing at a whole file is not finding a bug;
//  – a second finding on a defect already found is neutral (citing both places of D3 is fine);
//  – a finding that hits nothing is a false positive.
public static class ChallengeScoring
{
    public const int Slack = 2;
    public const int MaxSpan = 15;

    public static ChallengeScore Score(IReadOnlyList<ChallengeFinding> findings, IReadOnlyDictionary<string, List<KeySpan>> key) =>
        ScoreWithIds(findings, key).Score;

    // The same, plus which defects were found – stored per submission for the per-defect table of the results.
    public static (ChallengeScore Score, List<string> Found) ScoreWithIds(
        IReadOnlyList<ChallengeFinding> findings, IReadOnlyDictionary<string, List<KeySpan>> key)
    {
        var found = new HashSet<string>(StringComparer.Ordinal);
        int falsePositives = 0, duplicates = 0;

        foreach (var f in findings)
        {
            var hits = f.LineEnd - f.LineStart + 1 > MaxSpan
                ? []
                : key.Where(d => d.Value.Any(s => Overlaps(f, s)))
                     .Select(d => d.Key)
                     .OrderBy(d => d, StringComparer.Ordinal)
                     .ToList();

            if (hits.Count == 0) falsePositives++;
            else if (hits.FirstOrDefault(h => !found.Contains(h)) is { } fresh) found.Add(fresh);
            else duplicates++;
        }

        return (new ChallengeScore(found.Count, key.Count, falsePositives, duplicates), found.OrderBy(d => d, StringComparer.Ordinal).ToList());
    }

    private static bool Overlaps(ChallengeFinding f, KeySpan s) =>
        string.Equals(Normalize(f.File), s.File, StringComparison.Ordinal)
        && f.LineStart <= s.End + Slack
        && f.LineEnd >= s.Start - Slack;

    // "./src/worker.ts" and "src/worker.ts" are the same file.
    private static string Normalize(string file) => file.Trim().Replace('\\', '/').TrimStart('.', '/');
}
