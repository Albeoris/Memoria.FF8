using Memoria.FF8.GameUi;
using Memoria.FF8.Runtime;
using Memoria.FF8.Ui;
using SkiaSharp;

namespace Memoria.FF8.App.Tests;

public sealed class BattleHudHpGaugeLayoutTests
{
    [Theory]
    [InlineData(1, 960, 672, 1f)]
    [InlineData(2, 960, 672, 1.65f)]
    [InlineData(3, 1920, 1080, 1f)]
    [InlineData(4, 640, 448, 1.5f)]
    [InlineData(6, 960, 672, 1f)]
    [InlineData(11, 1440, 810, 3f)]
    public void VectorGaugesFitBetweenHpAndStatusRows(int count, int width, int height, float textScale)
    {
        BattleHudController hud = Create(count, textScale);
        hud.ConfigureHpGauges(true, false);
        UiView view = hud.BuildView();
        view.Resize(width, height);
        VectorUiTheme theme = new();
        BattleUiTests.TestCanvas canvas = new();
        view.Draw(canvas, theme);

        BattleHudLayout layout = new(new(0, 0, width, height));
        var gauges = canvas.Fills.Where(fill => fill.Color == theme.BorderDark && Math.Abs(fill.Bounds.Height - 4 * layout.Scale) < 0.01f).Select(fill => fill.Bounds).ToArray();
        var atb = canvas.Fills.Where(fill => fill.Color == new UiColor(22, 22, 27)).Select(fill => fill.Bounds).ToArray();
        var names = canvas.TextDraws.Where(draw => draw.Text.StartsWith("Al", StringComparison.Ordinal)).Select(draw => draw.Bounds).ToArray();
        var currentHp = canvas.TextDraws.Where(draw => draw.Text == "36000").Select(draw => draw.Bounds).ToArray();
        var hp = canvas.TextDraws.Where(draw => draw.Text == "60000").Select(draw => draw.Bounds).ToArray();
        var statuses = canvas.TextDraws.Where(draw => draw.Text == "Haste").Select(draw => draw.Bounds).ToArray();
        Assert.NotEmpty(gauges);
        Assert.Equal(hp.Length, gauges.Length);
        Assert.Equal(hp.Length, atb.Length);
        Assert.Equal(hp.Length, names.Length);
        Assert.Equal(hp.Length, statuses.Length);
        if (count < 11)
        {
            Assert.Equal(count, gauges.Length);
        }
        else
        {
            Assert.Contains(canvas.TextDraws, draw => draw.Text == "▼");
        }

        for (int index = 0; index < gauges.Length; index++)
        {
            UiRect gauge = gauges[index];
            Assert.True(gauge.X <= currentHp[index].X + 0.01f);
            Assert.True(gauge.X < hp[index].X && gauge.Right >= hp[index].Right - 0.01f);
            Assert.True(gauge.Y > hp[index].Bottom && gauge.Right < atb[index].X);
            Assert.Equal((hp[index].Y + gauge.Bottom) / 2, atb[index].Y + atb[index].Height / 2, 3);
            Assert.Equal(atb[index].Y + atb[index].Height / 2, names[index].Y + names[index].Height / 2, 3);
            Assert.True(names[index].Right < gauge.X);
            Assert.True(gauge.Bottom < statuses[index].Y && statuses[index].Bottom <= height);
            Assert.Contains(canvas.Fills, fill => fill.Color == new UiColor(126, 240, 250) && fill.Bounds.X >= gauge.X && fill.Bounds.Right <= gauge.Right && fill.Bounds.Y > gauge.Y && fill.Bounds.Bottom < gauge.Bottom);
            if (count <= 4)
            {
                BattleHudPartyRow row = BattleHudLayout.PartyRow(index, count, textScale, showHpGauges: true);
                BattleHudVitalColumns columns = layout.MeasureHpGaugeColumns(canvas, textScale, count == 4 ? row.VitalHeight : null, 60000);
                Assert.Equal(layout.PartyHpGauge(row, columns), gauge);
            }
        }
    }

    [Fact]
    public void SyntheticTwelveSlotLayoutReservesTheGaugeInEachColumn()
    {
        BattleUiTests.TestCanvas canvas = new();
        BattleHudLayout layout = new(new(0, 0, 1440, 810));
        BattleHudPartyContent[] party = Enumerable.Range(1, 12).Select(index => new BattleHudPartyContent($"Ally {index}", "36000", "60000", 24)).ToArray();
        BattleHudPartyList plain = BattleHudPartyList.Measure(canvas, layout, party, 1, 0, 11);
        BattleHudPartyList gauged = BattleHudPartyList.Measure(canvas, layout, party, 1, 0, 11, showHpGauges: true);

        Assert.Equal(Enumerable.Range(0, 12), gauged.VisibleIndices());
        Assert.Equal(plain.Row(0).Height + BattleHudLayout.HpGaugeSpace, gauged.Row(0).Height);
        Assert.Equal(gauged.Row(0).Y, gauged.Row(6).Y);
        Assert.True(gauged.Row(11).Bottom < gauged.Panel.Bottom);
    }

