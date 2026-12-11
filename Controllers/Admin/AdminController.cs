using System.Collections.ObjectModel;
using System.ComponentModel.DataAnnotations;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;
using OpenAcademy.Configuration.Options;
using OpenAcademy.Entities.Users;
using OpenAcademy.Responses;
using OpenAcademy.Services.ApplicationServices.TokenService;
using OpenAcademy.Services.ExternalServices.EmailService;
using OpenAcademy.Data;
using OpenAcademy.Constants;
using OpenAcademy.Utils;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.EntityFrameworkCore;
using Microsoft.IdentityModel.Protocols.Configuration;
using OpenAcademy.Entities.Users.RoleProfiles;
using OpenAcademy.Entities;
using OpenAcademy.Entities.Administration;
using OpenAcademy.Entities.Courses;
using OpenAcademy.Entities.Moderation;

namespace OpenAcademy.Controllers;

[ApiController]
[Authorize(Roles = RoleNames.Admin)]
[Route("[controller]")]
public class AdminController : ControllerBase
{
    // services
    private readonly ApplicationDbContext _dbContext;
    private readonly UserManager<ApplicationUser> _userManager;
    private readonly RoleManager<ApplicationRole> _roleManager;
    private readonly SignInManager<ApplicationUser> _signInManager;
    private readonly AbstractAccessTokenService _accessTokenService;
    private readonly AbstractRefreshTokenService _refreshTokenService;
    private readonly IAntiforgery _antiforgery;
    private readonly IEmailService _emailService;

    // options
    private readonly JwtOptions _jwtOptions;
    private readonly RefreshTokenOptions _refreshTokenOptions;
    private readonly FrontendOptions _frontendOptions;

    // utils
    private readonly ILogger<AdminController> _logger;
    private readonly LinkGenerator _linkGenerator;

    // local constants
    private const string ControllerName = "Admin";
    private const string ResetPasswordPath = "auth/reset-passw";

    public AdminController(
        ApplicationDbContext dbContext,
        UserManager<ApplicationUser> userManager,
        RoleManager<ApplicationRole> roleManager,
        SignInManager<ApplicationUser> signInManager,
        AbstractAccessTokenService accessTokenService,
        AbstractRefreshTokenService refreshTokenService,
        IAntiforgery antiforgery,
        IEmailService emailService,
        IOptions<FrontendOptions> frontendOptions,
        IOptions<JwtOptions> jwtOptions,
        IOptions<RefreshTokenOptions> refreshTokenOptions,
        ILogger<AdminController> logger,
        LinkGenerator linkGenerator)
    {
        _dbContext = dbContext;
        _userManager = userManager;
        _roleManager = roleManager;
        _signInManager = signInManager;
        _accessTokenService = accessTokenService;
        _refreshTokenService = refreshTokenService;
        _antiforgery = antiforgery;
        _emailService = emailService;
        _frontendOptions = frontendOptions.Value;
        _jwtOptions = jwtOptions.Value;
        _refreshTokenOptions = refreshTokenOptions.Value;
        _logger = logger;
        _linkGenerator = linkGenerator;
    }

    private Guid? GetCurrentUserId() =>
        Guid.TryParse(_userManager.GetUserId(User), out var id) ? id : null;

