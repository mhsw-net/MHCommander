using System.Text.RegularExpressions;

namespace MHCommander;

/// <summary>
/// The file mask the way a commander reads it: <c>*.cs</c>, <c>report*</c>, <c>?.txt</c>.
/// A mask with no wildcard at all means "contains" - typing <c>foo</c> finds foo anywhere
/// in the name, which is what a filter is for. Several masks go with a space or a
/// semicolon: <c>*.jpg *.png</c>.
/// </summary>
internal static class Wildcard
{
    public static Regex ToRegex(string mask)
    {
        var parts = mask.Split(new[] { ' ', ';' }, StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length == 0) return new Regex(".*", RegexOptions.IgnoreCase);

        var alternatives = parts.Select(One).ToArray();
        return new Regex("^(?:" + string.Join("|", alternatives) + ")$", RegexOptions.IgnoreCase);
    }

    private static string One(string mask)
    {
        // *.* means everything, as in DOS and Total Commander - names without a dot too
        if (mask == "*.*" || mask == "*") return ".*";
        var literal = mask.IndexOf('*') < 0 && mask.IndexOf('?') < 0;
        var pattern = Regex.Escape(mask).Replace(@"\*", ".*").Replace(@"\?", ".");
        return literal ? ".*" + pattern + ".*" : pattern;
    }

    public static bool Matches(Regex mask, string name) => mask.IsMatch(name);
}
