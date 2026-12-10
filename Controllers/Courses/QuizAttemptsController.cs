using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using OpenAcademy.Authorization;
using OpenAcademy.Constants;
using OpenAcademy.Data;
using OpenAcademy.Entities.Courses;
using OpenAcademy.Responses;

namespace OpenAcademy.Controllers;

[ApiController]
[Route("Quizzes/{quizId:guid}")]
public sealed class QuizAttemptsController(ApplicationDbContext dbContext) : ControllerBase
{
    [HttpGet]
    [Authorize(Policy = PolicyNames.CanReadCourseContent)]
    public async Task<ActionResult<ApiResponse<QuizDto>>> Get(
        Guid quizId, CancellationToken ct)
    {
        var quiz = await dbContext.Quizzes.AsNoTracking()
            .Include(q => q.Questions).ThenInclude(question => question.Options)
            .FirstOrDefaultAsync(q => q.Id == quizId, ct);
        if (quiz is null)
            return NotFound(ApiResponse<QuizDto>.Failed("The quiz was not found.", "QUIZ_NOT_FOUND"));

        var dto = new QuizDto(
            quiz.Id,
            quiz.CourseId,
            quiz.Title,
            quiz.Description,
            quiz.PassingPercentage,
            quiz.Questions.OrderBy(q => q.Order).ThenBy(q => q.Id)
                .Select(question => new QuizQuestionDto(
                    question.Id,
                    question.Text,
                    question.Order,
                    question.Options.OrderBy(o => o.Id)
                        .Select(option => new QuizOptionDto(option.Id, option.Text))
                        .ToArray()))
                .ToArray());
        return Ok(ApiResponse<QuizDto>.Succeeded(dto));
    }

    [HttpPost("attempts")]
    [Authorize(Roles = RoleNames.Student)]
    [Authorize(Policy = PolicyNames.CanReadCourseContent)]
    public async Task<ActionResult<ApiResponse<QuizAttemptDto>>> Submit(
        Guid quizId, [FromBody] SubmitQuizRequest request, CancellationToken ct)
    {
        if (!TryGetCurrentUserId(out var studentId))
            return StatusCode(StatusCodes.Status403Forbidden, ApiResponse.Failed(message: "Forbidden"));

        var studentExists = await dbContext.StudentProfiles
            .AnyAsync(profile => profile.UserId == studentId, ct);
        if (!studentExists)
            return StatusCode(StatusCodes.Status403Forbidden, ApiResponse.Failed(message: "Forbidden"));

        var quiz = await dbContext.Quizzes
            .Include(q => q.Questions).ThenInclude(question => question.Options)
            .FirstOrDefaultAsync(q => q.Id == quizId, ct);
        if (quiz is null)
            return NotFound(ApiResponse<QuizAttemptDto>.Failed("The quiz was not found.", "QUIZ_NOT_FOUND"));

        var answers = request.Answers ?? [];
        if (answers.Count != quiz.Questions.Count)
            return BadRequest(ApiResponse<QuizAttemptDto>.Failed(
                "An answer is required for every question.", "QUIZ_INCOMPLETE"));
        if (answers.Select(answer => answer.QuestionId).Distinct().Count() != answers.Count)
            return BadRequest(ApiResponse<QuizAttemptDto>.Failed(
                "A question cannot have more than one answer.", "QUIZ_DUPLICATE_ANSWER"));

        var questionsById = quiz.Questions.ToDictionary(question => question.Id);
        var attempt = new QuizAttempt
        {
            QuizId = quiz.Id,
            StudentId = studentId,
            TotalQuestions = quiz.Questions.Count,
            SubmittedAt = DateTimeOffset.UtcNow
        };

        foreach (var submitted in answers)
        {
            if (!questionsById.TryGetValue(submitted.QuestionId, out var question))
                return BadRequest(ApiResponse<QuizAttemptDto>.Failed(
                    "One or more questions do not belong to this quiz.", "QUIZ_INVALID_QUESTION"));

            var selected = question.Options.FirstOrDefault(option => option.Id == submitted.OptionId);
            if (selected is null)
                return BadRequest(ApiResponse<QuizAttemptDto>.Failed(
                    "One or more options do not belong to their question.", "QUIZ_INVALID_OPTION"));

            var isCorrect = selected.IsCorrect;
            if (isCorrect) attempt.Score++;
            attempt.Answers.Add(new QuizAnswer
            {
                Attempt = attempt,
                QuestionId = question.Id,
                SelectedOptionId = selected.Id,
                IsCorrect = isCorrect
            });
        }

        attempt.Percentage = attempt.TotalQuestions == 0
            ? 0
            : (attempt.Score * 100) / attempt.TotalQuestions;
        attempt.Passed = attempt.Percentage >= quiz.PassingPercentage;

        dbContext.QuizAttempts.Add(attempt);
        await dbContext.SaveChangesAsync(ct);

        var result = new QuizAttemptDto(
            attempt.Id,
            attempt.QuizId,
            attempt.StudentId,
            attempt.Score,
            attempt.TotalQuestions,
            attempt.Percentage,
            attempt.Passed,
            attempt.SubmittedAt,
            attempt.Answers.Select(answer => new QuizAnswerResultDto(
                answer.QuestionId,
                answer.SelectedOptionId,
                answer.IsCorrect)).ToArray());

        return StatusCode(StatusCodes.Status201Created,
            ApiResponse<QuizAttemptDto>.Succeeded(result));
    }

    [HttpGet("attempts/me")]
    [Authorize(Roles = RoleNames.Student)]
    [Authorize(Policy = PolicyNames.CanReadCourseContent)]
    public async Task<ActionResult<ApiResponse<IReadOnlyList<QuizAttemptDto>>>> MyAttempts(
        Guid quizId, CancellationToken ct)
    {
        if (!TryGetCurrentUserId(out var studentId))
            return StatusCode(StatusCodes.Status403Forbidden, ApiResponse.Failed(message: "Forbidden"));

        var attempts = await dbContext.QuizAttempts.AsNoTracking()
            .Where(attempt => attempt.QuizId == quizId && attempt.StudentId == studentId)
            .Include(attempt => attempt.Answers)
            .OrderByDescending(attempt => attempt.SubmittedAt)
            .ThenBy(attempt => attempt.Id)
            .ToListAsync(ct);

        var dtos = attempts.Select(attempt => new QuizAttemptDto(
            attempt.Id,
            attempt.QuizId,
            attempt.StudentId,
            attempt.Score,
            attempt.TotalQuestions,
            attempt.Percentage,
            attempt.Passed,
            attempt.SubmittedAt,
            attempt.Answers.Select(answer => new QuizAnswerResultDto(
                answer.QuestionId,
                answer.SelectedOptionId,
                answer.IsCorrect)).ToArray())).ToArray();

        return Ok(ApiResponse<IReadOnlyList<QuizAttemptDto>>.Succeeded(dtos));
    }

    private bool TryGetCurrentUserId(out Guid userId)
    {
        var raw = User.FindFirstValue(ClaimTypes.NameIdentifier) ?? User.FindFirstValue("sub");
        return Guid.TryParse(raw, out userId);
    }
}