    [HttpGet("users")]
    public async Task<ActionResult<ApiResponse<AdminPageDto<AdminUserListItemDto>>>> GetUsers(
        [FromQuery, StringLength(256)] string? search,
        [FromQuery] AccountStatus? status,
        [FromQuery, StringLength(32)] string? role,
        [FromQuery, Range(1, 1_000_000)] int page = 1,
        [FromQuery, Range(1, 100)] int pageSize = 20,
        CancellationToken ct = default)
    {
        var query = _dbContext.Users.AsNoTracking();
        if (status.HasValue)
            query = query.Where(user => user.Status == status.Value);

        if (!string.IsNullOrWhiteSpace(role))
        {
            var roleName = role.Trim();
            if (!await _dbContext.Roles.AnyAsync(item => item.Name == roleName, ct))
                return BadRequest(ApiResponse<AdminPageDto<AdminUserListItemDto>>.Failed(
                    "The requested role does not exist.", "ROLE_NOT_FOUND"));
            query = query.Where(user => _dbContext.UserRoles.Any(userRole =>
                userRole.UserId == user.Id
                && _dbContext.Roles.Any(item => item.Id == userRole.RoleId && item.Name == roleName)));
        }

        if (!string.IsNullOrWhiteSpace(search))
        {
            var searchTerm = search.Trim();
            query = query.Where(user =>
                EF.Functions.ILike(user.Email!, $"%{searchTerm}%")
                || EF.Functions.ILike(user.UserName!, $"%{searchTerm}%")
                || EF.Functions.ILike(user.FirstName, $"%{searchTerm}%")
                || EF.Functions.ILike(user.LastName, $"%{searchTerm}%"));
        }

        var totalCount = await query.CountAsync(ct);
        var users = await query
            .OrderBy(user => user.Email)
            .ThenBy(user => user.Id)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .Select(user => new AdminUserListItemDto(
                user.Id,
                user.UserName ?? string.Empty,
                user.Email ?? string.Empty,
                user.FirstName,
                user.LastName,
                user.Status,
                user.CreatedAt,
                user.StatusUpdatedAt,
                user.StatusUpdatedReason,
                Array.Empty<string>(),
                _dbContext.Courses.Count(course => course.InstructorId == user.Id),
                _dbContext.Enrollments.Count(enrollment => enrollment.StudentId == user.Id),
                _dbContext.Enrollments.Count(enrollment =>
                    enrollment.StudentId == user.Id && enrollment.Status == EnrollmentStatus.Active),
                _dbContext.Reports.Count(report => report.IssuerId == user.Id && report.ClosedAt == null)))
            .ToListAsync(ct);

        var userIds = users.Select(user => user.UserId).ToArray();
        var rolesByUser = await (
                from userRole in _dbContext.UserRoles.AsNoTracking()
                join identityRole in _dbContext.Roles.AsNoTracking()
                    on userRole.RoleId equals identityRole.Id
                where userIds.Contains(userRole.UserId)
                select new { userRole.UserId, identityRole.Name })
            .ToListAsync(ct);
        var roleMap = rolesByUser
            .GroupBy(item => item.UserId)
            .ToDictionary(group => group.Key, group => (IReadOnlyList<string>)group
                .Select(item => item.Name ?? string.Empty)
                .OrderBy(name => name)
                .ToArray());
        var items = users.Select(user => user with
        {
            Roles = roleMap.GetValueOrDefault(user.UserId, Array.Empty<string>())
        }).ToArray();

        return Ok(ApiResponse<AdminPageDto<AdminUserListItemDto>>.Succeeded(
            new AdminPageDto<AdminUserListItemDto>(items, page, pageSize, totalCount)));
    }

    [HttpPatch("users/{userId:guid}/status")]
    public async Task<ActionResult<ApiResponse>> UpdateUserStatus(
        Guid userId,
        [FromBody] UpdateAdminUserStatusRequest request,
        CancellationToken ct)
    {
        if (request.Status is not (AccountStatus.Active or AccountStatus.Disabled))
            return BadRequest(ApiResponse.Failed(
                "Only Active and Disabled account statuses can be managed here.",
                "INVALID_ACCOUNT_STATUS"));
        var targetStatus = request.Status.Value;
        if (targetStatus == AccountStatus.Disabled && string.IsNullOrWhiteSpace(request.Reason))
            return BadRequest(ApiResponse.Failed(
                "A reason is required when disabling an account.", "STATUS_REASON_REQUIRED"));

        var actorId = GetCurrentUserId();
        if (actorId is null)
            return Forbid();
        if (actorId == userId)
            return Conflict(ApiResponse.Failed(
                "Administrators cannot disable or change their own account.", "SELF_STATUS_CHANGE"));

        var user = await _dbContext.Users.FirstOrDefaultAsync(item => item.Id == userId, ct);
        if (user is null)
            return NotFound(ApiResponse.Failed("The user was not found.", "USER_NOT_FOUND"));

        var protectedRole = await (
                from userRole in _dbContext.UserRoles
                join identityRole in _dbContext.Roles on userRole.RoleId equals identityRole.Id
                where userRole.UserId == userId
                    && (identityRole.Name == RoleNames.Admin || identityRole.Name == RoleNames.Root)
                select identityRole.Name)
            .FirstOrDefaultAsync(ct);
        if (protectedRole is not null)
            return Conflict(ApiResponse.Failed(
                "Admin and root accounts can only be managed by the root administrator.",
                "PROTECTED_ACCOUNT"));

        var previousStatus = user.Status;
        var now = DateTimeOffset.UtcNow;
        user.Status = targetStatus;
        user.StatusUpdatedAt = now;
        user.StatusUpdatedReason = string.IsNullOrWhiteSpace(request.Reason)
            ? (targetStatus == AccountStatus.Disabled
                ? "Account disabled by administrator."
                : "Account re-enabled by administrator.")
            : request.Reason.Trim();
        if (targetStatus == AccountStatus.Disabled)
        {
            user.LockoutEnabled = true;
            user.LockoutEnd = DateTimeOffset.MaxValue;
        }
        else
        {
            user.LockoutEnd = null;
            user.AccessFailedCount = 0;
        }
        _dbContext.AuditLogs.Add(new AuditLog
        {
            ActorId = actorId,
            Action = targetStatus == AccountStatus.Disabled ? "Admin.UserDisabled" : "Admin.UserEnabled",
            TargetType = "User",
            TargetId = user.Id.ToString(),
            Details = JsonSerializer.Serialize(new
            {
                previousStatus,
                newStatus = targetStatus,
                reason = user.StatusUpdatedReason
            })
        });
        await _dbContext.SaveChangesAsync(ct);

        if (targetStatus == AccountStatus.Disabled)
            await _refreshTokenService.RevokeAllForUserAsync(user.Id, ct);

        return Ok(ApiResponse.Succeeded(
            targetStatus == AccountStatus.Disabled ? "The user account was disabled." : "The user account was enabled."));
    }

