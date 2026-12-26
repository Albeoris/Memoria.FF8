using System.Buffers.Binary;
using System.Globalization;
using System.Text;
using Memoria.FF8.Media;
using Memoria.FF9.Resources;
using Memoria.FF9.Runtime;

namespace Memoria.FF8;

internal sealed partial class Ff9Scene
{
    internal static MovieInformation ReadMovieInformation(string path, MovieTiming timing)
    {
        // The script already knows the final granule. Read the Theora picture dimensions
        // from the identification packet instead of counting every frame before playback.
        using FileStream stream = File.OpenRead(path);
        Span<byte> header = stackalloc byte[58];
        stream.ReadExactly(header);
        if (!header.StartsWith("OggS"u8) || header[26] != 1 || header[27] != 42 || header[28] != 0x80 || !header[29..].StartsWith("theora"u8))
        {
            throw new InvalidDataException("Expected a Theora movie identification packet.");
        }

        int width = BinaryPrimitives.ReadInt32BigEndian(header[42..]) >>> 8;
        int height = BinaryPrimitives.ReadInt32BigEndian(header[45..]) >>> 8;
        if (width < 1 || height < 1 || (long)width * height > Array.MaxLength / 4 || timing.FrameCount < 1 ||
            timing.RateNumerator != BinaryPrimitives.ReadInt32BigEndian(header[50..]) || timing.RateDenominator != BinaryPrimitives.ReadInt32BigEndian(header[54..]))
        {
            throw new InvalidDataException("Movie geometry or timing disagrees with the selected field movie.");
        }

        double fps = timing.RateNumerator / (double)timing.RateDenominator;
        return new MovieInformation(width, height, fps, timing.FrameCount / fps, timing.FrameCount);
    }

    internal static string FormatMessage(string source, DialogState dialog, IReadOnlyDictionary<int, int> values)
    {
        StringBuilder output = new(source.Length);
        for (int i = 0; i < source.Length; i++)
        {
            int end = source[i] == '[' ? source.IndexOf(']', i + 1) : -1;
            if (end < 0)
            {
                output.Append(source[i]);
                continue;
            }

            ReadOnlySpan<char> tag = source.AsSpan(i + 1, end - i - 1);
            if (tag is "PAGE" or "CHOO")
            {
                output.AppendLine();
            }
            else if (tag.StartsWith("DBTN=", StringComparison.Ordinal))
            {
                output.Append('[').Append(tag[5..]).Append(']');
            }
            else if (tag.StartsWith("NUMB=", StringComparison.Ordinal) && int.TryParse(tag[5..], CultureInfo.InvariantCulture, out int index))
            {
                output.Append(values.GetValueOrDefault(index));
            }
            i = end;
        }

        string message = output.ToString().Trim();
        if (dialog.ChoiceCount > 0)
        {
            string[] lines = message.ReplaceLineEndings("\n").Split('\n');
            int first = Math.Max(0, lines.Length - dialog.ChoiceCount);
            List<string> visible = [.. lines[..first]];
            for (int i = first; i < lines.Length; i++)
            {
                if (dialog.Available(i - first))
                {
                    visible.Add((i - first == dialog.Selection ? "▶ " : "    ") + lines[i].Trim());
                }
            }
            message = string.Join('\n', visible);
        }

        return message;
    }
}
