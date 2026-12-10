using System.ComponentModel.DataAnnotations;

namespace OpenAcademy.Entities.Courses;

public class QuizOption
{
    public Guid Id { get; set; } = Guid.NewGuid();
    [Required]
    public Guid QuestionId { get; set; }
    public QuizQuestion Question { get; set; } = null!;

    [Required, MaxLength(1024)]
    public string Text { get; set; } = null!;
    public bool IsCorrect { get; set; }
}
