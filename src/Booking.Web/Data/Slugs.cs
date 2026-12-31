using System.Text;
using System.Text.RegularExpressions;

namespace Booking.Web.Data;

/// <summary>The part of a business's address that names it.</summary>
public static partial class Slugs
{
    public static bool IsValid(string slug) => slug.Length is >= 2 and <= Business.MaxSlugLength && Shape().IsMatch(slug);

    public static string From(string name)
    {
        var slug = new StringBuilder();
        foreach (var c in name.ToLowerInvariant())
        {
            if (char.IsAsciiLetterOrDigit(c))
            {
                slug.Append(c);
            }
            else if (c is not ('\'' or '’') && slug.Length > 0 && slug[^1] != '-')
            {
                slug.Append('-');
            }
        }

        return slug.ToString()[..Math.Min(slug.Length, Business.MaxSlugLength)].Trim('-');
    }

    [GeneratedRegex("^[a-z0-9]+(-[a-z0-9]+)*$")]
    private static partial Regex Shape();
}
