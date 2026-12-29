using System.Globalization;
using System.Numerics;

namespace Memoria.FF9.Formats;

public enum DialogTail
{
    Auto, LowerLeft, LowerRight, UpperLeft, UpperRight, LowerCenter, UpperCenter, Center
}

public readonly record struct DialogSignal(double Seconds, int? Value);

public readonly record struct DialogRun(double Start, int Speed, int First, int Count);

public readonly record struct DialogStep(int VisibleLength, int Wait, DialogSignal[] Signals, DialogRun[] Runs, double Duration)
{
    public int VisibleCharacters(double seconds)
    {
        if (Runs.Length == 0)
        {
            return int.MaxValue;
        }
        foreach (DialogRun run in Runs)
        {
            int count = 1 + (int)Math.Floor(Math.Max(0, seconds - run.Start) * run.Speed);
            if (count < run.Count)
            {
                return run.First + count;
            }
            if (seconds < run.Start + (double)run.Count / run.Speed)
            {
                return run.First + run.Count;
            }
        }
        return Runs[^1].First + Runs[^1].Count;
    }
}

/// <summary>One message page, with timed control commands in display order.</summary>
public sealed class DialogPage
{
    public const int DefaultMessageSpeed = 3;
    public const int MaximumMessageSpeed = 6;

    public required string Source { get; init; }
    public DialogTail Tail { get; private set; }
    public bool ForceTail { get; private set; }
    public bool TakesFocus { get; private set; } = true;
    public (int Width, int Lines)? Window { get; private set; }
    public (int X, int Y)? Position { get; private set; }
    public Vector3 Offset { get; private set; }
    public int Timer { get; private set; }
    public int Choices { get; private set; }
    public bool Masked { get; private set; }
    public int Cancel { get; private set; } = -1;
    public DialogStep[] Steps { get; private set; } = [];
    public string? Button { get; private set; }
    public bool HasSubstitutions { get; private set; }

    public static DialogPage[] Parse(string text)
    {
        return text.Split("[PAGE]", StringSplitOptions.None).Select(source => ParsePage(source, null)).ToArray();
    }

    public DialogStep[] ResolveTiming(Func<string, int> measure, int messageSpeed = DefaultMessageSpeed)
    {
        if ((uint)messageSpeed > MaximumMessageSpeed)
        {
            throw new InvalidDataException("Invalid field message speed.");
        }
        return HasSubstitutions || messageSpeed != DefaultMessageSpeed ? ParsePage(Source, measure, messageSpeed).Steps : Steps;
    }

    public static int CharacterCount(string value)
    {
        return StringInfo.ParseCombiningCharacters(value.Replace("\n", "").Replace("\r", "")).Length;
    }

    private static DialogPage ParsePage(string source, Func<string, int>? measure, int messageSpeed = DefaultMessageSpeed)
    {
        DialogPage page = new() { Source = source };
        List<DialogStep> steps = [];
        // A signal follows the text before it, even when there is no explicit WAIT.
        // SPED specifies half the number of characters per second.
        ReadOnlySpan<int> animationTicks = [4, 7, 10, 16, 24, 40, 64];
        int defaultSpeed = animationTicks[messageSpeed] * 2;
        int speed = defaultSpeed;
        bool immediate = source.Contains("[IMME]", StringComparison.Ordinal);
        List<DialogSignal> signals = [];
        List<DialogRun> runs = [];
        int characters = 0;
        double elapsed = 0;
        int buttons = 0;
        int offset = 0;
        while (source.IndexOf('[', offset) is int start && start >= 0)
        {
            int end = source.IndexOf(']', start);
            if (end < 0)
            {
                break;
            }
            if (!immediate && start > offset)
            {
                Append(CharacterCount(source[offset..start]));
            }
            offset = end + 1;
            string[] tag = source[(start + 1)..end].Split('=', ',');
            switch (tag[0])
            {
                case "STRT" when tag.Length >= 3:
                    page.Window = (Number(tag[1]), Number(tag[2]));
                    break;
                case "NFOC":
                    page.TakesFocus = false;
                    break;
                case "TAIL":
                    page.ForceTail = tag[1].EndsWith('F');
                    page.Tail = tag[1] switch
                    {
                        "UPL" or "UPLF" => DialogTail.UpperLeft,
                        "UPR" or "UPRF" => DialogTail.UpperRight,
                        "LOL" or "LOLF" => DialogTail.LowerLeft,
                        "LOR" or "LORF" => DialogTail.LowerRight,
                        "UPC" => DialogTail.UpperCenter,
                        "LOC" => DialogTail.LowerCenter,
                        "DEFT" => DialogTail.Center,
                        _ => DialogTail.Auto
                    };
                    break;
                case "MPOS":
                    page.Position = (Number(tag[1]), Number(tag[2]));
                    break;
                case "OFFT":
                    page.Offset = new Vector3(Number(tag[1]), -Number(tag[2]), Number(tag[3]));
                    break;
                case "TIME":
                    page.Timer = Number(tag[1]);
                    break;
                case "PCHC":
                case "PCHM":
                    page.Choices = Number(tag[1]);
                    page.Masked = tag[0] == "PCHM";
                    page.Cancel = tag.Length > 2 ? Number(tag[2]) : -1;
                    break;
                case "WAIT":
                    int wait = Number(tag[1]);
                    if (wait > 0)
                    {
                        AddStep(start, wait);
                    }
                    break;
                case "SPED":
                    int value = Number(tag[1]);
                    speed = value == -1 ? defaultSpeed : Math.Max(1, checked(value * 2));
                    break;
                case "SIGL":
                case "INCS":
                    signals.Add(new DialogSignal(elapsed, tag[0] == "SIGL" ? Number(tag[1]) : null));
                    break;
                case "DBTN":
                    page.Button = ++buttons == 1 ? tag[1] : null;
                    Append(1);
                    break;
                case "CBTN":
                case "ICON":
                    Append(1);
                    break;
                case "ITEM" or "TEXT" or "NUMB":
                case string code when FieldMessages.TryCharacter(code, out _, out _):
                    if (!immediate)
                    {
                        page.HasSubstitutions = true;
                        Append(measure?.Invoke(source[start..offset]) ?? 0);
                    }
                    break;
            }
        }
        if (!immediate && offset < source.Length)
        {
            Append(CharacterCount(source[offset..]));
        }
        AddStep(source.Length, 0);
        page.Steps = steps.ToArray();
        return page;

        void Append(int count)
        {
            if (count > 0 && !immediate)
            {
                runs.Add(new DialogRun(elapsed, speed, characters, count));
                characters += count;
                elapsed += (double)count / speed;
            }
        }

        void AddStep(int length, int wait)
        {
            steps.Add(new DialogStep(length, wait, signals.ToArray(), runs.ToArray(), elapsed));
            signals.Clear();
            runs.Clear();
            elapsed = 0;
        }

        static int Number(string value) => int.Parse(value, CultureInfo.InvariantCulture);
    }
}
