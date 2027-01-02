using System.Globalization;
using System.Xml.Linq;
using Memoria.FF7.Resources;

namespace Memoria.FF8.Mods;

internal sealed record SeventhHeavenCondition(string Key, bool NeedsState, bool IsFieldCondition, Func<SeventhHeavenMarkers, Func<Ff7ResourceContext, bool>> Bind);

public static partial class JunctionModImporter
{
    internal static IReadOnlyDictionary<string, SeventhHeavenCondition>? ReadSeventhHeavenConditions(XElement folder, IReadOnlyDictionary<string, int> options)
    {
        if (folder.Elements("ActiveWhen").Skip(1).Any())
        {
            throw Unsupported(folder);
        }
        bool active = EvaluateFolder(folder, expression => EvaluateOption(expression, options, true), [], true);
        Dictionary<string, SeventhHeavenCondition> rules = new(StringComparer.OrdinalIgnoreCase);
        foreach (XElement expression in folder.Elements().Where(child => child.Name != "ActiveWhen"))
        {
            string path = expression.Attribute("ApplyTo")?.Value ?? "";
            string key = expression.ToString(SaveOptions.DisableFormatting);
            string[] variables = expression.DescendantsAndSelf("RuntimeVar")
                .Select(node => RequiredAttribute(node, "Var"))
                .Where(variable => !variable.StartsWith("Byte:", StringComparison.OrdinalIgnoreCase)).ToArray();
            bool needsState = variables.Length > 0;
            bool fieldOnly = needsState && variables.All(variable => variable == "FieldID");
            var bind = ParseRule(expression, 0);
            if (expression.Name == "RuntimeVar" && path.Length == 0 && folder.Elements().Count(child => child.Name != "ActiveWhen") == 1
                && TryMarker(RequiredAttribute(expression, "Var"), out uint address) && !SeventhHeavenMarkers.CanMatch(address, ParseValues(RequiredAttribute(expression, "Values"))))
            {
                // Keep both branches when a reviewed marker can change the original value at mount time.
                return active ? rules : null;
            }
            rules[path.Length == 0 ? "" : NormalizePath(path)] = new(key, needsState, fieldOnly, bind);
        }
        if (rules.Count == 0)
        {
            throw Unsupported(folder);
        }
        return active ? rules : null;
    }

    private static Func<SeventhHeavenMarkers, Func<Ff7ResourceContext, bool>> ParseRule(XElement expression, int depth)
    {
        if (depth > 64 || depth != 0 && expression.Attribute("ApplyTo") is not null || expression.Nodes().OfType<XText>().Any(text => !string.IsNullOrWhiteSpace(text.Value)))
        {
            throw Unsupported(expression);
        }
        if (expression.Name == "RuntimeVar")
        {
            RequireAttributes(expression, "Var", "Values", "ApplyTo");
            RequireLeaf(expression);
            string variable = RequiredAttribute(expression, "Var");
            Func<int, bool> matches = ParseValues(RequiredAttribute(expression, "Values"));
            if (TryMarker(variable, out uint address))
            {
                return markers =>
                {
                    bool match = matches(markers.Read(address));
                    return _ => match;
                };
            }
            Func<Ff7ResourceContext, int> read = variable switch
            {
                "FieldID" => state => state.FieldId,
                "PPV" => state => state.PPV,
                "CloudWeapon" => state => state.CloudWeapon,
                "BarretWeapon" => state => state.BarretWeapon,
                "AerisWeapon" => state => state.AerisWeapon,
                "CidWeapon" => state => state.CidWeapon,
                _ => throw new NotSupportedException($"Unsupported 7th Heaven RuntimeVar '{variable}'.")
            };
            return _ => state => matches(read(state));
        }

        RequireAttributes(expression, "ApplyTo");
        var children = expression.Elements().Select(child => ParseRule(child, depth + 1)).ToArray();
        if (expression.Name == "Not" && children.Length == 1)
        {
            return markers =>
            {
                Func<Ff7ResourceContext, bool> child = children[0](markers);
                return state => !child(state);
            };
        }
        bool and = expression.Name == "And";
        if (children.Length == 0 || !and && expression.Name != "Or")
        {
            throw Unsupported(expression);
        }
        return markers =>
        {
            var tests = children.Select(bind => bind(markers)).ToArray();
            return state =>
            {
                foreach (var test in tests)
                {
                    if (test(state) != and)
                    {
                        return !and;
                    }
                }
                return and;
            };
        };
    }

    private static bool TryMarker(string variable, out uint address)
    {
        address = 0;
        return variable.StartsWith("Byte:0x", StringComparison.OrdinalIgnoreCase)
            && uint.TryParse(variable.AsSpan(7), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out address)
            && Ff7Installation.OriginalModMarker(address).HasValue;
    }

    private static Func<int, bool> ParseValues(string values)
    {
        static int Number(string token)
        {
            token = token.Trim();
            bool hex = token.StartsWith("0x", StringComparison.OrdinalIgnoreCase);
            if (!int.TryParse(token.AsSpan(hex ? 2 : 0), hex ? NumberStyles.HexNumber : NumberStyles.Integer, CultureInfo.InvariantCulture, out int number))
            {
                throw new InvalidDataException($"Invalid 7th Heaven RuntimeVar value '{token}'.");
            }
            return number;
        }

        if (values.Split("..") is [string first, string last])
        {
            int min = Number(first);
            int max = Number(last);
            return value => value >= min && value <= max;
        }
        HashSet<int> allowed = values.Split(',').Select(Number).ToHashSet();
        return allowed.Contains;
    }
}
