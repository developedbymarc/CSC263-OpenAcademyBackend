using System.ComponentModel.DataAnnotations;
using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using OpenAcademy.Constants;
using OpenAcademy.Data;
using OpenAcademy.Entities.Courses;
using OpenAcademy.Responses;

namespace OpenAcademy.Controllers;

[ApiController]
[Route("[controller]")]
public sealed class CategoriesController(ApplicationDbContext dbContext) : ControllerBase
{
    [HttpGet]
    public async Task<ActionResult<ApiResponse<IReadOnlyList<CategoryDto>>>> Search(
        [FromQuery, StringLength(128)] string? search,
        CancellationToken ct)
    {
        var query = dbContext.Categories.AsNoTracking();
        if (!string.IsNullOrWhiteSpace(search))
        {
            var normalizedSearch = CategoryNameNormalizer.Normalize(search);
            query = query.Where(category => category.NormalizedName.Contains(normalizedSearch));
        }

        var categories = await query
            .OrderBy(category => category.Name)
            .ThenBy(category => category.Id)
            .Take(100)
            .Select(category => new CategoryDto(category.Id, category.Name, category.Slug))
            .ToListAsync(ct);

        return Ok(ApiResponse<IReadOnlyList<CategoryDto>>.Succeeded(categories));
    }

    [HttpPost]
    [Authorize(Roles = RoleNames.Instructor)]
    public async Task<ActionResult<ApiResponse<CategoryDto>>> Create(
        [FromBody] CreateCategoryRequest request, CancellationToken ct)
    {
        if (User.IsInRole(RoleNames.Root) || !TryGetCurrentUserId(out var instructorId))
            return Forbid();

        var instructorExists = await dbContext.InstructorProfiles
            .AnyAsync(profile => profile.UserId == instructorId, ct);
        if (!instructorExists)
            return Forbid();

        var displayName = CategoryNameNormalizer.NormalizeDisplayName(request.Name);
        var normalizedName = CategoryNameNormalizer.Normalize(displayName);
        var slugBase = CategoryNameNormalizer.Slugify(displayName);
        if (displayName.Length is 0 or > 128 || normalizedName.Length > 128
            || slugBase.Length is 0 or > 256)
            return BadRequest(ApiResponse<CategoryDto>.Failed(
                "The category name is invalid or exceeds the supported length.", "INVALID_CATEGORY_NAME"));

        var conflict = await dbContext.Categories
            .AnyAsync(category => category.NormalizedName == normalizedName, ct);
        if (conflict)
            return Conflict(ApiResponse<CategoryDto>.Failed(
                "A category with this name already exists.", "CATEGORY_ALREADY_EXISTS"));

        var slug = await GetAvailableSlugAsync(slugBase, null, ct);

        var category = new Category
        {
            Name = displayName,
            NormalizedName = normalizedName,
            Slug = slug
        };
        dbContext.Categories.Add(category);
        await dbContext.SaveChangesAsync(ct);

        var result = new CategoryDto(category.Id, category.Name, category.Slug);
        return StatusCode(StatusCodes.Status201Created, ApiResponse<CategoryDto>.Succeeded(result));
    }

    [HttpPut("{categoryId:int}")]
    [Authorize(Roles = RoleNames.Admin)]
    public async Task<ActionResult<ApiResponse<CategoryDto>>> Update(
        int categoryId, [FromBody] UpdateCategoryRequest request, CancellationToken ct)
    {
        if (User.IsInRole(RoleNames.Root))
            return Forbid();

        var category = await dbContext.Categories
            .FirstOrDefaultAsync(existing => existing.Id == categoryId, ct);
        if (category is null)
            return NotFound(ApiResponse<CategoryDto>.Failed("The category was not found.", "CATEGORY_NOT_FOUND"));

        var displayName = CategoryNameNormalizer.NormalizeDisplayName(request.Name);
        var normalizedName = CategoryNameNormalizer.Normalize(displayName);
        var slugBase = CategoryNameNormalizer.Slugify(displayName);
        if (displayName.Length is 0 or > 128 || normalizedName.Length > 128
            || slugBase.Length is 0 or > 256)
            return BadRequest(ApiResponse<CategoryDto>.Failed(
                "The category name is invalid or exceeds the supported length.", "INVALID_CATEGORY_NAME"));

        var conflict = await dbContext.Categories
            .AnyAsync(existing => existing.Id != categoryId
                && existing.NormalizedName == normalizedName, ct);
        if (conflict)
            return Conflict(ApiResponse<CategoryDto>.Failed(
                "A category with this name already exists.", "CATEGORY_ALREADY_EXISTS"));

        category.Name = displayName;
        category.NormalizedName = normalizedName;
        category.Slug = await GetAvailableSlugAsync(slugBase, categoryId, ct);
        await dbContext.SaveChangesAsync(ct);

        return Ok(ApiResponse<CategoryDto>.Succeeded(
            new CategoryDto(category.Id, category.Name, category.Slug)));
    }

    private async Task<string> GetAvailableSlugAsync(string slugBase, int? exceptCategoryId, CancellationToken ct)
    {
        if (slugBase.Length == 0)
            return string.Empty;

        var slug = slugBase;
        var suffix = 2;
        while (await dbContext.Categories.AnyAsync(category =>
                   category.Slug == slug
                   && (!exceptCategoryId.HasValue || category.Id != exceptCategoryId.Value), ct))
        {
            var suffixText = $"-{suffix++}";
            slug = $"{slugBase[..Math.Min(slugBase.Length, 256 - suffixText.Length)]}{suffixText}";
        }

        return slug;
    }

    private bool TryGetCurrentUserId(out Guid userId)
    {
        var raw = User.FindFirstValue(ClaimTypes.NameIdentifier) ?? User.FindFirstValue("sub");
        return Guid.TryParse(raw, out userId);
    }
}
