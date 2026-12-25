using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;

namespace TeamleadsBackend.Data;

public class AppDbContext(DbContextOptions<AppDbContext> options) : DbContext(options)
{
    public DbSet<Feedback> Feedback => Set<Feedback>();
    public DbSet<Submission> Submissions => Set<Submission>();
    public DbSet<AnonRequest> AnonRequests => Set<AnonRequest>();
    public DbSet<BotPost> BotPosts => Set<BotPost>();
    public DbSet<Paste> Pastes => Set<Paste>();
    public DbSet<Setting> Settings => Set<Setting>();
    public DbSet<OutboxMessage> Outbox => Set<OutboxMessage>();
    public DbSet<SimAnswer> SimAnswers => Set<SimAnswer>();
    public DbSet<VoiceTranscription> VoiceTranscriptions => Set<VoiceTranscription>();
    public DbSet<Recap> Recaps => Set<Recap>();
    public DbSet<RecapCommunity> RecapCommunities => Set<RecapCommunity>();
    public DbSet<RecapOptOut> RecapOptOuts => Set<RecapOptOut>();
    public DbSet<RecapCard> RecapCards => Set<RecapCard>();
    public DbSet<RecapLinkToken> RecapLinkTokens => Set<RecapLinkToken>();
    public DbSet<Challenge> Challenges => Set<Challenge>();
    public DbSet<ChallengeAssignment> ChallengeAssignments => Set<ChallengeAssignment>();
    public DbSet<ChallengeSubmission> ChallengeSubmissions => Set<ChallengeSubmission>();
    public DbSet<ChallengeProfile> ChallengeProfiles => Set<ChallengeProfile>();
    public DbSet<Report> Reports => Set<Report>();
    public DbSet<ReportFile> ReportFiles => Set<ReportFile>();
    public DbSet<AccessRequest> AccessRequests => Set<AccessRequest>();
    public DbSet<AccessLinkToken> AccessLinkTokens => Set<AccessLinkToken>();
    public DbSet<AccessSession> AccessSessions => Set<AccessSession>();

