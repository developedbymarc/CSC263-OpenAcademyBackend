using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using OpenAcademy.Constants;
using OpenAcademy.Data;
using OpenAcademy.Entities;
using OpenAcademy.Entities.Administration;
using OpenAcademy.Entities.Moderation;
using OpenAcademy.Responses;
using OpenAcademy.Services.ApplicationServices.ModerationService;

namespace OpenAcademy.Controllers.Moderation;

[ApiController]
[Authorize(Roles = $"{RoleNames.Moderator},{RoleNames.Admin}")]
[Route("moderation")]
public sealed class ModerationController(
    ApplicationDbContext dbContext) : ControllerBase
{
    [HttpGet("alerts")]
    [Authorize(Roles = RoleNames.Moderator)]
    public async Task<ActionResult<ApiResponse<IReadOnlyList<ModeratorAlertDto>>>> Alerts(
        [FromQuery] bool unreadOnly = false, CancellationToken ct = default)
    {
        if (!TryGetUserId(out var userId))
            return Forbid();

        var query = dbContext.ModeratorAlerts.AsNoTracking()
            .Where(alert => alert.ModeratorId == userId);
        if (unreadOnly)
            query = query.Where(alert => alert.ReadAt == null);
        var alerts = await query
            .OrderByDescending(alert => alert.CreatedAt)
            .Select(alert => new ModeratorAlertDto(
                alert.Id, alert.ReportId, alert.Report.ContentType, alert.Report.ContentId,
                alert.CreatedAt, alert.ReadAt))
            .ToListAsync(ct);
        return Ok(ApiResponse<IReadOnlyList<ModeratorAlertDto>>.Succeeded(alerts));
    }

    [HttpPost("alerts/{alertId:long}/read")]
    [Authorize(Roles = RoleNames.Moderator)]
    public async Task<ActionResult<ApiResponse>> MarkAlertRead(long alertId, CancellationToken ct)
    {
        if (!TryGetUserId(out var userId))
            return Forbid();

        var alert = await dbContext.ModeratorAlerts
            .FirstOrDefaultAsync(item => item.Id == alertId && item.ModeratorId == userId, ct);
        if (alert is null)
            return NotFound(ApiResponse.Failed("The alert was not found.", "ALERT_NOT_FOUND"));
        if (alert.ReadAt is null)
            alert.ReadAt = DateTimeOffset.UtcNow;
        await dbContext.SaveChangesAsync(ct);
        return Ok(ApiResponse.Succeeded("The alert was marked as read."));
    }

    [HttpGet("admin-alerts")]
    [Authorize(Roles = RoleNames.Admin)]
    public async Task<ActionResult<ApiResponse<IReadOnlyList<AdminModerationAlertDto>>>> AdminAlerts(
        [FromQuery] bool unreadOnly = false, CancellationToken ct = default)
    {
        if (!TryGetUserId(out var userId))
            return Forbid();

        var query = dbContext.AdminModerationAlerts.AsNoTracking()
            .Where(alert => alert.AdminId == userId);
        if (unreadOnly)
            query = query.Where(alert => alert.ReadAt == null);
        var alerts = await query
            .OrderByDescending(alert => alert.CreatedAt)
            .Select(alert => new AdminModerationAlertDto(
                alert.Id, alert.ReportId, alert.Report.ContentType, alert.Report.ContentId,
                alert.CreatedAt, alert.ReadAt))
            .ToListAsync(ct);
        return Ok(ApiResponse<IReadOnlyList<AdminModerationAlertDto>>.Succeeded(alerts));
    }

    [HttpPost("admin-alerts/{alertId:long}/read")]
    [Authorize(Roles = RoleNames.Admin)]
    public async Task<ActionResult<ApiResponse>> MarkAdminAlertRead(long alertId, CancellationToken ct)
    {
        if (!TryGetUserId(out var userId))
            return Forbid();

        var alert = await dbContext.AdminModerationAlerts
            .FirstOrDefaultAsync(item => item.Id == alertId && item.AdminId == userId, ct);
        if (alert is null)
            return NotFound(ApiResponse.Failed("The alert was not found.", "ALERT_NOT_FOUND"));
        if (alert.ReadAt is null)
            alert.ReadAt = DateTimeOffset.UtcNow;
        await dbContext.SaveChangesAsync(ct);
        return Ok(ApiResponse.Succeeded("The alert was marked as read."));
    }

    [HttpGet("reports")]
    public async Task<ActionResult<ApiResponse<IReadOnlyList<ReportDto>>>> Reports(CancellationToken ct)
    {
        if (!TryGetUserId(out var userId))
            return Forbid();

        IQueryable<Report> query = dbContext.Reports.AsNoTracking().Where(report => report.ClosedAt == null);
        if (User.IsInRole(RoleNames.Admin))
            query = query.Where(report => report.ElevatedToId == userId);
        else
            query = query.Where(report => report.ElevatedToId == null
                && (report.AssignedToId == null || report.AssignedToId == userId));

        var reports = (await query.OrderBy(report => report.CreatedAt).ToListAsync(ct))
            .Select(ReportDto.From).ToArray();
        return Ok(ApiResponse<IReadOnlyList<ReportDto>>.Succeeded(reports));
    }

    [HttpGet("reports/{reportId:long}")]
    public async Task<ActionResult<ApiResponse<ReportDto>>> GetReport(long reportId, CancellationToken ct)
    {
        if (!TryGetUserId(out var userId))
            return Forbid();

        var query = dbContext.Reports.AsNoTracking().Where(item => item.Id == reportId);
        query = User.IsInRole(RoleNames.Admin)
            ? query.Where(item => item.ElevatedToId == userId)
            : query.Where(item => item.ElevatedToId == null
                && (item.AssignedToId == null || item.AssignedToId == userId));
        var report = await query.FirstOrDefaultAsync(ct);
        return report is null
            ? NotFound(ApiResponse<ReportDto>.Failed("The report was not found.", "REPORT_NOT_FOUND"))
            : Ok(ApiResponse<ReportDto>.Succeeded(ReportDto.From(report)));
    }

    [HttpPost("reports/{reportId:long}/claim")]
    [Authorize(Roles = RoleNames.Moderator)]
    public async Task<ActionResult<ApiResponse<ReportDto>>> Claim(long reportId, CancellationToken ct)
    {
        if (!TryGetUserId(out var userId))
            return Forbid();

        var report = await dbContext.Reports.FirstOrDefaultAsync(item => item.Id == reportId, ct);
        if (report is null)
            return NotFound(ApiResponse<ReportDto>.Failed("The report was not found.", "REPORT_NOT_FOUND"));
        if (report.IsClosed || report.ElevatedToId is not null || report.AssignedToId is not null)
            return Conflict(ApiResponse<ReportDto>.Failed(
                "Only an open, unassigned report can be claimed.", "INVALID_REPORT_TRANSITION"));
        report.AssignedToId = userId;
        report.Version++;
        AddAudit(userId, "Report.Claimed", "Report", report.Id.ToString());
        try
        {
            await dbContext.SaveChangesAsync(ct);
        }
        catch (DbUpdateConcurrencyException)
        {
            return Conflict(ApiResponse<ReportDto>.Failed(
                "The report changed while you were claiming it.", "REPORT_CHANGED"));
        }
        return Ok(ApiResponse<ReportDto>.Succeeded(ReportDto.From(report)));
    }

    [HttpPost("reports/{reportId:long}/escalate")]
    [Authorize(Roles = RoleNames.Moderator)]
    public async Task<ActionResult<ApiResponse<ReportDto>>> Escalate(
        long reportId, [FromBody] EscalateReportRequest request, CancellationToken ct)
    {
        if (!TryGetUserId(out var userId))
            return Forbid();

        var report = await dbContext.Reports.FirstOrDefaultAsync(item => item.Id == reportId, ct);
        if (report is null)
            return NotFound(ApiResponse<ReportDto>.Failed("The report was not found.", "REPORT_NOT_FOUND"));
        if (report.IsClosed || report.AssignedToId != userId || report.ElevatedToId is not null)
            return Conflict(ApiResponse<ReportDto>.Failed(
                "Only an open report assigned to you can be escalated.", "INVALID_REPORT_TRANSITION"));

        var adminExists = await dbContext.AdminProfiles
            .AnyAsync(profile => profile.UserId == request.AdminId
                && profile.User.Status == AccountStatus.Active, ct);
        if (!adminExists)
            return BadRequest(ApiResponse<ReportDto>.Failed(
                "The selected active admin profile was not found.", "ADMIN_NOT_FOUND"));

        report.ElevatedToId = request.AdminId;
        report.Version++;
        dbContext.AdminModerationAlerts.Add(new AdminModerationAlert
        {
            Report = report,
            AdminId = request.AdminId,
            CreatedAt = DateTimeOffset.UtcNow
        });
        AddAudit(userId, "Report.Escalated", "Report", report.Id.ToString(),
            $"{{\"adminId\":\"{request.AdminId}\"}}");
        try
        {
            await dbContext.SaveChangesAsync(ct);
        }
        catch (DbUpdateConcurrencyException)
        {
            return Conflict(ApiResponse<ReportDto>.Failed(
                "The report changed while you were escalating it.", "REPORT_CHANGED"));
        }
        return Ok(ApiResponse<ReportDto>.Succeeded(ReportDto.From(report)));
    }

    [HttpPost("reports/{reportId:long}/resolve")]
    public async Task<ActionResult<ApiResponse<ReportDto>>> Resolve(
        long reportId, [FromBody] ResolveReportRequest request, CancellationToken ct)
    {
        if (!TryGetUserId(out var userId))
            return Forbid();
        if (!Enum.IsDefined(request.Reason))
            return BadRequest(ApiResponse<ReportDto>.Failed("A valid closure reason is required.", "INVALID_CLOSURE_REASON"));

        var report = await dbContext.Reports.FirstOrDefaultAsync(item => item.Id == reportId, ct);
        if (report is null)
            return NotFound(ApiResponse<ReportDto>.Failed("The report was not found.", "REPORT_NOT_FOUND"));
        if (report.IsClosed)
            return Conflict(ApiResponse<ReportDto>.Failed("The report is already closed.", "INVALID_REPORT_TRANSITION"));

        var isAdmin = User.IsInRole(RoleNames.Admin);
        var canResolve = isAdmin
            ? report.ElevatedToId == userId
            : User.IsInRole(RoleNames.Moderator)
              && report.ElevatedToId is null && report.AssignedToId == userId;
        if (!canResolve)
            return Conflict(ApiResponse<ReportDto>.Failed(
                "You may resolve only reports assigned to you at your review level.", "INVALID_REPORT_TRANSITION"));
        if (isAdmin && string.IsNullOrWhiteSpace(request.Note))
            return BadRequest(ApiResponse<ReportDto>.Failed(
                "Admins must document their decision in the closure note.", "DECISION_NOTE_REQUIRED"));

        // Dismissing a report restores held content only after every related case is closed.
        if (request.Reason == ReportClosureReason.Spam)
            await RestoreHeldContentAsync(report, ct);

        report.ClosedAt = DateTimeOffset.UtcNow;
        report.ClosedById = userId;
        report.ClosureReason = request.Reason;
        report.ClosureNote = string.IsNullOrWhiteSpace(request.Note) ? null : request.Note.Trim();
        report.Version++;
        AddAudit(userId, "Report.Resolved", "Report", report.Id.ToString(),
            System.Text.Json.JsonSerializer.Serialize(new { request.Reason, report.ClosureNote }));
        try
        {
            await dbContext.SaveChangesAsync(ct);
        }
        catch (DbUpdateConcurrencyException)
        {
            return Conflict(ApiResponse<ReportDto>.Failed(
                "The report changed while you were resolving it.", "REPORT_CHANGED"));
        }
        return Ok(ApiResponse<ReportDto>.Succeeded(ReportDto.From(report)));
    }

    [HttpGet("banned-words")]
    public async Task<ActionResult<ApiResponse<IReadOnlyList<BannedWordDto>>>> BannedWords(CancellationToken ct)
    {
        var words = await dbContext.BannedWords.AsNoTracking()
            .OrderBy(word => word.Word)
            .Select(word => new BannedWordDto(word.Id, word.Word))
            .ToListAsync(ct);
        return Ok(ApiResponse<IReadOnlyList<BannedWordDto>>.Succeeded(words));
    }

    [HttpPost("banned-words")]
    public async Task<ActionResult<ApiResponse<BannedWordDto>>> AddBannedWord(
        [FromBody] AddBannedWordRequest request, CancellationToken ct)
    {
        var word = ModerationService.Normalize(request.Word);
        if (word.Length is 0 or > 128 || !word.Any(char.IsLetterOrDigit))
            return BadRequest(ApiResponse<BannedWordDto>.Failed(
                "A banned word or phrase must contain a letter or digit and be at most 128 characters.",
                "INVALID_BANNED_WORD"));
        var normalized = word.ToUpperInvariant();
        if (await dbContext.BannedWords.AnyAsync(item => item.NormalizedWord == normalized, ct))
            return Conflict(ApiResponse<BannedWordDto>.Failed(
                "That banned word or phrase already exists.", "BANNED_WORD_EXISTS"));

        var entity = new BannedWord { Word = word, NormalizedWord = normalized };
        dbContext.BannedWords.Add(entity);
        var targetId = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(normalized)));
        AddAudit(GetCurrentUserId(), "Moderation.BannedWordAdded", "BannedWord", targetId,
            System.Text.Json.JsonSerializer.Serialize(new { word, normalizedWordHash = targetId }));
        await dbContext.SaveChangesAsync(ct);
        return StatusCode(StatusCodes.Status201Created,
            ApiResponse<BannedWordDto>.Succeeded(new BannedWordDto(entity.Id, entity.Word)));
    }

    [HttpDelete("banned-words/{wordId:int}")]
    public async Task<ActionResult<ApiResponse>> DeleteBannedWord(int wordId, CancellationToken ct)
    {
        var entity = await dbContext.BannedWords.FirstOrDefaultAsync(word => word.Id == wordId, ct);
        if (entity is null)
            return NotFound(ApiResponse.Failed("The banned word was not found.", "BANNED_WORD_NOT_FOUND"));
        var actorId = GetCurrentUserId();
        AddAudit(actorId, "Moderation.BannedWordRemoved", "BannedWord", wordId.ToString(),
            System.Text.Json.JsonSerializer.Serialize(new { entity.Word }));
        dbContext.BannedWords.Remove(entity);
        await dbContext.SaveChangesAsync(ct);
        return Ok(ApiResponse.Succeeded("The banned word was removed."));
    }

    private void AddAudit(Guid? actorId, string action, string targetType, string targetId, string? details = null) =>
        dbContext.AuditLogs.Add(new AuditLog
        {
            ActorId = actorId,
            Action = action,
            TargetType = targetType,
            TargetId = targetId,
            Details = details
        });

    private async Task RestoreHeldContentAsync(Report report, CancellationToken ct)
    {
        if (report.ContentType is null || report.ContentId is null
            || !Guid.TryParse(report.ContentId, out var contentId))
            return;

        var hasOtherOpenReports = await dbContext.Reports.AsNoTracking().AnyAsync(other =>
            other.Id != report.Id
            && other.ClosedAt == null
            && other.ContentId == report.ContentId
            && other.ContentType != null
            && other.ContentType.ToLower() == report.ContentType.ToLower(), ct);
        if (hasOtherOpenReports)
            return;

        switch (report.ContentType.ToLowerInvariant())
        {
            case "course":
                var course = await dbContext.Courses.FirstOrDefaultAsync(item => item.Id == contentId, ct);
                if (course?.Status == CourseStatus.ModerationHold)
                    course.Status = CourseStatus.Published;
                break;
            case "module":
                var module = await dbContext.Modules.FirstOrDefaultAsync(item => item.Id == contentId, ct);
                if (module?.Status == ModuleStatus.ModerationHold)
                    module.Status = ModuleStatus.Published;
                break;
            case "lesson":
                var lesson = await dbContext.Lessons.FirstOrDefaultAsync(item => item.Id == contentId, ct);
                if (lesson?.Status == LessonStatus.ModerationHold)
                    lesson.Status = LessonStatus.Published;
                break;
            case "quiz":
                var quiz = await dbContext.Quizzes.FirstOrDefaultAsync(item => item.Id == contentId, ct);
                if (quiz?.Status == QuizStatus.ModerationHold)
                    quiz.Status = QuizStatus.Published;
                break;
        }
    }

    private Guid? GetCurrentUserId() =>
        TryGetUserId(out var userId) ? userId : null;

    private bool TryGetUserId(out Guid userId)
    {
        var raw = User.FindFirstValue(ClaimTypes.NameIdentifier) ?? User.FindFirstValue("sub");
        return Guid.TryParse(raw, out userId);
    }
}