    [Fact]
    public void ExpandedTracksRemainAnchoredWhenHpLosesDigits()
    {
        BattleHudController hud = Create(7, 1.5f);
        hud.ConfigureHpGauges(true, false);
        UiView view = hud.BuildView();
        view.Resize(960, 672);
        VectorUiTheme theme = new();
        UiRect[] original = Tracks();
        Assert.NotEmpty(original);
        foreach (BattleCombatant actor in hud.Party)
        {
            actor.CurrentHp = 601;
        }
        Assert.Equal(original, Tracks());

        UiRect[] Tracks()
        {
            BattleUiTests.TestCanvas canvas = new();
            view.Draw(canvas, theme);
            return canvas.Fills.Where(fill => fill.Color == theme.BorderDark && fill.Bounds.Height == 4).Select(fill => fill.Bounds).ToArray();
        }
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    public void ClassicOrDisabledGaugesKeepTheExistingHud(bool vector, bool showGauges)
    {
        BattleHudController hud = Create(4, 1);
        UiTheme theme = vector ? new VectorUiTheme() : new UiTheme();
        UiView view = hud.BuildView();
        view.Resize(960, 672);
        BattleUiTests.TestCanvas original = new();
        view.Draw(original, theme);

        hud.ConfigureHpGauges(showGauges, true);
        BattleUiTests.TestCanvas configured = new();
        view.Draw(configured, theme);

        Assert.Equal(original.TextDraws, configured.TextDraws);
        Assert.Equal(original.Fills, configured.Fills);
    }

    [Theory]
    [InlineData(2, 1654, 1071, 1f)]
    [InlineData(3, 1280, 896, 1f)]
    [InlineData(4, 640, 448, 1.5f)]
    [InlineData(6, 960, 672, 1f)]
    [InlineData(11, 1440, 810, 3f)]
    public void FillAndAlignmentSurviveRasterizationWithTheActualVectorFont(int count, int width, int height, float textScale)
    {
        BattleHudController hud = Create(count, textScale);
        hud.ConfigureHpGauges(true, false);
        UiView view = hud.BuildView();
        view.Resize(width, height);
        using SKBitmap bitmap = new(width, height);
        using BattlePreviewCanvas canvas = new(bitmap, "");
        view.Draw(canvas, new VectorUiTheme());

        int fillRows = 0;
        int firstFillRow = -1;
        for (int y = height / 2; y < height; y++)
        {
            int fillPixels = 0;
            for (int x = width / 2; x < width; x++)
            {
                SKColor pixel = bitmap.GetPixel(x, y);
                if (IsHpFill(pixel))
                {
                    fillPixels++;
                }
            }
            if (fillPixels >= 15)
            {
                if (firstFillRow < 0)
                {
                    firstFillRow = y;
                }
                fillRows++;
            }
        }
        Assert.True(fillRows >= (count > 6 ? 1 : count), $"Only {fillRows} rows contained the Vector progress gradient.");
        BattleHudLayout layout = new(new(0, 0, width, height));
        if (count <= 4)
        {
            for (int index = 0; index < count; index++)
            {
                BattleHudPartyRow row = BattleHudLayout.PartyRow(index, count, textScale, showHpGauges: true);
                UiRect currentHp = layout.Rect(650, row.Top, 81, row.VitalHeight);
                UiRect maximumHp = layout.Rect(760, row.Top, 64, row.VitalHeight);
                if (count == 3)
                {
                    Assert.Equal(5, CountGlyphRuns(bitmap, currentHp));
                }
                UiRect name = layout.Rect(520, row.Top, 126, row.VitalHeight + BattleHudLayout.HpGaugeSpace);
                AssertCenters(name, currentHp, maximumHp, (int)layout.Rect(925, 0, 0, 0).X, (int)MathF.Round(layout.PartyHpGauge(row).Bottom));
            }
        }
        else
        {
            BattleHudPartyContent[] party = Enumerable.Range(1, count).Select(index => new BattleHudPartyContent($"Ally {index}", "36000", "60000", 24)).ToArray();
            BattleHudPartyList rows = BattleHudPartyList.Measure(canvas, layout, party, textScale, 0, 0, showHpGauges: true);
            float bandHeight = (count == 11 ? 38 : 28) * layout.Scale;
            float bandTop = firstFillRow - bandHeight;
            CheckExpandedColumn(rows.Row(0));
            if (count == 11)
            {
                CheckExpandedColumn(rows.Row(6));
                float leftEdge = rows.Row(0).Right;
                float rightEdge = rows.Row(6).X;
                UiRect columnGap = layout.Rect(leftEdge, 0, rightEdge - leftEdge, 0);
                Assert.Equal(0, CountGlyphRuns(bitmap, columnGap with { Y = bandTop, Height = bandHeight }));
            }

            void CheckExpandedColumn(UiRect row)
            {
                float hpRight = row.Right - 18 - rows.GaugeWidth;
                int trackEnd = (int)layout.Rect(hpRight, 0, 0, 0).X - 4;
                UiRect band = layout.Rect(row.X + 8, 0, hpRight - row.X - 8, 0) with { Y = bandTop, Height = bandHeight };
                int firstHpPixel = Enumerable.Range((int)band.X, (int)band.Width).First(x => IsHpFill(bitmap.GetPixel(x, firstFillRow)));
                float halfWidth = (band.Right - firstHpPixel) / 2;
                UiRect currentHp = band with { X = firstHpPixel, Width = halfWidth * 0.88f };
                UiRect maximumHp = band with { X = band.Right - halfWidth * 0.88f, Width = halfWidth * 0.88f };
                int gaugeBottom = firstFillRow;
                while (gaugeBottom < height && bitmap.GetPixel(trackEnd, gaugeBottom).Blue > 10)
                {
                    gaugeBottom++;
                }
                UiRect name = band with { Width = firstHpPixel - band.X - 3, Height = gaugeBottom - band.Y };
                AssertCenters(name, currentHp, maximumHp, (int)layout.Rect(row.Right - 15, 0, 0, 0).X, gaugeBottom);
            }
        }
        SaveOptionalRender(bitmap, $"vector-hp-gauges-{count}-{width}x{height}.png");

        static bool IsHpFill(SKColor pixel) => pixel.Blue >= 80 && pixel.Blue - pixel.Red > 26 && pixel.Green - pixel.Red > 22;

        int[] InkRows(UiRect bounds)
        {
            List<int> rows = [];
            for (int y = (int)bounds.Y; y < (int)bounds.Bottom; y++)
            {
                for (int x = (int)bounds.X; x < (int)bounds.Right; x++)
                {
                    SKColor pixel = bitmap.GetPixel(x, y);
                    if (pixel.Red > 150 && pixel.Red == pixel.Green && pixel.Green == pixel.Blue)
                    {
                        rows.Add(y);
                        break;
                    }
                }
            }
            Assert.NotEmpty(rows);
            return rows.ToArray();
        }

        void AssertCenters(UiRect name, UiRect currentHp, UiRect maximumHp, int x, int gaugeBottom)
        {
            int inkTop = Math.Min(InkRows(currentHp)[0], InkRows(maximumHp)[0]);
            int scanTop = Math.Min(inkTop, (int)Math.Min(currentHp.Y, maximumHp.Y));
            int scanBottom = Math.Min(height, gaugeBottom + 8);
            int[] atbRows = Enumerable.Range(scanTop, scanBottom - scanTop).Where(y => bitmap.GetPixel(x, y) == new SKColor(22, 22, 27)).ToArray();
            Assert.NotEmpty(atbRows);
            float center = (atbRows[0] + atbRows[^1] + 1) / 2f;
            Assert.InRange(center - (inkTop + gaugeBottom) / 2f, -2, 2);
            int[] nameRows = InkRows(name);
            float nameCenter = (nameRows[0] + nameRows[^1] + 1) / 2f;
            Assert.InRange(nameCenter - center, -2, 2);
        }
    }

    [Fact]
    public void LiveHudPaintsDamageAndHealingSegmentsThenFadesThem()
    {
        const int width = 1280;
        const int height = 896;
        BattleHudController hud = Create(2, 1);
        hud.ConfigureHpGauges(true, true);
        UiView view = hud.BuildView();
        view.Resize(width, height);
        VectorUiTheme theme = new();
        BattleHudLayout layout = new(new(0, 0, width, height));
        UiRect damageTrack = layout.PartyHpGauge(BattleHudLayout.PartyRow(0, 2, 1, showHpGauges: true));
        UiRect healingTrack = layout.PartyHpGauge(BattleHudLayout.PartyRow(1, 2, 1, showHpGauges: true));
        using SKBitmap baseline = Draw();
        Assert.False(IsDamage(Sample(baseline, damageTrack, 0.45f)));
        Assert.False(IsHealing(Sample(baseline, healingTrack, 0.75f)));

        hud.Party[0].CurrentHp = 18000;
        hud.Party[1].CurrentHp = 54000;
        hud.AdvancePresentation(TimeSpan.FromMilliseconds(64));
        using SKBitmap changed = Draw();
        Assert.True(IsDamage(Sample(changed, damageTrack, 0.45f)));
        Assert.True(IsHealing(Sample(changed, healingTrack, 0.75f)));
        Assert.False(IsDamage(Sample(changed, damageTrack, 0.65f)));
        Assert.False(IsHealing(Sample(changed, healingTrack, 0.50f)));
        SaveOptionalRender(changed, $"vector-hp-changes-{width}x{height}.png");

        hud.AdvancePresentation(TimeSpan.FromSeconds(1));
        using SKBitmap faded = Draw();
        Assert.False(IsDamage(Sample(faded, damageTrack, 0.45f)));
        Assert.False(IsHealing(Sample(faded, healingTrack, 0.75f)));

        SKBitmap Draw()
        {
            SKBitmap bitmap = new(width, height);
            using BattlePreviewCanvas canvas = new(bitmap, "");
            view.Draw(canvas, theme);
            return bitmap;
        }

        static SKColor Sample(SKBitmap bitmap, UiRect track, float ratio) => bitmap.GetPixel((int)(track.X + track.Width * ratio), (int)(track.Y + track.Height / 2));
        static bool IsDamage(SKColor color) => color.Red - color.Green > 60 && color.Red - color.Blue > 60;
        static bool IsHealing(SKColor color) => color.Green - color.Red > 50 && color.Green - color.Blue > 40;
    }

    [Fact]
    public void DeltaTintUsesTheChangeRangeAndKeepsTinyChangesVisible()
    {
        VectorUiTheme theme = new();
        BattleUiTests.TestCanvas canvas = new();
        UiRect track = new(0, 0, 102, 4);
        UiColor damage = new(255, 88, 85, 180);
        UiColor healing = new(80, 240, 118, 100);
        theme.ThinProgress(canvas, track, 0.6f, 0.75f, 0.5f, damage);
        theme.ThinProgress(canvas, track, 0.6f, 0.5f, 0.5001f, healing);

        Assert.Equal(new UiRect(51, 1, 25, 2), Assert.Single(canvas.Fills, fill => fill.Color == damage).Bounds);
        Assert.Equal(new UiRect(51, 1, 1, 2), Assert.Single(canvas.Fills, fill => fill.Color == healing).Bounds);
    }

    private static void SaveOptionalRender(SKBitmap bitmap, string name)
    {
        if (Environment.GetEnvironmentVariable("MEMORIA_FF8_BATTLE_HP_GAUGE_RENDER_DIR") is not { Length: > 0 } directory)
        {
            return;
        }
        Directory.CreateDirectory(directory);
        using SKImage image = SKImage.FromBitmap(bitmap);
        using SKData encoded = image.Encode(SKEncodedImageFormat.Png, 100);
        using FileStream output = File.Create(Path.Combine(directory, name));
        encoded.SaveTo(output);
    }

    private static int CountGlyphRuns(SKBitmap bitmap, UiRect bounds)
    {
        int count = 0;
        bool previousInk = false;
        for (int x = (int)bounds.X; x < (int)bounds.Right; x++)
        {
            bool ink = false;
            for (int y = (int)bounds.Y; y < (int)bounds.Bottom; y++)
            {
                SKColor pixel = bitmap.GetPixel(x, y);
                if (pixel.Red > 150 && pixel.Red == pixel.Green && pixel.Green == pixel.Blue)
                {
                    ink = true;
                    break;
                }
            }
            if (ink && !previousInk)
            {
                count++;
            }
            previousInk = ink;
        }
        return count;
    }

    private static BattleHudController Create(int count, float textScale)
    {
        BattleSession session = new(new BattleDefinition
        {
            Combatants =
            [
                .. Enumerable.Range(1, count).Select(index => new BattleCombatantDefinition
                {
                    Id = $"party-{index}",
                    Name = $"Ally {index}",
                    IsPlayer = true,
                    MaximumHp = 60000,
                    CurrentHp = 36000,
                    InitialAtb = 4000,
                    NativeStatus1 = 2
                }),
                new() { Id = "enemy", Name = "Enemy" }
            ]
        }, BattleAtbMode.Normal);
        return new(session, (_, _) => { }, () => { }, () => { }, readPresentationUi: BattleHudTestPresentation.Visible) { TextScale = textScale };
    }
}
