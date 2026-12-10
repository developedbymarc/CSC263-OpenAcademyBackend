using System.ComponentModel.DataAnnotations;

namespace OpenAcademy.Entities.Courses;

public class QuizQuestion
{
    public Guid Id { get; set; } = Guid.NewGuid();
    [Required]
    public Guid QuizId { get; set; }
    public Quiz Quiz { get; set; } = null!;

    [Required, MaxLength(1024)]
    public string Text { get; set; } = null!;
    [Range(0, int.MaxValue)]
    public int Order { get; set; }

    public ICollection<QuizOption> Options { get; } = new List<QuizOption>();
}
