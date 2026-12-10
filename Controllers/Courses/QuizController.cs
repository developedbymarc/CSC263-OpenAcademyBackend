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
[Route("Courses/{courseId:guid}/Quizzes")]
public sealed class QuizController(ApplicationDbContext dbContext) : ControllerBase
{
    [HttpPost]
    [Authorize(Policy = PolicyNames.CanEditCourseContent)]
    public async Task<ActionResult<ApiResponse<QuizDto>>> Create(
        Guid courseId, [FromBody] CreateQuizRequest request, CancellationToken ct)
    {
        var course = await dbContext.Courses
            .FirstOrDefaultAsync(c => c.Id == courseId, ct);
        if (course is null)
            return NotFound(ApiResponse<QuizDto>.Failed("The course was not found.", "COURSE_NOT_FOUND"));

        if (request.Questions is null || request.Questions.Count == 0)
            return BadRequest(ApiResponse<QuizDto>.Failed("A quiz must contain at least one question.", "QUIZ_VALIDATION"));

        var quiz = new Quiz
        {
            CourseId = courseId,
            Title = request.Title,
            Description = request.Description,
            PassingPercentage = request.PassingPercentage
        };

        foreach (var questionRequest in request.Questions)
        {
            if (questionRequest.Options is null || questionRequest.Options.Count < 2)
                return BadRequest(ApiResponse<QuizDto>.Failed("Every question must contain at least two options.", "QUIZ_VALIDATION"));
            if (questionRequest.Options.Count(option => option.IsCorrect) != 1)
                return BadRequest(ApiResponse<QuizDto>.Failed("Every question must contain exactly one correct option.", "QUIZ_VALIDATION"));

            var question = new QuizQuestion
            {
                Quiz = quiz,
                Text = questionRequest.Text,
                Order = questionRequest.Order
            };
            foreach (var optionRequest in questionRequest.Options)
                question.Options.Add(new QuizOption
                {
                    Question = question,
                    Text = optionRequest.Text,
                    IsCorrect = optionRequest.IsCorrect
                });
            quiz.Questions.Add(question);
        }

        dbContext.Quizzes.Add(quiz);
        await dbContext.SaveChangesAsync(ct);

        return StatusCode(StatusCodes.Status201Created,
            ApiResponse<QuizDto>.Succeeded(ToDto(quiz)));
    }

    [HttpGet]
    [Authorize(Policy = PolicyNames.CanReadCourseContent)]
    public async Task<ActionResult<ApiResponse<IReadOnlyList<QuizDto>>>> List(
        Guid courseId, CancellationToken ct)
    {
        var quizzes = await dbContext.Quizzes.AsNoTracking()
            .Where(q => q.CourseId == courseId)
            .Include(q => q.Questions).ThenInclude(question => question.Options)
            .OrderBy(q => q.CreatedAt)
            .ThenBy(q => q.Id)
            .ToListAsync(ct);

        var isInstructor = TryGetCurrentUserId(out var userId)
            && await dbContext.Courses.AsNoTracking()
                .AnyAsync(c => c.Id == courseId && c.InstructorId == userId, ct);

        return Ok(ApiResponse<IReadOnlyList<QuizDto>>.Succeeded(
            quizzes.Select(q => ToDto(q, isInstructor)).ToArray()));
    }

    private static QuizDto ToDto(Quiz quiz, bool includeCorrectAnswers = false) => new(
        quiz.Id,
        quiz.CourseId,
        quiz.Title,
        quiz.Description,
        quiz.PassingPercentage,
        quiz.Questions
            .OrderBy(question => question.Order)
            .ThenBy(question => question.Id)
            .Select(question => new QuizQuestionDto(
                question.Id,
                question.Text,
                question.Order,
                question.Options
                    .OrderBy(option => option.Id)
                    .Select(option => new QuizOptionDto(option.Id, option.Text))
                    .ToArray()))
            .ToArray());

    private bool TryGetCurrentUserId(out Guid userId)
    {
        var raw = User.FindFirstValue(ClaimTypes.NameIdentifier) ?? User.FindFirstValue("sub");
        return Guid.TryParse(raw, out userId);
    }
}
