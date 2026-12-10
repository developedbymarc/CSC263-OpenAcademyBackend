namespace OpenAcademy.Controllers;

public sealed record LessonCompletionDto(Guid LessonId, DateTimeOffset CompletedAt);

public sealed record LessonProgressDto(
    Guid LessonId,
    string LessonTitle,
    int Order,
    bool IsCompleted,
    DateTimeOffset? CompletedAt);

public sealed record ModuleProgressDto(
    Guid ModuleId,
    string ModuleTitle,
    int CompletedLessons,
    int TotalLessons,
    decimal CompletionPercentage,
    IReadOnlyList<LessonProgressDto> Lessons);

public sealed record ModuleCompletionRateDto(
    Guid ModuleId,
    string ModuleTitle,
    int CompletedLessons,
    int TotalLessons,
    decimal CompletionPercentage);

public sealed record CourseProgressDto(
    Guid CourseId,
    int CompletedLessons,
    int TotalLessons,
    decimal CompletionPercentage,
    IReadOnlyList<ModuleProgressDto> Modules);

public sealed record StudentCourseProgressDto(
    Guid StudentId,
    string StudentName,
    decimal CompletionPercentage,
    int CompletedLessons,
    int TotalLessons,
    IReadOnlyList<ModuleCompletionRateDto> Modules);