    [HttpDelete("users/{userId:guid}")]
    public Task<ActionResult<ApiResponse>> DisableUser(Guid userId, CancellationToken ct) =>
        UpdateUserStatus(userId, new UpdateAdminUserStatusRequest(
            AccountStatus.Disabled,
            "Account disabled by administrator via account removal endpoint."), ct);

    [HttpGet("courses")]
    public async Task<ActionResult<ApiResponse<AdminPageDto<AdminCourseListItemDto>>>> GetCourses(
        [FromQuery, StringLength(256)] string? search,
        [FromQuery] CourseStatus? status,
        [FromQuery] Guid? instructorId,
        [FromQuery, Range(1, 1_000_000)] int page = 1,
        [FromQuery, Range(1, 100)] int pageSize = 20,
        CancellationToken ct = default)
    {
        var query = _dbContext.Courses.AsNoTracking();
        if (status.HasValue)
            query = query.Where(course => course.Status == status.Value);
        if (instructorId.HasValue)
            query = query.Where(course => course.InstructorId == instructorId.Value);
        if (!string.IsNullOrWhiteSpace(search))
        {
            var searchTerm = search.Trim();
            query = query.Where(course =>
                EF.Functions.ILike(course.Title, $"%{searchTerm}%")
                || EF.Functions.ILike(course.Description, $"%{searchTerm}%")
                || EF.Functions.ILike(course.InstructorProfile.User.Email!, $"%{searchTerm}%")
                || EF.Functions.ILike(course.InstructorProfile.User.FirstName, $"%{searchTerm}%")
                || EF.Functions.ILike(course.InstructorProfile.User.LastName, $"%{searchTerm}%"));
        }

        var totalCount = await query.CountAsync(ct);
        var items = await query
            .OrderBy(course => course.Title)
            .ThenBy(course => course.Id)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .Select(course => new AdminCourseListItemDto(
                course.Id,
                course.Title,
                course.Status,
                course.InstructorId,
                course.InstructorProfile.User.FirstName + " " + course.InstructorProfile.User.LastName,
                course.InstructorProfile.User.Email ?? string.Empty,
                course.CreatedAt,
                course.UpdatedAt,
                course.Enrollments.Count,
                course.Enrollments.Count(enrollment => enrollment.Status == EnrollmentStatus.Active),
                course.Modules.Count,
                course.Modules.Sum(module => module.Lessons.Count),
                _dbContext.Reports.Count(report =>
                    report.ClosedAt == null
                    && report.ContentId == course.Id.ToString()
                    && report.ContentType != null
                    && report.ContentType.ToLower() == "course")))
            .ToListAsync(ct);

        return Ok(ApiResponse<AdminPageDto<AdminCourseListItemDto>>.Succeeded(
            new AdminPageDto<AdminCourseListItemDto>(items, page, pageSize, totalCount)));
    }

