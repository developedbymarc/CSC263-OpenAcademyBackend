using System.Text;

namespace OpenAcademy.Entities.Courses;

public static class CategoryNameNormalizer
{
    public static string Normalize(string value) =>
        string.Join(' ', value.Normalize(NormalizationForm.FormKC)
            .Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries))
            .ToUpperInvariant();

    public static string NormalizeDisplayName(string value) =>
        string.Join(' ', value.Normalize(NormalizationForm.FormKC)
            .Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));

    public static string Slugify(string value)
    {
        var normalized = value.Normalize(NormalizationForm.FormKC).ToLowerInvariant();
        var slug = new StringBuilder(normalized.Length);
        var needsSeparator = false;

        foreach (var character in normalized)
        {
            if (char.IsLetterOrDigit(character))
            {
                if (needsSeparator && slug.Length > 0)
                    slug.Append('-');

                slug.Append(character);
                needsSeparator = false;
            }
            else
            {
                needsSeparator = true;
            }
        }

        return slug.ToString();
    }
}
