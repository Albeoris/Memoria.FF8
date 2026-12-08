using System.Collections.Immutable;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace Memoria.FF8.Runtime;

public sealed record LocalizedResultTemplate([property: JsonRequired] ImmutableSortedDictionary<string, string> Messages)
{
    private static readonly Regex Argument = new(@"\{([a-z][a-z0-9-]*)\}", RegexOptions.CultureInvariant | RegexOptions.NonBacktracking);
    private static readonly Regex Locale = new(@"\A[a-z]{2,3}(-[a-z0-9]{2,8})*\z", RegexOptions.CultureInvariant | RegexOptions.NonBacktracking);

    public void Validate(params string[] requiredArguments)
    {
        if (Messages is null || Messages.Count is < 1 or > 32 || !Messages.ContainsKey("en"))
        {
            throw new InvalidDataException("A result notification needs an English template and at most 32 localized templates.");
        }
        foreach ((string locale, string text) in Messages)
        {
            if (!Locale.IsMatch(locale) || string.IsNullOrWhiteSpace(text) || text.Length > 512 || text.Any(char.IsControl))
            {
                throw new InvalidDataException("A result notification has an invalid locale or text.");
            }
            HashSet<string> arguments = Argument.Matches(text).Select(match => match.Groups[1].Value).ToHashSet(StringComparer.Ordinal);
            if (!arguments.SetEquals(requiredArguments) || Argument.Replace(text, "").AsSpan().IndexOfAny('{', '}') >= 0)
            {
                throw new InvalidDataException($"The '{locale}' result notification must use the named arguments {string.Join(", ", requiredArguments)}.");
            }
        }
    }

    public string Format(string locale, IReadOnlyDictionary<string, string> arguments)
    {
        string language = locale.ToLowerInvariant();
        string? text;
        while (!Messages.TryGetValue(language, out text))
        {
            int separator = language.LastIndexOf('-');
            if (separator < 0)
            {
                text = Messages["en"];
                break;
            }
            language = language[..separator];
        }
        return Argument.Replace(text, match => arguments[match.Groups[1].Value]);
    }
}
