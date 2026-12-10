using System.ComponentModel.DataAnnotations;
using OpenAcademy.Entities.Users.RoleProfiles;

namespace OpenAcademy.Entities.Courses;

public class QuizAttempt
{
    public Guid Id { get; set; } = Guid.NewGuid();
    [Required]
    public Guid QuizId { get; set; }
    public Quiz Quiz { get; set; } = null!;
    [Required]
    public Guid StudentId { get; set; }
    public StudentProfile StudentProfile { get; set; } = null!;

    [Range(0, int.MaxValue)]
    public int Score { get; set; }
    [Range(0, int.MaxValue)]
    public int TotalQuestions { get; set; }
    [Range(0, 100)]
    public int Percentage { get; set; }
    public bool Passed { get; set; }
    public DateTimeOffset SubmittedAt { get; set; }

    public ICollection<QuizAnswer> Answers { get; } = new List<QuizAnswer>();
}
