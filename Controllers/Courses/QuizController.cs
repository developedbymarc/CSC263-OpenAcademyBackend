using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using OpenAcademy.Authorization;
using OpenAcademy.Constants;
using OpenAcademy.Data;
using OpenAcademy.Entities;
using OpenAcademy.Entities.Courses;
using OpenAcademy.Responses;
using OpenAcademy.Services.ApplicationServices.ModerationService;

namespace OpenAcademy.Controllers;

[ApiController]
[Route("Courses/{courseId:guid}/Modules/{moduleId:guid}/Quizzes")]
public sealed class QuizController(
    ApplicationDbContext dbContext,
    ModerationService moderationService) : ControllerBase
{
    [HttpPost]
    [Authorize(Policy = PolicyNames.CanEditCourseContent)]
    public async Task<ActionResult<ApiResponse<QuizDto>>> Create(
        Guid courseId, Guid moduleId, [FromBody] CreateQuizRequest request, CancellationToken ct)
    {
        var moduleExists = await dbContext.Modules.AsNoTracking()
            .AnyAsync(module => module.Id == moduleId && module.CourseId == courseId, ct);
        if (!moduleExists)
            return NotFound(ApiResponse<QuizDto>.Failed("The module was not found.", "MODULE_NOT_FOUND"));

        if (request.Questions is null || request.Questions.Count == 0)
            return BadRequest(ApiResponse<QuizDto>.Failed("A quiz must contain at least one question.", "QUIZ_VALIDATION"));

        var quiz = new Quiz
        {
            CourseId = courseId,
            ModuleId = moduleId,
            Title = request.Title,
            Description = request.Description,
            Status = QuizStatus.Published,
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

        var textInputs = new List<string?> { quiz.Title, quiz.Description };
        textInputs.AddRange(quiz.Questions.Select(question => question.Text));
        textInputs.AddRange(quiz.Questions.SelectMany(question => question.Options)
            .Select(option => option.Text));
        if (await moderationService.ScanAndFlagAsync(textInputs, "Quiz", quiz.Id.ToString(), ct))
            quiz.Status = QuizStatus.ModerationHold;

        dbContext.Quizzes.Add(quiz);
        await dbContext.SaveChangesAsync(ct);

        return StatusCode(StatusCodes.Status201Created,
            ApiResponse<QuizDto>.Succeeded(ToDto(quiz)));
    }

    [HttpGet]
    [Authorize(Policy = PolicyNames.CanReadCourseContent)]
    public async Task<ActionResult<ApiResponse<IReadOnlyList<QuizDto>>>> List(
        Guid courseId, Guid moduleId, CancellationToken ct)
    {
        var quizzes = await dbContext.Quizzes.AsNoTracking()
            .Where(q => q.CourseId == courseId && q.ModuleId == moduleId
                && q.Status == QuizStatus.Published)
            .Include(q => q.Questions).ThenInclude(question => question.Options)
            .OrderBy(q => q.CreatedAt)
            .ThenBy(q => q.Id)
            .ToListAsync(ct);

        return Ok(ApiResponse<IReadOnlyList<QuizDto>>.Succeeded(
            quizzes.Select(ToDto).ToArray()));
    }

    internal static QuizDto ToDto(Quiz quiz) => new(
        quiz.Id,
        quiz.CourseId,
        quiz.ModuleId,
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
}
