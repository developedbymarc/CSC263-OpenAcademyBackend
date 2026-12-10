using OpenAcademy.Entities.Users.RoleProfiles;

namespace OpenAcademy.Entities.Moderation;

public class AdminModerationAlert
{
    public long Id { get; set; }
    public long ReportId { get; set; }
    public Report Report { get; set; } = null!;
    public Guid AdminId { get; set; }
    public AdminProfile Admin { get; set; } = null!;
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset? ReadAt { get; set; }
}
