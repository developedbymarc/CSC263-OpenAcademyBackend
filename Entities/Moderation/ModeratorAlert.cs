using OpenAcademy.Entities.Users.RoleProfiles;

namespace OpenAcademy.Entities.Moderation;

public class ModeratorAlert
{
    public long Id { get; set; }
    public long ReportId { get; set; }
    public Report Report { get; set; } = null!;
    public Guid ModeratorId { get; set; }
    public ModeratorProfile Moderator { get; set; } = null!;
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset? ReadAt { get; set; }
}