    [HttpPatch("courses/{courseId:guid}/status")]
    public async Task<ActionResult<ApiResponse>> UpdateCourseStatus(
        Guid courseId,
        [FromBody] UpdateAdminCourseStatusRequest request,
        CancellationToken ct)
    {
        if (request.Status is null || !Enum.IsDefined(request.Status.Value))
            return BadRequest(ApiResponse.Failed("A valid course status is required.", "INVALID_COURSE_STATUS"));
        var targetStatus = request.Status.Value;

        var course = await _dbContext.Courses.FirstOrDefaultAsync(item => item.Id == courseId, ct);
        if (course is null)
            return NotFound(ApiResponse.Failed("The course was not found.", "COURSE_NOT_FOUND"));
        if ((course.Status == CourseStatus.ModerationHold
                && targetStatus != CourseStatus.ModerationHold)
            || targetStatus == CourseStatus.Published)
        {
            var hasOpenReports = await _dbContext.Reports.AsNoTracking().AnyAsync(report =>
                report.ClosedAt == null
                && report.ContentId == courseId.ToString()
                && report.ContentType != null
                && report.ContentType.ToLower() == "course", ct);
            if (hasOpenReports)
                return Conflict(ApiResponse.Failed(
                    "A course with open moderation reports cannot be published or restored from moderation hold.",
                    "COURSE_HAS_OPEN_REPORTS"));
        }
        if (targetStatus == CourseStatus.Draft
            && course.Status == CourseStatus.Published
            && await _dbContext.Enrollments.AnyAsync(enrollment =>
                enrollment.CourseId == courseId && enrollment.Status == EnrollmentStatus.Active, ct))
            return Conflict(ApiResponse.Failed(
                "A published course with active enrollments cannot be moved to draft. Put it on moderation hold if access must be suspended.",
                "COURSE_HAS_ACTIVE_ENROLLMENTS"));

        var previousStatus = course.Status;
        course.Status = targetStatus;
        _dbContext.AuditLogs.Add(new AuditLog
        {
            ActorId = GetCurrentUserId(),
            Action = "Admin.CourseStatusChanged",
            TargetType = "Course",
            TargetId = course.Id.ToString(),
            Details = JsonSerializer.Serialize(new
            {
                previousStatus,
                newStatus = targetStatus,
                reason = request.Reason?.Trim()
            })
        });
        await _dbContext.SaveChangesAsync(ct);
        return Ok(ApiResponse.Succeeded("The course status was updated."));
    }

    [HttpPatch("modules/{moduleId:guid}/status")]
    public async Task<ActionResult<ApiResponse>> UpdateModuleStatus(
        Guid moduleId,
        [FromBody] UpdateAdminModuleStatusRequest request,
        CancellationToken ct)
    {
        if (request.Status is null || !Enum.IsDefined(request.Status.Value))
            return BadRequest(ApiResponse.Failed("A valid module status is required.", "INVALID_MODULE_STATUS"));
        var targetStatus = request.Status.Value;

        var module = await _dbContext.Modules.FirstOrDefaultAsync(item => item.Id == moduleId, ct);
        if (module is null)
            return NotFound(ApiResponse.Failed("The module was not found.", "MODULE_NOT_FOUND"));
        if ((module.Status == ModuleStatus.ModerationHold
                && targetStatus != ModuleStatus.ModerationHold)
            || targetStatus == ModuleStatus.Published)
        {
            var hasOpenReports = await _dbContext.Reports.AsNoTracking().AnyAsync(report =>
                report.ClosedAt == null
                && report.ContentId == moduleId.ToString()
                && report.ContentType != null
                && report.ContentType.ToLower() == "module", ct);
            if (hasOpenReports)
                return Conflict(ApiResponse.Failed(
                    "A module with open moderation reports cannot be published or restored from moderation hold.",
                    "MODULE_HAS_OPEN_REPORTS"));
        }

        var previousStatus = module.Status;
        module.Status = targetStatus;
        _dbContext.AuditLogs.Add(new AuditLog
        {
            ActorId = GetCurrentUserId(),
            Action = "Admin.ModuleStatusChanged",
            TargetType = "Module",
            TargetId = module.Id.ToString(),
            Details = JsonSerializer.Serialize(new
            {
                previousStatus,
                newStatus = targetStatus,
                reason = request.Reason?.Trim()
            })
        });
        await _dbContext.SaveChangesAsync(ct);
        return Ok(ApiResponse.Succeeded("The module status was updated."));
    }