[ApiController]
[Authorize]
[Route("reports")]
public sealed class ReportsController(
    ApplicationDbContext dbContext,
    ModerationService moderationService) : ControllerBase
{
    [HttpPost]
    public async Task<ActionResult<ApiResponse<ReportDto>>> Create(
        [FromBody] CreateReportRequest request, CancellationToken ct)
    {
        if (!Enum.IsDefined(request.Reason))
            return BadRequest(ApiResponse<ReportDto>.Failed("A valid report reason is required.", "INVALID_REPORT_REASON"));
        if (!Guid.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier) ?? User.FindFirstValue("sub"), out var issuerId))
            return Forbid();
        if (!await ContentExistsAsync(request.ContentType, request.ContentId, ct))
            return NotFound(ApiResponse<ReportDto>.Failed("The reported content was not found.", "CONTENT_NOT_FOUND"));

        var report = await moderationService.CreateReportAsync(
            issuerId,
            NormalizeContentType(request.ContentType),
            Guid.Parse(request.ContentId).ToString(),
            request.Reason,
            request.Description?.Trim(),
            ct);
        await dbContext.SaveChangesAsync(ct);
        return StatusCode(StatusCodes.Status201Created,
            ApiResponse<ReportDto>.Succeeded(ReportDto.From(report)));
    }

    private async Task<bool> ContentExistsAsync(string contentType, string contentId, CancellationToken ct)
    {
        if (!Guid.TryParse(contentId, out var id))
            return false;
        return contentType.ToLowerInvariant() switch
        {
            "course" => await dbContext.Courses.AnyAsync(item => item.Id == id, ct),
            "module" => await dbContext.Modules.AnyAsync(item => item.Id == id, ct),
            "lesson" => await dbContext.Lessons.AnyAsync(item => item.Id == id, ct),
            "quiz" => await dbContext.Quizzes.AnyAsync(item => item.Id == id, ct),
            "quizquestion" => await dbContext.QuizQuestions.AnyAsync(item => item.Id == id, ct),
            "quizoption" => await dbContext.QuizOptions.AnyAsync(item => item.Id == id, ct),
            _ => false
        };
    }

    private static string NormalizeContentType(string contentType) =>
        contentType.ToLowerInvariant() switch
        {
            "course" => "Course",
            "module" => "Module",
            "lesson" => "Lesson",
            "quiz" => "Quiz",
            "quizquestion" => "QuizQuestion",
            "quizoption" => "QuizOption",
            _ => contentType
        };
}
