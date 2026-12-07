using System.Text;

namespace GameKeeper.Core;

/// <summary>
/// Replaces <c>%NAME%</c> tokens in a path with values looked up by name, so a configuration
/// file can name a location rather than hard-coding one machine's version of it.
/// </summary>
/// <remarks>
/// The point is portability: <c>%OneDrive%\GameSaves\Skyrim</c> resolves on any machine the
/// user signs into, where <c>C:\Users\me\OneDrive\GameSaves\Skyrim</c> resolves on exactly one.
/// A token whose value is unknown is reported rather than passed through, because a path still
/// containing <c>%NOPE%</c> would be taken for a folder name and created as one.
/// <para>
/// Only text that could be a variable name counts as a token: two percent signs with a path
/// separator, colon, or whitespace between them are kept as literal characters, since a path
/// such as <c>D:\Saves 50%\Run 100%</c> is far likelier than a variable with such a name.
/// </para>
/// </remarks>
public sealed class PathTokenExpander
{
    private const char TokenMarker = '%';

    private static readonly char[] NeverInAName = ['\\', '/', ':'];

    private readonly Func<string, string?> _lookup;

    /// <summary>Initializes a new instance.</summary>
    /// <param name="lookup">
    /// Resolves a token name to its value, returning <see langword="null"/> or blank when the
    /// name is not defined on this machine.
    /// </param>
    public PathTokenExpander(Func<string, string?> lookup)
    {
        ArgumentNullException.ThrowIfNull(lookup);
        _lookup = lookup;
    }

    /// <summary>Expands every <c>%NAME%</c> token in the given value.</summary>
    /// <param name="value">The value to expand.</param>
    /// <param name="expanded">The expanded value, or the original when a token is unresolved.</param>
    /// <param name="unresolvedVariable">The first token that could not be resolved, if any.</param>
    /// <returns><see langword="true"/> when every token resolved.</returns>
    public bool TryExpand(string value, out string expanded, out string? unresolvedVariable)
    {
        ArgumentNullException.ThrowIfNull(value);

        expanded = value;
        unresolvedVariable = null;

        var builder = new StringBuilder(value.Length);
        int index = 0;

        while (index < value.Length)
        {
            char current = value[index];
            if (current != TokenMarker)
            {
                builder.Append(current);
                index++;
                continue;
            }

            int closing = value.IndexOf(TokenMarker, index + 1);

            // No closing marker, or nothing between the two that could be a name: not a token,
            // so keep the character verbatim - a folder name may legitimately contain a
            // percent sign. The closing one is looked at again as a possible opening.
            string name = closing < 0 ? "" : value[(index + 1)..closing];
            if (!CouldBeAName(name))
            {
                builder.Append(current);
                index++;
                continue;
            }

            string? resolved = _lookup(name);
            if (string.IsNullOrWhiteSpace(resolved))
            {
                unresolvedVariable = name;
                return false;
            }

            builder.Append(resolved);
            index = closing + 1;
        }

        expanded = builder.ToString();
        return true;
    }

    private static bool CouldBeAName(string name) =>
        name.Length > 0 && name.IndexOfAny(NeverInAName) < 0 && !name.Any(char.IsWhiteSpace);
}