    [HttpPatch("lessons/{lessonId:guid}/status")]
    public async Task<ActionResult<ApiResponse>> UpdateLessonStatus(
        Guid lessonId,
        [FromBody] UpdateAdminLessonStatusRequest request,
        CancellationToken ct)
    {
        if (request.Status is null || !Enum.IsDefined(request.Status.Value))
            return BadRequest(ApiResponse.Failed("A valid lesson status is required.", "INVALID_LESSON_STATUS"));
        var targetStatus = request.Status.Value;

        var lesson = await _dbContext.Lessons.FirstOrDefaultAsync(item => item.Id == lessonId, ct);
        if (lesson is null)
            return NotFound(ApiResponse.Failed("The lesson was not found.", "LESSON_NOT_FOUND"));
        if ((lesson.Status == LessonStatus.ModerationHold
                && targetStatus != LessonStatus.ModerationHold)
            || targetStatus == LessonStatus.Published)
        {
            var hasOpenReports = await _dbContext.Reports.AsNoTracking().AnyAsync(report =>
                report.ClosedAt == null
                && report.ContentId == lessonId.ToString()
                && report.ContentType != null
                && report.ContentType.ToLower() == "lesson", ct);
            if (hasOpenReports)
                return Conflict(ApiResponse.Failed(
                    "A lesson with open moderation reports cannot be published or restored from moderation hold.",
                    "LESSON_HAS_OPEN_REPORTS"));
        }

        var previousStatus = lesson.Status;
        lesson.Status = targetStatus;
        _dbContext.AuditLogs.Add(new AuditLog
        {
            ActorId = GetCurrentUserId(),
            Action = "Admin.LessonStatusChanged",
            TargetType = "Lesson",
            TargetId = lesson.Id.ToString(),
            Details = JsonSerializer.Serialize(new
            {
                previousStatus,
                newStatus = targetStatus,
                reason = request.Reason?.Trim()
            })
        });
        await _dbContext.SaveChangesAsync(ct);
        return Ok(ApiResponse.Succeeded("The lesson status was updated."));
    }

    [HttpGet("dashboard")]
    public async Task<ActionResult<ApiResponse<AdminPlatformReportDto>>> Dashboard(CancellationToken ct) =>
        await GetPlatformReport(null, null, ct);

    [HttpGet("reports/platform")]
    public async Task<ActionResult<ApiResponse<AdminPlatformReportDto>>> PlatformReport(
        [FromQuery] DateTimeOffset? from,
        [FromQuery] DateTimeOffset? to,
        CancellationToken ct)
    {
        var now = DateTimeOffset.UtcNow;
        var reportTo = to ?? now;
        var reportFrom = from ?? reportTo.AddDays(-30);
        if (reportFrom > reportTo || reportTo > now.AddMinutes(5) || reportTo - reportFrom > TimeSpan.FromDays(366))
            return BadRequest(ApiResponse<AdminPlatformReportDto>.Failed(
                "The report range must be ordered, no longer than 366 days, and cannot end in the future.",
                "INVALID_REPORT_RANGE"));
        return await GetPlatformReport(reportFrom, reportTo, ct);
    }