    protected override void OnModelCreating(ModelBuilder b)
    {
        b.Entity<Feedback>(e =>
        {
            e.Property(x => x.Message).HasMaxLength(4000).IsRequired();
            e.Property(x => x.Page).HasMaxLength(512);
            e.Property(x => x.Contact).HasMaxLength(256);
            e.Property(x => x.IpHash).HasMaxLength(64);
            e.HasIndex(x => x.CreatedAt);
            e.HasIndex(x => x.Handled);
        });

        b.Entity<Submission>(e =>
        {
            e.Property(x => x.Type).HasMaxLength(32).IsRequired();
            e.Property(x => x.Title).HasMaxLength(200).IsRequired();
            e.Property(x => x.Url).HasMaxLength(512);
            e.Property(x => x.Author).HasMaxLength(120);
            e.Property(x => x.Notes).HasMaxLength(2000);
            e.Property(x => x.IpHash).HasMaxLength(64);
            e.Property(x => x.Status).HasMaxLength(16).IsRequired();
            e.HasIndex(x => x.CreatedAt);
            e.HasIndex(x => x.Status);
        });

        b.Entity<AnonRequest>(e =>
        {
            e.Ignore(x => x.PublishText);   // computed in code, not a column
            e.Property(x => x.PublicId).HasMaxLength(12).IsRequired();
            e.Property(x => x.Text).HasMaxLength(4000).IsRequired();
            e.Property(x => x.EditedText).HasMaxLength(4000);
            e.Property(x => x.Source).HasMaxLength(16).IsRequired();
            e.Property(x => x.Status).HasMaxLength(16).IsRequired();
            e.Property(x => x.AuthorHash).HasMaxLength(64);
            e.Property(x => x.RejectReason).HasMaxLength(256);
            e.HasIndex(x => x.PublicId).IsUnique();
            e.HasIndex(x => x.CreatedAt);
            e.HasIndex(x => x.Status);
            e.HasIndex(x => x.AuthorHash);
        });

        b.Entity<BotPost>(e =>
        {
            e.Property(x => x.Kind).HasMaxLength(16).IsRequired();
            e.Property(x => x.Key).HasMaxLength(128).IsRequired();
            e.HasIndex(x => new { x.Kind, x.Key });
            e.HasIndex(x => x.PostedAt);
        });

        b.Entity<SimAnswer>(e =>
        {
            e.Property(x => x.ScenarioId).HasMaxLength(128).IsRequired();
            e.Property(x => x.OptionsKey).HasMaxLength(16).IsRequired();
            e.Property(x => x.ClientHash).HasMaxLength(64);
            // Stats group by scenario; the duplicate check looks up (scenario, client).
            e.HasIndex(x => new { x.ScenarioId, x.ClientHash });
        });

        b.Entity<OutboxMessage>(e =>
        {
            e.Property(x => x.Kind).HasMaxLength(32).IsRequired();
            e.Property(x => x.ChatSetting).HasMaxLength(64);
            e.Property(x => x.Text).HasMaxLength(4096).IsRequired();
            e.Property(x => x.RelatedKind).HasMaxLength(32);
            e.Property(x => x.RelatedKey).HasMaxLength(64);
            e.Property(x => x.Status).HasMaxLength(16).IsRequired();
            e.Property(x => x.LastError).HasMaxLength(512);
            // The dispatcher's only query: pending rows that are due.
            e.HasIndex(x => new { x.Status, x.NextAttemptAt });
        });

        b.Entity<Paste>(e =>
        {
            e.Property(x => x.PublicId).HasMaxLength(12).IsRequired();
            e.Property(x => x.Content).IsRequired();
            e.Property(x => x.Language).HasMaxLength(32).IsRequired();
            e.Property(x => x.AuthorName).HasMaxLength(120);
            e.Property(x => x.IpHash).HasMaxLength(64);
            e.Property(x => x.Source).HasMaxLength(16).IsRequired();
            e.HasIndex(x => x.PublicId).IsUnique();
            e.HasIndex(x => x.CreatedAt);
        });

        b.Entity<VoiceTranscription>(e =>
        {
            e.Property(x => x.FileUniqueId).HasMaxLength(64).IsRequired();
            e.Property(x => x.FileId).HasMaxLength(256).IsRequired();
            e.Property(x => x.AuthorName).HasMaxLength(120).IsRequired();
            e.Property(x => x.Status).HasMaxLength(16).IsRequired();
            e.Property(x => x.PastePublicId).HasMaxLength(12);
            e.Property(x => x.LastError).HasMaxLength(512);
            e.Property(x => x.CostUsd).HasPrecision(12, 6);
            // Unique: two /paste replies racing on the same voice must not both pay for it.
            // The loser's insert fails and it answers "уже расшифровываю" instead.
            e.HasIndex(x => x.FileUniqueId).IsUnique();
            // The worker's only query: pending jobs that are due.
            e.HasIndex(x => new { x.Status, x.NextAttemptAt });
        });

        b.Entity<Recap>(e =>
        {
            e.Property(x => x.Payload).HasColumnType("jsonb").IsRequired();
            e.Property(x => x.ShareId).HasMaxLength(10).IsRequired();
            // A short list of card ids. Stored as a jsonb array, so the column reads the way
            // the API speaks; the comparer is what lets EF notice an in-place change.
            e.Property(x => x.PublicCards)
                .HasColumnType("jsonb")
                .HasConversion(
                    v => JsonSerializer.Serialize(v, (JsonSerializerOptions?)null),
                    v => JsonSerializer.Deserialize<List<string>>(v, (JsonSerializerOptions?)null) ?? new List<string>(),
                    new ValueComparer<List<string>>(
                        (a, c) => a!.SequenceEqual(c!),
                        v => v.Aggregate(0, (h, s) => HashCode.Combine(h, s.GetHashCode())),
                        v => v.ToList()))
                .HasDefaultValueSql("'[]'::jsonb")
                .IsRequired();
            // One recap per member per year: the upload upserts on this.
            e.HasIndex(x => new { x.Year, x.UserTgId }).IsUnique();
            // /api/recap/shared/{shareId} and /api/recap/r/{shareId} look up by this.
            e.HasIndex(x => x.ShareId).IsUnique();
        });

        b.Entity<RecapCard>(e =>
        {
            // The id is the key: global uniqueness is the database's job, not the generator's.
            e.HasKey(x => x.Id);
            e.Property(x => x.Id).HasMaxLength(12).ValueGeneratedNever();
            e.Property(x => x.Type).HasMaxLength(16).IsRequired();
            e.HasOne(x => x.Recap).WithMany(r => r.Cards).HasForeignKey(x => x.RecapId).OnDelete(DeleteBehavior.Cascade);
            // One id per card type per recap.
            e.HasIndex(x => new { x.RecapId, x.Type }).IsUnique();
        });

        b.Entity<RecapLinkToken>(e =>
        {
            e.HasKey(x => x.TokenHash);
            e.Property(x => x.TokenHash).HasMaxLength(64).ValueGeneratedNever();
            // `/itogi off` deletes a member's tokens by this.
            e.HasIndex(x => x.UserTgId);
        });

        b.Entity<RecapCommunity>(e =>
        {
            e.HasKey(x => x.Year);
            e.Property(x => x.Year).ValueGeneratedNever();
            e.Property(x => x.Payload).HasColumnType("jsonb").IsRequired();
        });

        b.Entity<RecapOptOut>(e =>
        {
            e.HasKey(x => x.UserTgId);
            e.Property(x => x.UserTgId).ValueGeneratedNever();
        });

        b.Entity<Challenge>(e =>
        {
            e.HasKey(x => x.Slug);
            e.Property(x => x.Slug).HasMaxLength(40).ValueGeneratedNever();
            e.Property(x => x.Mode).HasMaxLength(16).IsRequired();
            e.Property(x => x.Keys).HasColumnType("jsonb").IsRequired();
        });

        b.Entity<ChallengeProfile>(e =>
        {
            e.HasKey(x => x.UserTgId);
            e.Property(x => x.UserTgId).ValueGeneratedNever();
            e.Property(x => x.DisplayName).HasMaxLength(40);
        });

        b.Entity<ChallengeAssignment>(e =>
        {
            e.Property(x => x.Slug).HasMaxLength(40).IsRequired();
            e.Property(x => x.Lang).HasMaxLength(16).IsRequired();
            e.Property(x => x.Variant).HasMaxLength(16).IsRequired();
            e.Property(x => x.TokenHash).HasMaxLength(64).IsRequired();
            // One pack per member per challenge per language: /challenge reuses it.
            e.HasIndex(x => new { x.Slug, x.UserTgId, x.Lang }).IsUnique();
            // The submit endpoint looks up by this.
            e.HasIndex(x => x.TokenHash).IsUnique();
        });

        b.Entity<ChallengeSubmission>(e =>
        {
            e.Property(x => x.Slug).HasMaxLength(40).IsRequired();
            e.Property(x => x.Mode).HasMaxLength(16).IsRequired();
            e.Property(x => x.Findings).HasColumnType("jsonb").IsRequired();
            e.Property(x => x.FoundDefects)
                .HasColumnType("jsonb")
                .HasConversion(
                    v => JsonSerializer.Serialize(v, (JsonSerializerOptions?)null),
                    v => JsonSerializer.Deserialize<List<string>>(v, (JsonSerializerOptions?)null) ?? new List<string>(),
                    new ValueComparer<List<string>>(
                        (a, c) => a!.SequenceEqual(c!),
                        v => v.Aggregate(0, (h, s) => HashCode.Combine(h, s.GetHashCode())),
                        v => v.ToList()))
                .HasDefaultValueSql("'[]'::jsonb")
                .IsRequired();
            e.HasIndex(x => x.AssignmentId);
            e.HasIndex(x => new { x.Slug, x.UserTgId });
        });

        b.Entity<Setting>(e =>
        {
            e.HasKey(x => x.Key);
            e.Property(x => x.Key).HasMaxLength(64);
            e.Property(x => x.Value).HasMaxLength(2000).IsRequired();
        });

        // ── paywalled meetup reports ────────────────────────────────────────
        b.Entity<Report>(e =>
        {
            e.HasKey(x => x.Slug);
            e.Property(x => x.Slug).HasMaxLength(80).ValueGeneratedNever();
            e.Property(x => x.Payload).HasColumnType("jsonb").IsRequired();
            e.Property(x => x.Transcript).HasColumnType("jsonb");
        });

        b.Entity<ReportFile>(e =>
        {
            e.HasKey(x => new { x.Slug, x.Name });
            e.Property(x => x.Slug).HasMaxLength(80);
            e.Property(x => x.Name).HasMaxLength(120);
            e.Property(x => x.ContentType).HasMaxLength(32).IsRequired();
            e.Property(x => x.Bytes).IsRequired();
        });

        b.Entity<AccessRequest>(e =>
        {
            e.Property(x => x.PublicId).HasMaxLength(12).IsRequired();
            e.HasIndex(x => x.PublicId).IsUnique();
            e.Property(x => x.DisplayName).HasMaxLength(200).IsRequired();
            e.Property(x => x.Status).HasMaxLength(16).IsRequired();
            e.HasIndex(x => new { x.UserTgId, x.Status });
        });

        b.Entity<AccessLinkToken>(e =>
        {
            e.HasKey(x => x.TokenHash);
            e.Property(x => x.TokenHash).HasMaxLength(64).ValueGeneratedNever();
            e.HasIndex(x => x.ExpiresAt);
        });

        b.Entity<AccessSession>(e =>
        {
            e.HasKey(x => x.TokenHash);
            e.Property(x => x.TokenHash).HasMaxLength(64).ValueGeneratedNever();
            e.HasIndex(x => x.ExpiresAt);
            e.HasIndex(x => x.UserTgId);
        });
    }
}
