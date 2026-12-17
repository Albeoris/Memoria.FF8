using Memoria.FF8.GameUi;
using Memoria.FF8.Ui;
using System.Reflection;

namespace Memoria.FF8.App.Tests;

public sealed class BattleMessageLayoutTests(ITestOutputHelper output)
{
    [Theory]
    [InlineData("Auto · Battle 89 · frame 1258 · 58342 steps", 900, "Arial")]
    [InlineData("Quick saved.", 900, "Times New Roman")]
    [InlineData("{Color Green}First{Color White} follows  text\nSecond line", 160, "Arial")]
    [InlineData("日本語 e\u0301 العربية follows text", 140, "Arial")]
    public void PreparedLayoutPreservesTheExistingPopupLinesAndPositions(string value, float width, string family)
    {
        DialogueDocument document = DialogueTextFormatter.Parse(value);
        BattleMessageLayoutCache cache = new();
        BattleMessageLayout expected = Legacy(document, 20, width, family);
        BattleMessageLayout actual = cache.Prepare(document, 20, width, family, fitToContent: true);
        Equal(expected, actual);
        Assert.Same(actual, cache.Prepare(document, 20, width, family, fitToContent: true));
        Equal(Legacy(document, 24, width / 2, "Times New Roman"), cache.Prepare(document, 24, width / 2, "Times New Roman", fitToContent: true));
        Equal(expected, cache.Prepare(document, 20, width, family, fitToContent: true));
    }

    [Theory]
    [InlineData("Auto · Battle 511 · frame 97578 · 1972042 steps")]
    [InlineData("日本語 e\u0301 العربية follows text")]
    public void FittingSingleRunOnlyShapesTheWholeText(string value)
    {
        DialogueDocument document = DialogueTextFormatter.Parse(value);
        BattleMessageLayoutCache cache = new();
        BattleMessageLayout expected = Legacy(document, 20, 900, "Arial");
        BattleMessageLayout actual = cache.Prepare(document, 20, 900, "Arial", fitToContent: true);

        Equal(expected, actual);
        Assert.Equal(1, cache.MeasurementCount);
    }

    [Fact]
    public void ChangingBattleStatusAndStableNoticeAvoidRepeatedPrefixShaping()
    {
        DialogueDocument[] changing = Enumerable.Range(0, 40).Select(index => DialogueTextFormatter.Parse($"Auto · Battle 89 · frame {1258 + index * 6} · {58342 + index} steps")).ToArray();
        DialogueDocument stable = DialogueTextFormatter.Parse("Quick saved.");
        // Warm the platform font and shaping code before comparing allocation counts.
        _ = Legacy(changing[0], 20, 900, "Arial");
        _ = new BattleMessageLayoutCache().Prepare(changing[0], 20, 900, "Arial", fitToContent: true);
        BattleMessageLayoutCache cache = new();
        LegacyPopupLayouts previous = new();
        long legacy = Allocated(() =>
        {
            foreach (DialogueDocument document in changing)
            {
                _ = previous.Prepare(document, 20, 900, "Arial");
            }
        });
        foreach (DialogueDocument document in changing)
        {
            Equal(Legacy(document, 20, 900, "Arial"), cache.Prepare(document, 20, 900, "Arial", fitToContent: true));
        }
        // Measure the cache alone; parity assertions above have their own allocation cost.
        cache.Clear();
        long candidate = Allocated(() =>
        {
            foreach (DialogueDocument document in changing)
            {
                _ = cache.Prepare(document, 20, 900, "Arial", fitToContent: true);
            }
        });
        long warm = Allocated(() =>
        {
            foreach (DialogueDocument document in changing)
            {
                _ = cache.Prepare(document, 20, 900, "Arial", fitToContent: true);
            }
        });
        _ = previous.Prepare(stable, 20, 900, "Arial");
        long stableLegacy = Allocated(() =>
        {
            for (int index = 0; index < 40; index++)
            {
                _ = previous.Prepare(stable, 20, 900, "Arial");
            }
        });
        _ = cache.Prepare(stable, 20, 900, "Arial", fitToContent: true);
        long stableWarm = Allocated(() =>
        {
            for (int index = 0; index < 40; index++)
            {
                _ = cache.Prepare(stable, 20, 900, "Arial", fitToContent: true);
            }
        });
        output.WriteLine($"40 changing statuses: legacy={legacy} B, candidate cold-cache={candidate} B, warm-cache={warm} B. Stable notice: legacy={stableLegacy} B, warmed={stableWarm} B.");
        Assert.True(candidate < legacy / 3, $"Changing status allocation: {candidate} vs {legacy} bytes.");
        Assert.True(warm < candidate);
        Assert.True(stableWarm < 1024);
    }