    private async Task<ActionResult<ApiResponse<AdminPlatformReportDto>>> GetPlatformReport(
        DateTimeOffset? from,
        DateTimeOffset? to,
        CancellationToken ct)
    {
        var reportTo = to ?? DateTimeOffset.UtcNow;
        var reportFrom = from ?? reportTo.AddDays(-30);
        var userStatusCounts = await _dbContext.Users.AsNoTracking()
            .GroupBy(user => user.Status)
            .Select(group => new { Status = group.Key, Count = group.Count() })
            .ToListAsync(ct);
        var usersByStatus = userStatusCounts
            .Select(group => new AdminCountDto(group.Status.ToString(), group.Count))
            .ToArray();
        var userRoleCounts = await (
                from userRole in _dbContext.UserRoles.AsNoTracking()
                join identityRole in _dbContext.Roles.AsNoTracking()
                    on userRole.RoleId equals identityRole.Id
                group userRole by identityRole.Name into grouped
                select new { Name = grouped.Key, Count = grouped.Count() })
            .ToListAsync(ct);
        var usersByRole = userRoleCounts
            .Select(group => new AdminCountDto(group.Name ?? "Unknown", group.Count))
            .OrderBy(item => item.Name)
            .ToArray();
        var courseStatusCounts = await _dbContext.Courses.AsNoTracking()
            .GroupBy(course => course.Status)
            .Select(group => new { Status = group.Key, Count = group.Count() })
            .ToListAsync(ct);
        var coursesByStatus = courseStatusCounts
            .Select(group => new AdminCountDto(group.Status.ToString(), group.Count))
            .ToArray();
        var enrollmentStatusCounts = await _dbContext.Enrollments.AsNoTracking()
            .GroupBy(enrollment => enrollment.Status)
            .Select(group => new { Status = group.Key, Count = group.Count() })
            .ToListAsync(ct);
        var enrollmentsByStatus = enrollmentStatusCounts
            .Select(group => new AdminCountDto(group.Status.ToString(), group.Count))
            .ToArray();
        var totalReports = await _dbContext.Reports.CountAsync(ct);
        var openReports = await _dbContext.Reports.CountAsync(report => report.ClosedAt == null, ct);
        var reportsByStatus = new[]
        {
            new AdminCountDto("Open", openReports),
            new AdminCountDto("Closed", totalReports - openReports)
        };

        var auditQuery = _dbContext.AuditLogs.AsNoTracking()
            .Where(item => item.Timestamp >= reportFrom && item.Timestamp <= reportTo);
        var auditEvents = await auditQuery.CountAsync(ct);
        var activityCounts = await auditQuery
            .GroupBy(item => item.Action)
            .Select(group => new { Action = group.Key, Count = group.Count() })
            .ToListAsync(ct);
        var activityByAction = activityCounts
            .OrderByDescending(item => item.Count)
            .ThenBy(item => item.Action)
            .Take(20)
            .Select(item => new AdminCountDto(item.Action, item.Count))
            .ToArray();
        var recentActivity = await auditQuery
            .OrderByDescending(item => item.Timestamp)
            .ThenByDescending(item => item.Id)
            .Take(20)
            .Select(item => new AdminActivityDto(
                item.Timestamp, item.Action, item.TargetType, item.TargetId, item.ActorId, item.Actor!.Email))
            .ToListAsync(ct);

        var report = new AdminPlatformReportDto(
            reportFrom,
            reportTo,
            await _dbContext.Users.CountAsync(ct),
            await _dbContext.Courses.CountAsync(ct),
            await _dbContext.Enrollments.CountAsync(ct),
            await _dbContext.LessonCompletions.CountAsync(ct),
            await _dbContext.QuizAttempts.CountAsync(ct),
            totalReports,
            openReports,
            usersByRole,
            usersByStatus,
            coursesByStatus,
            enrollmentsByStatus,
            reportsByStatus,
            await _dbContext.Users.CountAsync(user => user.CreatedAt >= reportFrom && user.CreatedAt <= reportTo, ct),
            await _dbContext.Courses.CountAsync(course => course.CreatedAt >= reportFrom && course.CreatedAt <= reportTo, ct),
            await _dbContext.Enrollments.CountAsync(enrollment =>
                enrollment.EnrollmentDate >= reportFrom && enrollment.EnrollmentDate <= reportTo, ct),
            await _dbContext.LessonCompletions.CountAsync(completion =>
                completion.CompletedAt >= reportFrom && completion.CompletedAt <= reportTo, ct),
            await _dbContext.QuizAttempts.CountAsync(attempt =>
                attempt.SubmittedAt >= reportFrom && attempt.SubmittedAt <= reportTo, ct),
            await _dbContext.Reports.CountAsync(item =>
                item.CreatedAt >= reportFrom && item.CreatedAt <= reportTo, ct),
            auditEvents,
            activityByAction,
            recentActivity);
        return Ok(ApiResponse<AdminPlatformReportDto>.Succeeded(report));
    }

    // TODO: Invite instead of provisioning a role.
    //       Or provision a role and make them reset the password

