using System.ComponentModel.DataAnnotations;

namespace OpenAcademy.Entities.Courses;

public class QuizAnswer
{
    [Required]
    public Guid AttemptId { get; set; }
    public QuizAttempt Attempt { get; set; } = null!;
    [Required]
    public Guid QuestionId { get; set; }
    public QuizQuestion Question { get; set; } = null!;
    [Required]
    public Guid SelectedOptionId { get; set; }
    public QuizOption SelectedOption { get; set; } = null!;
    public bool IsCorrect { get; set; }
}
