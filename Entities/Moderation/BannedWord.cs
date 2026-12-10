using System.ComponentModel.DataAnnotations;

namespace OpenAcademy.Entities.Moderation;

public class BannedWord
{
    public int Id { get; set; }

    [Required, MaxLength(128)]
    public string Word { get; set; } = null!;

    [Required, MaxLength(128)]
    public string NormalizedWord { get; set; } = null!;
}
