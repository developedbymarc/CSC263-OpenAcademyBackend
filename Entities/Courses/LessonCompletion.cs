namespace OpenAcademy.Entities.Courses;

public class LessonCompletion
{
    public Guid StudentId { get; set; }
    public Guid LessonId { get; set; }
    public DateTimeOffset CompletedAt { get; set; }

    public Lesson Lesson { get; set; } = null!;
}
