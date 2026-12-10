using System.ComponentModel.DataAnnotations;

namespace OpenAcademy.Entities.Courses;

public class Quiz : ITimestamped
{
    public Guid Id { get; set; } = Guid.NewGuid();
    [Required]
    public Guid CourseId { get; set; }
    public Course Course { get; set; } = null!;
    [Required]
    public Guid ModuleId { get; set; }
    public Module Module { get; set; } = null!;

    [Required, MaxLength(128)]
    public string Title { get; set; } = null!;
    [Required, MaxLength(1024)]
    public string Description { get; set; } = null!;
    public QuizStatus Status { get; set; } = QuizStatus.Published;
    [Range(0, 100)]
    public int PassingPercentage { get; set; }

    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
    public ICollection<QuizQuestion> Questions { get; } = new List<QuizQuestion>();
    public ICollection<QuizAttempt> Attempts { get; } = new List<QuizAttempt>();
}
