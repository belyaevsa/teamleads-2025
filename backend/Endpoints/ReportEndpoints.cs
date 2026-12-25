using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using TeamleadsBackend.Access;
using TeamleadsBackend.Data;
using TeamleadsBackend.Security;

namespace TeamleadsBackend.Endpoints;

// Paywalled meetup reports and the session that opens them. See Access/AccessService.cs.
//
// Every response that carries report content is `Cache-Control: private, no-store` and
// `X-Robots-Tag: noindex`: nothing here may land in a shared cache or a search index. Every
// failure to authenticate is the same 401, whatever the reason.
public static partial class ReportEndpoints
{
    public const string CookieName = "tl_access";
    public const int MaxFileBytes = 10 * 1024 * 1024;

    private static readonly HashSet<string> FileTypes = ["image/jpeg", "image/png", "image/webp"];

    [GeneratedRegex("^[a-z0-9][a-z0-9-]{0,79}$")]
    private static partial Regex SlugShape();

    [GeneratedRegex("^[A-Za-z0-9][A-Za-z0-9._-]{0,119}$")]
    private static partial Regex FileShape();

    public sealed record RedeemBody(string? Token);
    public sealed record UploadBody(JsonElement Payload, JsonElement? Transcript);

    public static IEndpointRouteBuilder MapReports(this IEndpointRouteBuilder api)
    {
        // ── session ─────────────────────────────────────────────────────────

        api.MapPost("/access/redeem", async (RedeemBody body, HttpContext http, AccessService access, IConfiguration cfg, CancellationToken ct) =>
        {
            NoStore(http);
            var session = await access.RedeemAsync(body.Token, ct);
            if (session is not { } s) return Results.Unauthorized();

            http.Response.Cookies.Append(CookieName, s.Token, new CookieOptions
            {
                HttpOnly = true,
                Secure = !string.Equals(cfg["ACCESS_COOKIE_INSECURE"], "true", StringComparison.OrdinalIgnoreCase),
                SameSite = SameSiteMode.Lax,
                Path = "/api/",
                Expires = s.ExpiresAt,
                IsEssential = true,
            });
            return Results.NoContent();
        })
        .RequireRateLimiting(Policies.AccessRedeem)
        .WithName("RedeemAccessLink");

        api.MapGet("/access/me", async (HttpContext http, AccessService access, CancellationToken ct) =>
        {
            NoStore(http);
            var expires = await access.SessionExpiryAsync(http.Request.Cookies[CookieName], ct);
            return Results.Ok(expires is { } e
                ? new { active = true, expiresAt = (DateTimeOffset?)e }
                : new { active = false, expiresAt = (DateTimeOffset?)null });
        })
        .RequireRateLimiting(Policies.ReportRead)
        .WithName("AccessStatus");

        api.MapPost("/access/logout", async (HttpContext http, AccessService access, CancellationToken ct) =>
        {
            NoStore(http);
            await access.EndSessionAsync(http.Request.Cookies[CookieName], ct);
            http.Response.Cookies.Delete(CookieName, new CookieOptions { Path = "/api/" });
            return Results.NoContent();
        })
        .RequireRateLimiting(Policies.AccessRedeem)
        .WithName("EndAccessSession");

        // ── reports (session) ───────────────────────────────────────────────

        api.MapGet("/reports/{slug}", async (string slug, HttpContext http, AccessService access, AppDbContext db, CancellationToken ct) =>
        {
            NoStore(http);
            if (await access.SessionExpiryAsync(http.Request.Cookies[CookieName], ct) is null) return Results.Unauthorized();
            if (!SlugShape().IsMatch(slug)) return Results.NotFound();

            var payload = await db.Reports.AsNoTracking().Where(r => r.Slug == slug).Select(r => r.Payload).FirstOrDefaultAsync(ct);
            return payload is null ? Results.NotFound() : Results.Text(payload, "application/json; charset=utf-8");
        })
        .RequireRateLimiting(Policies.ReportRead)
        .WithName("GetReport");

        api.MapGet("/reports/{slug}/transcript", async (string slug, HttpContext http, AccessService access, AppDbContext db, CancellationToken ct) =>
        {
            NoStore(http);
            if (await access.SessionExpiryAsync(http.Request.Cookies[CookieName], ct) is null) return Results.Unauthorized();
            if (!SlugShape().IsMatch(slug)) return Results.NotFound();

            var transcript = await db.Reports.AsNoTracking().Where(r => r.Slug == slug).Select(r => r.Transcript).FirstOrDefaultAsync(ct);
            return transcript is null ? Results.NotFound() : Results.Text(transcript, "application/json; charset=utf-8");
        })
        .RequireRateLimiting(Policies.ReportRead)
        .WithName("GetReportTranscript");

        api.MapGet("/reports/{slug}/files/{name}", async (string slug, string name, HttpContext http, AccessService access, AppDbContext db, CancellationToken ct) =>
        {
            NoStore(http);
            if (await access.SessionExpiryAsync(http.Request.Cookies[CookieName], ct) is null) return Results.Unauthorized();
            if (!SlugShape().IsMatch(slug) || !FileShape().IsMatch(name)) return Results.NotFound();

            var file = await db.ReportFiles.AsNoTracking().FirstOrDefaultAsync(f => f.Slug == slug && f.Name == name, ct);
            return file is null ? Results.NotFound() : Results.Bytes(file.Bytes, file.ContentType);
        })
        .RequireRateLimiting(Policies.ReportRead)
        .WithName("GetReportFile");

        // ── admin upload ────────────────────────────────────────────────────

        var admin = api.MapGroup("/admin/reports").RequireApiKey();

        admin.MapGet("", async (AppDbContext db, CancellationToken ct) =>
            Results.Ok(await db.Reports.AsNoTracking()
                .OrderBy(r => r.Slug)
                .Select(r => new { slug = r.Slug, updatedAt = r.UpdatedAt, transcript = r.Transcript != null })
                .ToListAsync(ct)))
            .WithName("ListReports");

        admin.MapPut("/{slug}", async (string slug, UploadBody body, AppDbContext db, CancellationToken ct) =>
        {
            if (!SlugShape().IsMatch(slug)) return Results.BadRequest(new { error = "bad slug" });
            if (body.Payload.ValueKind != JsonValueKind.Object) return Results.BadRequest(new { error = "payload must be an object" });
            if (body.Transcript is { } t && t.ValueKind is not (JsonValueKind.Object or JsonValueKind.Null))
                return Results.BadRequest(new { error = "transcript must be an object or null" });

            var row = await db.Reports.FirstOrDefaultAsync(r => r.Slug == slug, ct);
            if (row is null)
            {
                row = new Report { Slug = slug };
                db.Reports.Add(row);
            }
            row.Payload = body.Payload.GetRawText();
            row.Transcript = body.Transcript is { ValueKind: JsonValueKind.Object } tr ? tr.GetRawText() : null;
            row.UpdatedAt = DateTimeOffset.UtcNow;
            await db.SaveChangesAsync(ct);
            return Results.NoContent();
        })
        .WithName("UploadReport");

        admin.MapPut("/{slug}/files/{name}", async (string slug, string name, HttpRequest request, AppDbContext db, CancellationToken ct) =>
        {
            if (!SlugShape().IsMatch(slug) || !FileShape().IsMatch(name)) return Results.BadRequest(new { error = "bad slug or name" });
            var type = (request.ContentType ?? "").Split(';', 2)[0].Trim().ToLowerInvariant();
            if (!FileTypes.Contains(type)) return Results.BadRequest(new { error = "content type must be image/jpeg, image/png or image/webp" });
            if (request.ContentLength is > MaxFileBytes) return Results.BadRequest(new { error = "file too large" });

            using var buffer = new MemoryStream();
            await request.Body.CopyToAsync(buffer, ct);
            if (buffer.Length is 0 or > MaxFileBytes) return Results.BadRequest(new { error = "empty or too large" });

            var row = await db.ReportFiles.FirstOrDefaultAsync(f => f.Slug == slug && f.Name == name, ct);
            if (row is null)
            {
                row = new ReportFile { Slug = slug, Name = name };
                db.ReportFiles.Add(row);
            }
            row.ContentType = type;
            row.Bytes = buffer.ToArray();
            row.UpdatedAt = DateTimeOffset.UtcNow;
            await db.SaveChangesAsync(ct);
            return Results.NoContent();
        })
        .WithName("UploadReportFile");

        admin.MapDelete("/{slug}", async (string slug, AppDbContext db, CancellationToken ct) =>
        {
            var report = await db.Reports.FirstOrDefaultAsync(r => r.Slug == slug, ct);
            if (report is not null) db.Reports.Remove(report);
            db.ReportFiles.RemoveRange(await db.ReportFiles.Where(f => f.Slug == slug).ToListAsync(ct));
            await db.SaveChangesAsync(ct);
            return Results.NoContent();
        })
        .WithName("DeleteReport");

        return api;
    }

    private static void NoStore(HttpContext http)
    {
        http.Response.Headers.CacheControl = "private, no-store";
        http.Response.Headers["X-Robots-Tag"] = "noindex, nofollow";
    }
}