    [Fact]
    public void CanvasMeasurementsAreBoundedAndClearAtFontAndOwnershipChanges()
    {
        BattleMessageLayoutCache cache = new();
        for (int index = 0; index < 1100; index++)
        {
            _ = cache.Prepare(DialogueTextFormatter.Parse($"notice {index:D5}"), 20, 500, "Arial");
            Assert.InRange(cache.MeasurementCount, 1, 1024);
            Assert.InRange(cache.RetainedCharacters, 0, 32768);
            Assert.InRange(cache.LayoutCount, 1, 32);
            Assert.InRange(cache.RetainedLayoutCharacters, 0, 32768);
        }
        DialogueDocument last = DialogueTextFormatter.Parse("Last notice");
        Equal(LegacySingle(last, 24, 200, "Times New Roman"), cache.Prepare(last, 24, 200, "Times New Roman"));
        Assert.InRange(cache.MeasurementCount, 1, 1024);
        cache.Clear();
        Assert.Equal(0, cache.MeasurementCount);
        Assert.Equal(0, cache.RetainedCharacters);
        Assert.Equal(0, cache.LayoutCount);
        Assert.Equal(0, cache.RetainedLayoutCharacters);
        Equal(LegacySingle(last, 24, 200, "Times New Roman"), cache.Prepare(last, 24, 200, "Times New Roman"));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void InterleavedSteadyPopupsKeepTheirLayoutsAcrossChangingStatusAndFonts(bool distinctFont)
    {
        DialogueDocument first = DialogueTextFormatter.Parse("Quick saved.");
        DialogueDocument second = DialogueTextFormatter.Parse("Guardian Force learned an ability.");
        DialogueDocument[] changing = Enumerable.Range(0, 40).Select(index => DialogueTextFormatter.Parse($"Auto · Battle 89 · frame {1258 + index * 6} · {58342 + index} steps")).ToArray();
        string secondFamily = distinctFont ? "Times New Roman" : "Arial";
        BattleMessageLayoutCache cache = new();
        BattleMessageLayout firstLayout = cache.Prepare(first, 20, 900, "Arial", fitToContent: true);
        BattleMessageLayout secondLayout = cache.Prepare(second, 20, 900, secondFamily, fitToContent: true);
        Assert.Equal(SystemTextLayout.MeasureWrapped("Mg", 20, float.PositiveInfinity, secondFamily).Y, secondLayout.LineHeight);
        LegacyPopupLayouts previous = new();
        long baseline = Allocated(() =>
        {
            foreach (DialogueDocument status in changing)
            {
                _ = previous.Prepare(status, 20, 900, "Arial");
                _ = previous.Prepare(first, 20, 900, "Arial");
                _ = previous.Prepare(second, 20, 900, secondFamily);
            }
        });
        long candidate = Allocated(() =>
        {
            foreach (DialogueDocument status in changing)
            {
                _ = cache.Prepare(status, 20, 900, "Arial", fitToContent: true);
                Assert.Same(firstLayout, cache.Prepare(first, 20, 900, "Arial", fitToContent: true));
                Assert.Same(secondLayout, cache.Prepare(second, 20, 900, secondFamily, fitToContent: true));
            }
        });
        output.WriteLine($"40 interleaved status/steady popups, distinct font={distinctFont}: legacy={baseline} B, candidate={candidate} B.");
        Assert.True(candidate < baseline / 3);
        Equal(Legacy(first, 20, 900, "Arial"), firstLayout);
        Equal(Legacy(second, 20, 900, secondFamily), secondLayout);
    }

    [Fact]
    public void InlineIconWidthsFollowTheLiveResolverAndExplicitInvalidation()
    {
        DialogueDocument document = new([new DialoguePage([new DialogueLine([
            new("First ", Microsoft.Xna.Framework.Color.White),
            new("", Microsoft.Xna.Framework.Color.White, Icon: 7),
            new(" suffix text", Microsoft.Xna.Framework.Color.White)
        ], 0)])]);
        BattleMessageLayoutCache cache = new();
        foreach (float multiplier in new[] { 1.5f, 3f })
        {
            cache.Clear();
            BattleMessageLayout actual = cache.Prepare(document, 20, 170, "Arial", (_, height) => height * multiplier);
            Equal(LegacySingle(document, 20, 170, "Arial", _ => actual.LineHeight * multiplier), actual);
        }
    }

    [Fact]
    public void LivePreviewAndBufferedRoutesShareThePreparedPopupAndClearItsOwner()
    {
        DialogueDocument document = DialogueTextFormatter.Parse("Auto · Battle 89 · frame 1258 · 58342 steps");
        using SystemTextRenderer renderer = new(null!);
        using MonoGameUiCanvas live = new(null!, null!, null!, renderer, "");
        BattleMessageLayout first = Assert.IsType<BattleMessageLayout>(live.PrepareBattleMessage(document, 20, 900, "Arial", fitToContent: true));
        Equal(Legacy(document, 20, 900, "Arial"), first);
        Assert.Same(first, live.PrepareBattleMessage(document, 20, 900, "Arial", fitToContent: true));
        BattleHudDrawBuffer buffer = new();
        const BindingFlags fields = BindingFlags.Instance | BindingFlags.NonPublic;
        typeof(BattleHudDrawBuffer).GetField("metrics", fields)!.SetValue(buffer, live);
        Assert.Same(first, buffer.PrepareBattleMessage(document, 20, 900, "Arial", fitToContent: true));
        buffer.BattleMessage(document, 20, new(0, 0, first.PopupWidth!.Value, first.LineHeight), 0, "Arial", first);
        Array operations = (Array)typeof(BattleHudDrawBuffer).GetField("operations", fields)!.GetValue(buffer)!;
        object operation = operations.GetValue(0)!;
        Assert.Same(first, operation.GetType().GetProperty("MessageLayout")!.GetValue(operation));
        live.ClearTextMeasurements();
        Assert.NotSame(first, live.PrepareBattleMessage(document, 20, 900, "Arial", fitToContent: true));

        using SkiaSharp.SKBitmap bitmap = new(1000, 750);
        using BattlePreviewCanvas preview = new(bitmap);
        BattleMessageLayout previewLayout = preview.PrepareBattleMessage(document, 20, 900, "Arial", fitToContent: true);
        Equal(first, previewLayout);
        UiRect panel = TopMessagePopup.Draw(preview, new UiTheme(), document, new(0, 0, 1000, 750), 6.4f, "Arial");
        Assert.Equal(previewLayout.PopupWidth!.Value + 50, panel.Width);
        Assert.Same(previewLayout, preview.PrepareBattleMessage(document, 20, 900, "Arial", fitToContent: true));
    }

    private static long Allocated(Action action)
    {
        long before = GC.GetAllocatedBytesForCurrentThread();
        action();
        return GC.GetAllocatedBytesForCurrentThread() - before;
    }

    private static BattleMessageLayout Legacy(DialogueDocument document, float size, float width, string family)
    {
        return new LegacyPopupLayouts().Prepare(document, size, width, family);
    }

    // Mirrors the previous MonoGame canvas caches as well as both popup wrapping passes.
    private sealed class LegacyPopupLayouts
    {
        private readonly Dictionary<(string Text, float Size, string Family), Microsoft.Xna.Framework.Vector2> measurements = [];
        private readonly Dictionary<(DialogueDocument Document, float Size, float Width, string Family), BattleMessageLayout> layouts = [];

        internal BattleMessageLayout Prepare(DialogueDocument document, float size, float width, string family)
        {
            Microsoft.Xna.Framework.Vector2 Measure(string value)
            {
                var key = (value, size, family);
                if (!measurements.TryGetValue(key, out var result))
                {
                    result = SystemTextLayout.MeasureWrapped(value, size, float.PositiveInfinity, family);
                    if (measurements.Count >= 1024)
                    {
                        measurements.Clear();
                    }
                    measurements[key] = result;
                }
                return result;
            }
            float lineHeight = Measure("Mg").Y;
            DialogueVisualLine[] first = document.Pages.SelectMany(page => page.Lines).SelectMany(line => DialogueLayout.Wrap(line, width, value => Measure(value).X, false, lineHeight)).ToArray();
            float contentWidth = Math.Min(width, first.Select(line => line.Width).DefaultIfEmpty(0).Max());
            var layoutKey = (document, size, contentWidth, family);
            if (!layouts.TryGetValue(layoutKey, out BattleMessageLayout? result))
            {
                result = LegacySingle(document, size, contentWidth, family);
                if (layouts.Count >= 32)
                {
                    layouts.Clear();
                }
                layouts[layoutKey] = result;
            }
            return result with { PopupWidth = contentWidth, PopupLineCount = first.Length };
        }
    }

    private static BattleMessageLayout LegacySingle(DialogueDocument document, float size, float width, string family, Func<int, float>? iconWidth = null)
    {
        using SystemTextMeasurer measure = new(size, family);
        return new(document.Pages.SelectMany(page => page.Lines).SelectMany(line => DialogueLayout.Wrap(line, width, measure.Measure, false, measure.LineHeight, iconWidth)).ToArray(), measure.LineHeight);
    }

    private static void Equal(BattleMessageLayout expected, BattleMessageLayout actual)
    {
        Assert.Equal(expected.LineHeight, actual.LineHeight);
        Assert.Equal(expected.PopupWidth, actual.PopupWidth);
        Assert.Equal(expected.PopupLineCount, actual.PopupLineCount);
        Assert.Equal(expected.Lines.Length, actual.Lines.Length);
        for (int index = 0; index < expected.Lines.Length; index++)
        {
            DialogueVisualLine first = expected.Lines[index];
            DialogueVisualLine second = actual.Lines[index];
            Assert.Equal(first.Width, second.Width);
            Assert.Equal(first.SourceLineIndex, second.SourceLineIndex);
            Assert.Equal(first.Runs.Select(run => (run.X, run.Run.Text, run.Run.Color, run.Run.Blink)), second.Runs.Select(run => (run.X, run.Run.Text, run.Run.Color, run.Run.Blink)));
        }
    }
}
