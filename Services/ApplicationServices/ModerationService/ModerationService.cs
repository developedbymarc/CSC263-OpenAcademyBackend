using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using OpenAcademy.Data;
using OpenAcademy.Entities;
using OpenAcademy.Entities.Administration;
using OpenAcademy.Entities.Moderation;

namespace OpenAcademy.Services.ApplicationServices.ModerationService;

public sealed class ModerationService(ApplicationDbContext dbContext)
{
    private static readonly Regex Whitespace = new(@"\s+", RegexOptions.Compiled);

    public async Task<bool> ScanAndFlagAsync(
        IEnumerable<string?> textInputs,
        string contentType,
        string contentId,
        CancellationToken ct)
    {
        var words = await dbContext.BannedWords.AsNoTracking()
            .Select(word => word.Word)
            .ToListAsync(ct);

        if (!ContainsBannedWord(textInputs, words))
            return false;

        await CreateReportAsync(
            null,
            contentType,
            contentId,
            ReportCreationReason.Profanity,
            "Automated text scan matched a managed banned word.",
            ct);
        return true;
    }

    public async Task<Report> CreateReportAsync(
        Guid? issuerId,
        string? contentType,
        string? contentId,
        ReportCreationReason reason,
        string? description,
        CancellationToken ct)
    {
        var report = new Report
        {
            IssuerId = issuerId,
            ContentType = contentType,
            ContentId = contentId,
            Reason = reason,
            Description = description
        };
        dbContext.Reports.Add(report);

        var moderatorIds = await dbContext.ModeratorProfiles
            .Select(profile => profile.UserId)
            .ToListAsync(ct);
        foreach (var moderatorId in moderatorIds)
            dbContext.ModeratorAlerts.Add(new ModeratorAlert
            {
                Report = report,
                ModeratorId = moderatorId,
                CreatedAt = DateTimeOffset.UtcNow
            });

        dbContext.AuditLogs.Add(new AuditLog
        {
            ActorId = issuerId,
            Action = issuerId.HasValue ? "Report.Created" : "Report.AutoFlagged",
            TargetType = contentType ?? "Report",
            TargetId = contentId ?? "unattached",
            Details = $"{{\"reason\":\"{reason}\",\"description\":{System.Text.Json.JsonSerializer.Serialize(description)}}}"
        });
        return report;
    }

    public static bool ContainsBannedWord(IEnumerable<string?> textInputs, IEnumerable<string> words)
    {
        var patterns = words
            .Where(word => !string.IsNullOrWhiteSpace(word))
            .Select(word => Normalize(word.Trim()))
            .Where(word => word.Length > 0)
            .Select(word =>
            {
                var phrasePattern = string.Join(@"[\s\p{P}]+",
                    word.Split(' ').Select(Regex.Escape));
                return new Regex(
                    $@"(?<![\p{{L}}\p{{N}}\p{{M}}_]){phrasePattern}(?![\p{{L}}\p{{N}}\p{{M}}_])",
                    RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
            })
            .ToArray();

        return textInputs
            .Where(text => !string.IsNullOrEmpty(text))
            .Any(text => patterns.Any(pattern => pattern.IsMatch(text!)));
    }

    public static string Normalize(string word) => Whitespace.Replace(word.Trim(), " ");
}