    [HttpGet("moderators")]
    public async Task<ActionResult<ApiResponse<IEnumerable<GetAllModeratorsDto>>>> GetAllModerators()
    {
        var moderatorRole = await _dbContext.Roles
            .FirstOrDefaultAsync(r => r.Name == RoleNames.Moderator);

        if (moderatorRole is null)
            throw new InvalidConfigurationException("Moderator role does not exist.");

        var moderators = await _dbContext.UserRoles
            .Where(ur => ur.RoleId == moderatorRole.Id)
            .Join<IdentityUserRole<Guid>, ApplicationUser, Guid, GetAllModeratorsDto>(
                _dbContext.Users.Where(u => u.Status == AccountStatus.Active),
                ur => ur.UserId,
                user => user.Id,
                (ur, user) => new GetAllModeratorsDto(
                    UserId: user.Id,
                    FirstName: user.FirstName,
                    LastName: user.LastName,
                    Email: user.Email!
                ))
            .ToListAsync();

        return Ok(ApiResponse<IEnumerable<GetAllModeratorsDto>>.Succeeded(moderators));
    }

    [HttpPost("create-moderator")]
    public async Task<ActionResult<ApiResponse>> CreateModerator([FromBody] SignUpDto signUpDto)
    {
        // Validate input
        if (signUpDto.Password != signUpDto.ConfirmedPassword)
        {
            return BadRequest(ApiResponse.Failed("Passwords do not match."));
        }

        IdentityResult? failure = null;
        ApplicationUser? createdModerator = null;

        try
        {
            var strategy = _dbContext.Database.CreateExecutionStrategy();
            await strategy.ExecuteAsync(async () =>
            {
                failure = null;
                createdModerator = null;
                _dbContext.ChangeTracker.Clear();

                await using var tx = await _dbContext.Database.BeginTransactionAsync();

                var moderator = new ApplicationUser
                {
                    UserName = signUpDto.UserName,
                    Email = signUpDto.Email,
                    FirstName = signUpDto.FirstName,
                    LastName = signUpDto.LastName,
                    EmailConfirmed = true,
                    CreatedAt = DateTimeOffset.UtcNow
                };

                var createResult = await _userManager.CreateAsync(moderator, signUpDto.Password);
                if (!createResult.Succeeded)
                {
                    failure = createResult;
                    await tx.RollbackAsync();
                    return;
                }

                var roleResult = await _userManager.AddToRoleAsync(moderator, RoleNames.Moderator);
                if (!roleResult.Succeeded)
                {
                    failure = roleResult;
                    await tx.RollbackAsync();
                    return;
                }

                await _dbContext.ModeratorProfiles.AddAsync(new ModeratorProfile
                    { UserId = moderator.Id, CreatedAt = DateTimeOffset.UtcNow });
                _dbContext.AuditLogs.Add(new AuditLog
                {
                    ActorId = GetCurrentUserId(),
                    Action = "Admin.ModeratorCreated",
                    TargetType = "User",
                    TargetId = moderator.Id.ToString(),
                    Details = JsonSerializer.Serialize(new { role = RoleNames.Moderator })
                });
                await _dbContext.SaveChangesAsync();

                await tx.CommitAsync();
                createdModerator = moderator;
            });
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Moderator creation failed unexpectedly");
            return StatusCode(
                StatusCodes.Status500InternalServerError,
                ApiResponse.Failed(
                    code: "CREATE_MODERATOR",
                    message: "Something went wrong while creating the moderator user",
                    details: failure?.ToDetails()
                )
            );
        }

        if (failure is not null)
        {
            return BadRequest(ApiResponse.Failed(
                code: "CREATE_MODERATOR",
                message: "Could not create a new moderator user",
                details: failure.ToDetails())
            );
        }

        var resetPasswdToken = await _userManager.GeneratePasswordResetTokenAsync(createdModerator!);
        var encodedToken = WebEncoders.Base64UrlEncode(Encoding.UTF8.GetBytes(resetPasswdToken));
        var escapedUserId = Uri.EscapeDataString(createdModerator!.Id.ToString());
        var acceptLink =
            $"{_frontendOptions.Origin}/{ResetPasswordPath}?token={encodedToken}&userId={escapedUserId}";

        try
        {
            await _emailService.SendTemplatedEmailAsync(
                EEmailTemplate.PrivilegedRoleAssignmentNotification,
                new
                {
                    first_name = createdModerator!.FirstName,
                    role = RoleNames.Moderator,
                    accept_link = acceptLink
                },
                createdModerator.Email!);

            _logger.LogInformation("Admin user created successfully: {AdminEmail}", createdModerator.Email);
            return StatusCode(StatusCodes.Status201Created,
                ApiResponse.Succeeded("Admin user created successfully.")
            );
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Could not send email notification for user {UserId}", createdModerator!.Id);
            return StatusCode(StatusCodes.Status201Created,
                ApiResponse.Failed(
                    code: "EMAIL_NOTIFICATION",
                    message: "Admin registered successfully, but email notification failed to send",
                    details: new ReadOnlyDictionary<string, string[]>(new Dictionary<string, string[]>
                    {
                        { ex.Source ?? "error", [ex.Message] }
                    }))
            );
        }
    }

