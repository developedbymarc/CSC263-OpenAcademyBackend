using System.ComponentModel.DataAnnotations;
using OpenAcademy.Entities;

namespace OpenAcademy.Controllers;

public sealed record GetAllModeratorsDto(Guid UserId, string FirstName, string LastName, string Email);

public sealed record AdminUserListItemDto(
    Guid UserId,
    string UserName,
    string Email,
    string FirstName,
    string LastName,
    AccountStatus Status,
    DateTimeOffset CreatedAt,
    DateTimeOffset? StatusUpdatedAt,
    string? StatusUpdatedReason,
    IReadOnlyList<string> Roles,
    int OwnedCourseCount,
    int EnrollmentCount,
    int ActiveEnrollmentCount,
    int OpenReportCount);

public sealed record AdminCourseListItemDto(
    Guid CourseId,
    string Title,
    CourseStatus Status,
    Guid InstructorId,
    string InstructorName,
    string InstructorEmail,
    DateTimeOffset CreatedAt,
    DateTimeOffset UpdatedAt,
    int EnrollmentCount,
    int ActiveEnrollmentCount,
    int ModuleCount,
    int LessonCount,
    int OpenReportCount);

public sealed record AdminPageDto<T>(
    IReadOnlyList<T> Items,
    int Page,
    int PageSize,
    int TotalCount);

public sealed record UpdateAdminUserStatusRequest(
    [Required] AccountStatus? Status,
    [MaxLength(2048)] string? Reason = null);

public sealed record UpdateAdminCourseStatusRequest(
    [Required] CourseStatus? Status,
    [MaxLength(2048)] string? Reason = null);

public sealed record UpdateAdminModuleStatusRequest(
    [Required] ModuleStatus? Status,
    [MaxLength(2048)] string? Reason = null);

public sealed record UpdateAdminLessonStatusRequest(
    [Required] LessonStatus? Status,
    [MaxLength(2048)] string? Reason = null);

public sealed record AdminCountDto(string Name, int Count);

public sealed record AdminActivityDto(
    DateTimeOffset Timestamp,
    string Action,
    string TargetType,
    string TargetId,
    Guid? ActorId,
    string? ActorEmail);

public sealed record AdminPlatformReportDto(
    DateTimeOffset From,
    DateTimeOffset To,
    int TotalUsers,
    int TotalCourses,
    int TotalEnrollments,
    int TotalLessonCompletions,
    int TotalQuizAttempts,
    int TotalReports,
    int OpenReports,
    IReadOnlyList<AdminCountDto> UsersByRole,
    IReadOnlyList<AdminCountDto> UsersByStatus,
    IReadOnlyList<AdminCountDto> CoursesByStatus,
    IReadOnlyList<AdminCountDto> EnrollmentsByStatus,
    IReadOnlyList<AdminCountDto> ReportsByStatus,
    int NewUsers,
    int NewCourses,
    int NewEnrollments,
    int LessonCompletions,
    int QuizAttempts,
    int NewReports,
    int AuditEvents,
    IReadOnlyList<AdminCountDto> ActivityByAction,
    IReadOnlyList<AdminActivityDto> RecentActivity);