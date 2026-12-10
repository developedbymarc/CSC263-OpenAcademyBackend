using System.ComponentModel.DataAnnotations;

namespace OpenAcademy.Controllers;

public sealed record CreateCategoryRequest([Required, StringLength(128, MinimumLength = 1)] string Name);

public sealed record UpdateCategoryRequest([Required, StringLength(128, MinimumLength = 1)] string Name);

public sealed record CategoryDto(int Id, string Name, string Slug);
