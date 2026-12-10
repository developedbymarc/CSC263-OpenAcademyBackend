using System.ComponentModel.DataAnnotations;
using OpenAcademy.Entities;
using OpenAcademy.Entities.Moderation;

namespace OpenAcademy.Controllers.Moderation;

public sealed record CreateReportRequest(
    [Required, StringLength(64)] string ContentType,
    [Required, StringLength(64)] string ContentId,
    ReportCreationReason Reason,
    [StringLength(512)] string? Description);

public sealed record ResolveReportRequest(
    ReportClosureReason Reason,
    [StringLength(2048)] string? Note);

public sealed record EscalateReportRequest([Required] Guid AdminId);

public sealed record AddBannedWordRequest([Required, StringLength(128, MinimumLength = 1)] string Word);

public sealed record ReportDto(
    long Id,
    Guid? IssuerId,
    string? ContentType,
    string? ContentId,
    string? Description,
    ReportCreationReason Reason,
    DateTimeOffset CreatedAt,
    Guid? AssignedToId,
    Guid? ElevatedToId,
    DateTimeOffset? ClosedAt,
    Guid? ClosedById,
    ReportClosureReason? ClosureReason,
    string? ClosureNote)
{
    public static ReportDto From(Report report) => new(
        report.Id, report.IssuerId, report.ContentType, report.ContentId, report.Description,
        report.Reason, report.CreatedAt, report.AssignedToId, report.ElevatedToId,
        report.ClosedAt, report.ClosedById, report.ClosureReason, report.ClosureNote);
}

public sealed record ModeratorAlertDto(
    long Id, long ReportId, string? ContentType, string? ContentId,
    DateTimeOffset CreatedAt, DateTimeOffset? ReadAt);

public sealed record AdminModerationAlertDto(
    long Id, long ReportId, string? ContentType, string? ContentId,
    DateTimeOffset CreatedAt, DateTimeOffset? ReadAt);

public sealed record BannedWordDto(int Id, string Word);
