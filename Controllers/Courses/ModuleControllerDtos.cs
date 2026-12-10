using System.ComponentModel.DataAnnotations;
using OpenAcademy.Entities;

namespace OpenAcademy.Controllers;

public sealed record CreateModuleRequest(
    [Required, MaxLength(128)] string Title,
    [Required, MaxLength(1024)] string Description,
    [Range(0, int.MaxValue)] int Order);

public sealed record ModuleDto(
    Guid Id,
    Guid CourseId,
    string Title,
    string Description,
    int Order,
    ModuleStatus Status,
    IReadOnlyList<ModuleQuizDto> Quizzes)
{
    public static ModuleDto From(Entities.Courses.Module module) => new(
        module.Id,
        module.CourseId,
        module.Title,
        module.Description,
        module.Order,
        module.Status,
        module.Quizzes
            .OrderBy(quiz => quiz.CreatedAt)
            .ThenBy(quiz => quiz.Id)
            .Select(quiz => new ModuleQuizDto(quiz.Id, quiz.Title, quiz.Description))
            .ToArray());
}

public sealed record ModuleQuizDto(Guid Id, string Title, string Description);

