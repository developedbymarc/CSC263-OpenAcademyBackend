using System.ComponentModel.DataAnnotations;

namespace OpenAcademy.Controllers;

public sealed record CreateQuizOptionRequest(
    [Required, MaxLength(1024)] string Text,
    bool IsCorrect);

public sealed record CreateQuizQuestionRequest(
    [Required, MaxLength(1024)] string Text,
    [Range(0, int.MaxValue)] int Order,
    IReadOnlyCollection<CreateQuizOptionRequest> Options);

public sealed record CreateQuizRequest(
    [Required, MaxLength(128)] string Title,
    [Required, MaxLength(1024)] string Description,
    [Range(0, 100)] int PassingPercentage,
    IReadOnlyCollection<CreateQuizQuestionRequest> Questions);

public sealed record QuizOptionDto(Guid Id, string Text);
public sealed record QuizQuestionDto(Guid Id, string Text, int Order, IReadOnlyList<QuizOptionDto> Options);
public sealed record QuizDto(
    Guid Id,
    Guid CourseId,
    Guid ModuleId,
    string Title,
    string Description,
    int PassingPercentage,
    IReadOnlyList<QuizQuestionDto> Questions);

public sealed record SubmitQuizAnswerRequest(Guid QuestionId, Guid OptionId);
public sealed record SubmitQuizRequest(IReadOnlyCollection<SubmitQuizAnswerRequest> Answers);

public sealed record QuizAnswerResultDto(
    Guid QuestionId,
    Guid SelectedOptionId,
    bool IsCorrect);

public sealed record QuizAttemptDto(
    Guid Id,
    Guid QuizId,
    Guid StudentId,
    int Score,
    int TotalQuestions,
    int Percentage,
    bool Passed,
    DateTimeOffset SubmittedAt,
    IReadOnlyList<QuizAnswerResultDto> Answers);
