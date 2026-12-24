using System.Globalization;
using System.Runtime.CompilerServices;

namespace Memoria.FF8.Runtime;

[Flags]
internal enum FormulaInput
{
    None = 0,
    Actor = 1,
    Target = 2,
    Roll = 4,
    Power = 8,
    Amount = 16,
    Growth = 32
}

internal readonly record struct FormulaStats(int Hp, int MaxHp, int Level, int Strength, int Vitality, int Magic, int Spirit, int Speed, int Luck, int RawSpirit = 0);
internal readonly record struct FormulaContext(FormulaStats Actor = default, FormulaStats Target = default, int Roll = 0, int Power = 0, int Amount = 0, int Base = 0, int Scaling = 0);

/// <summary>Bounded, side-effect-free arithmetic. Variables and randomness are supplied by the owning battle operation.</summary>
internal static class BattleExpression
{
    private static readonly ConditionalWeakTable<string, Program> Cache = new();
    private sealed record Program(Func<FormulaContext, double> Evaluate, FormulaInput Inputs);
    private readonly record struct Term(Func<FormulaContext, double> Read, double Bound, bool Positive = false);

    private static Program Parse(string expression)
    {
        if (string.IsNullOrWhiteSpace(expression) || expression.Length > 512)
        {
            throw new InvalidDataException("A battle expression requires 1 to 512 characters.");
        }
        return Cache.GetValue(expression, static text => new Parser(text).Parse());
    }

    internal static void Validate(string expression, FormulaInput allowed)
    {
        FormulaInput invalid = Parse(expression).Inputs & ~allowed;
        if (invalid != 0)
        {
            throw new InvalidDataException($"Unsupported inputs for this battle expression: {invalid}.");
        }
    }

    internal static bool UsesRoll(string expression)
    {
        return (Parse(expression).Inputs & FormulaInput.Roll) != 0;
    }

    internal static int BasisPoints(string expression, FormulaContext context)
    {
        double scaled = Math.Clamp(Parse(expression).Evaluate(context), 0, 100) * 100;
        // Stabilize exact basis-point boundaries after division, then truncate fractional points.
        return (int)Math.Round(scaled, 10);
    }

    internal static int Evaluate(string expression, FormulaContext context, int maximum = 9_999_999)
    {
        double value = Parse(expression).Evaluate(context);
        if (!double.IsFinite(value))
        {
            throw new InvalidDataException("A battle expression produced a non-finite value.");
        }
        return (int)Math.Clamp(value, 0, maximum);
    }

    private sealed class Parser(string text)
    {
        private int offset;
        private int terms;
        private FormulaInput inputs;

        public Program Parse()
        {
            Term term = Sum();
            SkipWhitespace();
            if (offset != text.Length)
            {
                throw Error("Unexpected input");
            }
            return new(term.Read, inputs);
        }

        private InvalidDataException Error(string reason)
        {
            return new InvalidDataException($"{reason} at position {offset} in battle expression '{text}'.");
        }

        private void SkipWhitespace()
        {
            while (offset < text.Length && char.IsWhiteSpace(text[offset]))
            {
                offset++;
            }
        }

        private bool Take(char token)
        {
            SkipWhitespace();
            if (offset == text.Length || text[offset] != token)
            {
                return false;
            }
            offset++;
            return true;
        }

        private void Require(char token)
        {
            if (!Take(token))
            {
                throw Error($"Expected '{token}'");
            }
        }

        private Term Sum()
        {
            Term result = Product();
            while (Take('+') || Take('-'))
            {
                char operation = text[offset - 1];
                Term left = result;
                Term right = Product();
                result = operation == '+'
                    ? new(c => left.Read(c) + right.Read(c), left.Bound + right.Bound)
                    : new(c => left.Read(c) - right.Read(c), left.Bound + right.Bound);
            }
            return result;
        }