    [HttpDelete("delete-moderator/{moderatorId:guid}")]
    public async Task<ActionResult<ApiResponse>> DeleteModerator([FromRoute] Guid moderatorId)
    {
        IdentityResult? failure = null;
        ApplicationUser? disabledModerator = null;
        var targetWasProtected = false;

        try
        {
            var strategy = _dbContext.Database.CreateExecutionStrategy();
            await strategy.ExecuteAsync(async () =>
            {
                failure = null;
                disabledModerator = null;
                _dbContext.ChangeTracker.Clear();

                await using var tx = await _dbContext.Database.BeginTransactionAsync();

                var moderator = await _userManager.FindByIdAsync(moderatorId.ToString());
                if (moderator is null)
                {
                    await tx.RollbackAsync();
                    return;
                }
                var isModerator = await _userManager.IsInRoleAsync(moderator, RoleNames.Moderator);
                var isPrivileged = await _userManager.IsInRoleAsync(moderator, RoleNames.Admin)
                    || await _userManager.IsInRoleAsync(moderator, RoleNames.Root);
                if (!isModerator || isPrivileged || GetCurrentUserId() == moderator.Id)
                {
                    targetWasProtected = true;
                    await tx.RollbackAsync();
                    return;
                }

                var now = DateTimeOffset.UtcNow;
                var previousStatus = moderator.Status;
                moderator.Status = AccountStatus.Disabled;
                moderator.StatusUpdatedAt = now;
                moderator.StatusUpdatedReason = "Account disabled by administrator.";
                moderator.LockoutEnabled = true;
                moderator.LockoutEnd = DateTimeOffset.MaxValue;

                var updateResult = await _userManager.UpdateAsync(moderator);
                if (!updateResult.Succeeded)
                {
                    failure = updateResult;
                    await tx.RollbackAsync();
                    return;
                }

                await _refreshTokenService.RevokeAllForUserAsync(moderator.Id);
                _dbContext.AuditLogs.Add(new AuditLog
                {
                    ActorId = GetCurrentUserId(),
                    Action = "Admin.ModeratorDisabled",
                    TargetType = "User",
                    TargetId = moderator.Id.ToString(),
                    Details = JsonSerializer.Serialize(new
                    {
                        previousStatus,
                        newStatus = moderator.Status,
                        reason = moderator.StatusUpdatedReason
                    })
                });
                await _dbContext.SaveChangesAsync();

                await tx.CommitAsync();
                disabledModerator = moderator;
            });
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Moderator deactivation failed unexpectedly");
            return StatusCode(
                StatusCodes.Status500InternalServerError,
                ApiResponse.Failed(
                    code: "DELETE_MODERATOR",
                    message: "Something went wrong while disabling the moderator user",
                    details: failure?.ToDetails()
                )
            );
        }

        if (disabledModerator is null && failure is null)
        {
            if (targetWasProtected)
                return Conflict(ApiResponse.Failed(
                    "Only non-privileged moderator accounts other than your own can be disabled here.",
                    "PROTECTED_ACCOUNT"));
            return NotFound(ApiResponse.Failed("Moderator user not found."));
        }

        if (failure is not null)
        {
            return BadRequest(ApiResponse.Failed(
                code: "DELETE_MODERATOR",
                message: "Could not disable the moderator user",
                details: failure.ToDetails())
            );
        }

        try
        {
            await _emailService.SendTemplatedEmailAsync(
                EEmailTemplate.AccountDeactivationNotification,
                new { first_name = disabledModerator!.FirstName },
                disabledModerator.Email!);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Could not send deactivation notification for user {UserId}", disabledModerator!.Id);
        }

        _logger.LogInformation("Moderator user disabled successfully: {ModeratorEmail}", disabledModerator!.Email);
        return Ok(ApiResponse.Succeeded("Moderator user disabled successfully."));
    }
}
