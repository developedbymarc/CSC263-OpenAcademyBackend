using System.Security.Claims;
using System.Globalization;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using OpenAcademy.Constants;
using OpenAcademy.Data;
using OpenAcademy.Entities;
using OpenAcademy.Entities.Courses;
using OpenAcademy.Responses;
using OpenAcademy.Services.ApplicationServices.CertificateTemplateStore;

namespace OpenAcademy.Controllers;

[ApiController]
[Route("Courses/{courseId:guid}/Progress")]
public sealed class CourseProgressController(
    ApplicationDbContext dbContext,
    CourseCertificateTemplateStore certificateTemplateStore) : ControllerBase
{
    [HttpPost("~/Courses/{courseId:guid}/Modules/{moduleId:guid}/Lessons/{lessonId:guid}/completion")]
    [Authorize(Roles = RoleNames.Student)]
    [Authorize(Policy = PolicyNames.CanReadCourseContent)]
    public async Task<ActionResult<ApiResponse<LessonCompletionDto>>> CompleteLesson(
        Guid courseId, Guid moduleId, Guid lessonId, CancellationToken ct)
    {
        if (!TryGetCurrentUserId(out var studentId))
            return StatusCode(StatusCodes.Status403Forbidden, ApiResponse.Failed(message: "Forbidden"));

        var lessonExists = await dbContext.Lessons.AsNoTracking().AnyAsync(lesson =>
            lesson.Id == lessonId
            && lesson.ModuleId == moduleId
            && lesson.Module.CourseId == courseId, ct);
        if (!lessonExists)
            return NotFound(ApiResponse<LessonCompletionDto>.Failed(
                "The lesson was not found.", "LESSON_NOT_FOUND"));

        var completion = await dbContext.LessonCompletions
            .FirstOrDefaultAsync(item => item.StudentId == studentId && item.LessonId == lessonId, ct);
        if (completion is null)
        {
            completion = new LessonCompletion
            {
                StudentId = studentId,
                LessonId = lessonId,
                CompletedAt = DateTimeOffset.UtcNow
            };
            dbContext.LessonCompletions.Add(completion);
            await dbContext.SaveChangesAsync(ct);
        }

        return Ok(ApiResponse<LessonCompletionDto>.Succeeded(
            new LessonCompletionDto(completion.LessonId, completion.CompletedAt)));
    }

    [HttpGet("Me")]
    [Authorize(Roles = RoleNames.Student)]
    [Authorize(Policy = PolicyNames.CanReadCourseContent)]
    public async Task<ActionResult<ApiResponse<CourseProgressDto>>> MyProgress(
        Guid courseId, CancellationToken ct)
    {
        if (!TryGetCurrentUserId(out var studentId))
            return StatusCode(StatusCodes.Status403Forbidden, ApiResponse.Failed(message: "Forbidden"));

        var progress = await GetProgressAsync(courseId, studentId, ct);
        if (progress is null)
            return NotFound(ApiResponse<CourseProgressDto>.Failed(
                "The course was not found.", "COURSE_NOT_FOUND"));

        return Ok(ApiResponse<CourseProgressDto>.Succeeded(progress));
    }

    [HttpGet("Certificate")]
    [Authorize(Roles = RoleNames.Student)]
    [Authorize(Policy = PolicyNames.CanReadCourseContent)]
    [Produces("text/html")]
    public async Task<IActionResult> Certificate(Guid courseId, CancellationToken ct)
    {
        if (!TryGetCurrentUserId(out var studentId))
            return Forbid();

        var course = await dbContext.Courses.AsNoTracking()
            .Where(item => item.Id == courseId)
            .Select(item => new
            {
                item.Title,
                InstructorName = item.InstructorProfile.User.FirstName + " "
                    + item.InstructorProfile.User.LastName
            })
            .SingleOrDefaultAsync(ct);
        if (course is null)
            return NotFound(ApiResponse.Failed("The course was not found.", "COURSE_NOT_FOUND"));

        var progress = await GetProgressAsync(courseId, studentId, ct);
        if (progress is null || progress.TotalLessons == 0
            || progress.CompletedLessons != progress.TotalLessons)
            return Conflict(ApiResponse.Failed(
                "Complete all published course lessons before requesting a certificate.",
                "COURSE_NOT_COMPLETED"));

        var publishedQuizzes = await dbContext.Quizzes.AsNoTracking()
            .Where(quiz => quiz.CourseId == courseId
                && quiz.Status == QuizStatus.Published
                && quiz.Module.Status == ModuleStatus.Published)
            .Select(quiz => new
            {
                quiz.Id,
                quiz.PassingPercentage,
                QuestionCount = quiz.Questions.Count()
            })
            .ToListAsync(ct);
        if (publishedQuizzes.Count > 0)
        {
            var quizIds = publishedQuizzes.Select(quiz => quiz.Id).ToArray();
            var attempts = await dbContext.QuizAttempts.AsNoTracking()
                .Where(attempt => attempt.StudentId == studentId
                    && quizIds.Contains(attempt.QuizId))
                .Select(attempt => new
                {
                    attempt.QuizId,
                    attempt.Passed,
                    attempt.Percentage,
                    attempt.TotalQuestions,
                    AnswerCount = attempt.Answers.Count()
                })
                .ToListAsync(ct);
            var quizzesById = publishedQuizzes.ToDictionary(quiz => quiz.Id);
            var passedQuizIds = attempts
                .Where(attempt =>
                    quizzesById.TryGetValue(attempt.QuizId, out var quiz)
                    && quiz.QuestionCount > 0
                    && attempt.Passed
                    && attempt.Percentage >= quiz.PassingPercentage
                    && attempt.TotalQuestions == quiz.QuestionCount
                    && attempt.AnswerCount == quiz.QuestionCount)
                .Select(attempt => attempt.QuizId)
                .ToHashSet();

            if (publishedQuizzes.Any(quiz => !passedQuizIds.Contains(quiz.Id)))
                return Conflict(ApiResponse.Failed(
                    "Pass every published course quiz before requesting a certificate.",
                    "COURSE_QUIZZES_NOT_COMPLETED"));
        }

        var studentName = await dbContext.Users.AsNoTracking()
            .Where(user => user.Id == studentId)
            .Select(user => user.FirstName + " " + user.LastName)
            .SingleOrDefaultAsync(ct);
        if (studentName is null)
            return Forbid();

        var completedAt = await dbContext.LessonCompletions.AsNoTracking()
            .Where(completion => completion.StudentId == studentId
                && completion.Lesson.Module.CourseId == courseId
                && completion.Lesson.Module.Status == ModuleStatus.Published
                && completion.Lesson.Status == LessonStatus.Published)
            .Select(completion => (DateTimeOffset?)completion.CompletedAt)
            .MaxAsync(ct);
        if (completedAt is null)
            return Conflict(ApiResponse.Failed(
                "The completion record could not be found.", "COURSE_COMPLETION_MISSING"));

        var html = certificateTemplateStore.Render(new CourseCertificateData(
            studentName,
            course.Title,
            course.InstructorName,
            completedAt.Value.ToString("MMMM d, yyyy", CultureInfo.InvariantCulture)));
        return Content(html, "text/html; charset=utf-8");
    }

    [HttpGet("Students")]
    [Authorize(Roles = RoleNames.Instructor)]
    [Authorize(Policy = PolicyNames.CanReadCourseContent)]
    public async Task<ActionResult<ApiResponse<IReadOnlyList<StudentCourseProgressDto>>>> EnrolledStudents(
        Guid courseId, CancellationToken ct)
    {
        if (!TryGetCurrentUserId(out var instructorId))
            return StatusCode(StatusCodes.Status403Forbidden, ApiResponse.Failed(message: "Forbidden"));

        if (!await dbContext.Courses.AsNoTracking()
                .AnyAsync(course => course.Id == courseId && course.InstructorId == instructorId, ct))
            return Forbid();

        var modules = await GetModuleLessonCountsAsync(courseId, ct);
        var enrollments = await dbContext.Enrollments.AsNoTracking()
            .Where(enrollment => enrollment.CourseId == courseId
                && enrollment.Status == EnrollmentStatus.Active)
            .OrderBy(enrollment => enrollment.StudentId)
            .Select(enrollment => new
            {
                enrollment.StudentId,
                enrollment.StudentProfile.User.FirstName,
                enrollment.StudentProfile.User.LastName
            })
            .ToListAsync(ct);
        var studentIds = enrollments.Select(enrollment => enrollment.StudentId).ToArray();
        var completionCounts = await dbContext.LessonCompletions.AsNoTracking()
            .Where(completion => studentIds.Contains(completion.StudentId)
                && completion.Lesson.Module.CourseId == courseId
                && completion.Lesson.Status == LessonStatus.Published
                && completion.Lesson.Module.Status == ModuleStatus.Published)
            .GroupBy(completion => new { completion.StudentId, completion.Lesson.ModuleId })
            .Select(group => new
            {
                group.Key.StudentId,
                group.Key.ModuleId,
                Completed = group.Count()
            })
            .ToListAsync(ct);
        var countsByStudent = completionCounts
            .GroupBy(count => count.StudentId)
            .ToDictionary(group => group.Key, group => group.ToDictionary(
                count => count.ModuleId, count => count.Completed));
        var totalLessons = modules.Sum(module => module.TotalLessons);

        var result = enrollments.Select(enrollment =>
        {
            countsByStudent.TryGetValue(enrollment.StudentId, out var counts);
            var moduleProgress = modules.Select(module =>
            {
                var completed = counts?.GetValueOrDefault(module.Id) ?? 0;
                return new ModuleCompletionRateDto(
                    module.Id, module.Title, completed, module.TotalLessons,
                    Percentage(completed, module.TotalLessons));
            }).ToArray();
            var totalCompleted = moduleProgress.Sum(module => module.CompletedLessons);
            return new StudentCourseProgressDto(
                enrollment.StudentId,
                $"{enrollment.FirstName} {enrollment.LastName}",
                Percentage(totalCompleted, totalLessons),
                totalCompleted,
                totalLessons,
                moduleProgress);
        }).ToArray();

        return Ok(ApiResponse<IReadOnlyList<StudentCourseProgressDto>>.Succeeded(result));
    }

    private async Task<CourseProgressDto?> GetProgressAsync(
        Guid courseId, Guid studentId, CancellationToken ct)
    {
        var modules = await GetModuleLessonCountsAsync(courseId, ct);
        var courseExists = await dbContext.Courses.AsNoTracking()
            .AnyAsync(course => course.Id == courseId, ct);
        if (!courseExists) return null;

        var moduleIds = modules.Select(module => module.Id).ToArray();
        var lessons = await dbContext.Lessons.AsNoTracking()
            .Where(lesson => moduleIds.Contains(lesson.ModuleId)
                && lesson.Status == LessonStatus.Published)
            .OrderBy(lesson => lesson.Order)
            .ThenBy(lesson => lesson.Id)
            .Select(lesson => new
            {
                lesson.Id,
                lesson.ModuleId,
                lesson.Title,
                lesson.Order
            })
            .ToListAsync(ct);
        var lessonIds = lessons.Select(lesson => lesson.Id).ToArray();
        var completedAtByLesson = await dbContext.LessonCompletions.AsNoTracking()
            .Where(completion => completion.StudentId == studentId
                && lessonIds.Contains(completion.LessonId))
            .ToDictionaryAsync(completion => completion.LessonId,
                completion => completion.CompletedAt, ct);

        var moduleProgress = modules.Select(module =>
        {
            var moduleLessons = lessons
                .Where(lesson => lesson.ModuleId == module.Id)
                .Select(lesson =>
                {
                    var isCompleted = completedAtByLesson.TryGetValue(
                        lesson.Id, out var completedAt);
                    return new LessonProgressDto(
                        lesson.Id,
                        lesson.Title,
                        lesson.Order,
                        isCompleted,
                        isCompleted ? completedAt : null);
                })
                .ToArray();
            var completed = moduleLessons.Count(lesson => lesson.IsCompleted);
            return new ModuleProgressDto(
                module.Id, module.Title, completed, module.TotalLessons,
                Percentage(completed, module.TotalLessons), moduleLessons);
        }).ToArray();
        var totalCompleted = moduleProgress.Sum(module => module.CompletedLessons);
        var totalLessons = modules.Sum(module => module.TotalLessons);
        return new CourseProgressDto(
            courseId, totalCompleted, totalLessons,
            Percentage(totalCompleted, totalLessons), moduleProgress);
    }

    private Task<List<ModuleLessonCount>> GetModuleLessonCountsAsync(Guid courseId, CancellationToken ct) =>
        dbContext.Modules.AsNoTracking()
            .Where(module => module.CourseId == courseId && module.Status == ModuleStatus.Published)
            .OrderBy(module => module.Order)
            .ThenBy(module => module.Id)
            .Select(module => new ModuleLessonCount(
                module.Id, module.Title,
                module.Lessons.Count(lesson => lesson.Status == LessonStatus.Published)))
            .ToListAsync(ct);

    private static decimal Percentage(int completed, int total) =>
        total == 0 ? 0 : Math.Round(completed * 100m / total, 2);

    private bool TryGetCurrentUserId(out Guid userId)
    {
        var raw = User.FindFirstValue(ClaimTypes.NameIdentifier) ?? User.FindFirstValue("sub");
        return Guid.TryParse(raw, out userId);
    }

    private sealed record ModuleLessonCount(Guid Id, string Title, int TotalLessons);
}
