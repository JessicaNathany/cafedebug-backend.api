using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace cafedebug_backend.domain.Podcasts;

internal static partial class CatalogSlug
{
    public static string Normalize(string value, int maxLength)
    {
        var lowercase = value.Normalize(NormalizationForm.FormKD).ToLowerInvariant();
        var withoutAccents = string.Concat(lowercase.Where(character =>
            CharUnicodeInfo.GetUnicodeCategory(character) is not UnicodeCategory.NonSpacingMark));
        var slug = Separators().Replace(withoutAccents, "-").Trim('-');
        return slug.Length <= maxLength ? slug : slug[..maxLength].TrimEnd('-');
    }

    [GeneratedRegex("[^a-z0-9]+")]
    private static partial Regex Separators();
}
