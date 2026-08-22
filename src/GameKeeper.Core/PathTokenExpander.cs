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
/// </remarks>
public sealed class PathTokenExpander
{
    private const char TokenMarker = '%';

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

            // No closing marker, or '%%' with nothing between: not a token, so keep the
            // character verbatim - a folder name may legitimately contain a percent sign.
            if (closing < 0 || closing == index + 1)
            {
                builder.Append(current);
                index++;
                continue;
            }

            string name = value[(index + 1)..closing];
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
}