        private Term Product()
        {
            Term result = Atom();
            while (Take('*') || Take('/') || Take('%'))
            {
                char operation = text[offset - 1];
                Term left = result;
                Term right = Atom();
                if (operation != '*' && !right.Positive)
                {
                    throw Error("Use a positive literal, max HP, scaling or max(1, expression) as divisor");
                }
                result = operation switch
                {
                    '*' => new(c => left.Read(c) * right.Read(c), left.Bound * right.Bound),
                    '/' => new(c => left.Read(c) / right.Read(c), left.Bound),
                    _ => new(c => left.Read(c) % right.Read(c), right.Bound)
                };
                if (result.Bound > 1e100)
                {
                    throw Error("Excessive intermediate magnitude");
                }
            }
            return result;
        }

        private Term Atom()
        {
            if (++terms > 64)
            {
                throw Error("Too many operands or nested operations");
            }
            if (Take('('))
            {
                Term inner = Sum();
                Require(')');
                return inner;
            }
            if (Take('-'))
            {
                Term value = Atom();
                return new(c => -value.Read(c), value.Bound);
            }
            int start = offset;
            while (offset < text.Length && (char.IsAsciiLetterOrDigit(text[offset]) || text[offset] == '.'))
            {
                offset++;
            }
            string name = text[start..offset];
            if (double.TryParse(name, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out double number) && number <= 1_000_000)
            {
                return new(_ => number, number, number >= 1);
            }
            if (Take('('))
            {
                Term first = Sum();
                if (name is "min" or "max")
                {
                    Require(',');
                    Term second = Sum();
                    Require(')');
                    return name == "min"
                        ? new(c => Math.Min(first.Read(c), second.Read(c)), Math.Max(first.Bound, second.Bound), first.Positive && second.Positive)
                        : new(c => Math.Max(first.Read(c), second.Read(c)), Math.Max(first.Bound, second.Bound), first.Positive || second.Positive);
                }
                Require(')');
                return name switch
                {
                    "floor" => new(c => Math.Floor(first.Read(c)), first.Bound + 1),
                    "sqrt" => new(c => Math.Sqrt(Math.Max(0, first.Read(c))), Math.Sqrt(first.Bound)),
                    _ => throw Error("Unknown function")
                };
            }
            if (name.StartsWith("actor.", StringComparison.Ordinal) || name.StartsWith("target.", StringComparison.Ordinal))
            {
                bool actor = name.StartsWith("actor.", StringComparison.Ordinal);
                inputs |= actor ? FormulaInput.Actor : FormulaInput.Target;
                Func<FormulaStats, int> read = name[(name.IndexOf('.') + 1)..] switch
                {
                    "hp" => x => x.Hp,
                    "maxHp" => x => x.MaxHp,
                    "level" => x => x.Level,
                    "str" => x => x.Strength,
                    "vit" => x => x.Vitality,
                    "mag" => x => x.Magic,
                    "spr" => x => x.Spirit,
                    "rawSpr" => x => x.RawSpirit,
                    "spd" => x => x.Speed,
                    "luck" => x => x.Luck,
                    _ => throw Error("Unknown character statistic")
                };
                return new(c => read(actor ? c.Actor : c.Target), int.MaxValue, name.EndsWith(".maxHp", StringComparison.Ordinal));
            }
            inputs |= name switch
            {
                "power" => FormulaInput.Power,
                "roll" => FormulaInput.Roll,
                "amount" => FormulaInput.Amount,
                "base" or "scaling" or "level" or "speed" or "luck" => FormulaInput.Growth,
                _ => throw Error("Unknown variable or invalid number")
            };
            return name switch
            {
                "power" => new(c => c.Power, int.MaxValue),
                "roll" => new(c => c.Roll, 255),
                "amount" => new(c => c.Amount, int.MaxValue),
                "base" => new(c => c.Base, 15),
                "scaling" => new(c => c.Scaling, 15, true),
                "level" => new(c => c.Actor.Level, 100),
                "speed" => new(c => c.Actor.Speed, 255),
                _ => new(c => c.Actor.Luck, 255)
            };
        }
    }
}
