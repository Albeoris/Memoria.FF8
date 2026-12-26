using System.Globalization;
using System.Numerics;

namespace Memoria.FF9.Formats;

public enum DialogTail
{
    Auto, LowerLeft, LowerRight, UpperLeft, UpperRight, LowerCenter, UpperCenter, Center
}

public readonly record struct DialogStep(int VisibleLength, int Wait, int? Signal, int Increments);

/// <summary>One message page, with timed control commands in display order.</summary>
public sealed class DialogPage
{
    public required string Source { get; init; }
    public DialogTail Tail { get; private set; }
    public bool ForceTail { get; private set; }
    public bool TakesFocus { get; private set; } = true;
    public (int X, int Y)? Position { get; private set; }
    public Vector3 Offset { get; private set; }
    public int Timer { get; private set; }
    public int Choices { get; private set; }
    public bool Masked { get; private set; }
    public int Cancel { get; private set; } = -1;
    public DialogStep[] Steps { get; private set; } = [];
    public string? Button { get; private set; }

    public static DialogPage[] Parse(string text)
    {
        return text.Split("[PAGE]", StringSplitOptions.None).Select(ParsePage).ToArray();
    }

    private static DialogPage ParsePage(string source)
    {
        DialogPage page = new() { Source = source };
        List<DialogStep> steps = [];
        int? signal = null;
        int increments = 0;
        int buttons = 0;
        int offset = 0;
        while (source.IndexOf('[', offset) is int start && start >= 0)
        {
            int end = source.IndexOf(']', start);
            if (end < 0)
            {
                break;
            }
            offset = end + 1;
            string[] tag = source[(start + 1)..end].Split('=', ',');
            switch (tag[0])
            {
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
                        steps.Add(new DialogStep(start, wait, signal, increments));
                        signal = null;
                        increments = 0;
                    }
                    break;
                case "SIGL":
                    signal = Number(tag[1]);
                    increments = 0;
                    break;
                case "INCS":
                    increments++;
                    break;
                case "DBTN":
                    page.Button = ++buttons == 1 ? tag[1] : null;
                    break;
            }
        }
        steps.Add(new DialogStep(source.Length, 0, signal, increments));
        page.Steps = steps.ToArray();
        return page;

        static int Number(string value) => int.Parse(value, CultureInfo.InvariantCulture);
    }
}
