using Memoria.FF8.Audio;
using Memoria.FF8.GameUi;
using Memoria.FF9.Formats;
using Memoria.FF9.Resources;
using Memoria.FF9.Runtime;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace Memoria.FF8.App.Tests;

[Collection("GPU rendering")]
public sealed class Ff9TutorialDialogTests
{
    [Fact]
    public void MaskedChoicesRemoveOnlyTheirOwnRowsFromTheWindowHint()
    {
        DialogState state = new() { ChoiceCount = 4, ChoiceMask = 0b1001 };
        MessagePart[] parts =
        [
            new(MessagePartKind.Text, "Question\n"),
            new(MessagePartKind.Choice, ""),
            new(MessagePartKind.Text, "A\nB\nC\nD")
        ];
        Ff9MessageLayout layout = Ff9MessageLayout.Create(parts, state, 400, 1, 12, value => value.Length * 5, _ => 18);
        Assert.Equal([-1, 0, 3], layout.Lines.Select(row => row.Line.SourceLineIndex));
        Assert.Equal(36, layout.WithWindow((80, 5), state, 400, 1).Height);
        Assert.Equal(48, layout.WithWindow((80, 6), state, 400, 1).Height);
        Assert.Equal(36, layout.WithWindow((80, 1), state, 400, 1).Height);
    }

    [Fact]
    public void CenteredAnswersIgnoreFixedIndentationAndLeaveTheHandBesideTheText()
    {
        MessagePart[] parts =
        [
            new(MessagePartKind.Choice, ""),
            new(MessagePartKind.Feed, "", 63),
            new(MessagePartKind.Text, "Yes\n          No")
        ];
        Ff9MessageLayout layout = Ff9MessageLayout.Create(parts, null, 120, 1, 12, value => value.Length * 5, _ => 18, centerChoices: true);
        Assert.Equal(["Yes", "No"], layout.Lines.Select(entry => entry.Line.Runs.Single().Run.Text));
        foreach (Ff9MessageLine entry in layout.Lines)
        {
            DialoguePlacedRun answer = Assert.Single(entry.Line.Runs);
            Assert.True(entry.Left(layout.Width) >= 0);
            Assert.Equal(60, entry.Left(120) + answer.X + answer.Run.Text.Length * 2.5f);
        }
    }

    [Fact]
    public void TutorialIconsFollowTheUnreadRegisterIndependentlyOfAvailableQuestions()
    {
        string? path = Environment.GetEnvironmentVariable("MEMORIA_FF9_GAME_DIR");
        Assert.SkipUnless(OperatingSystem.IsWindows() && Directory.Exists(path), "Select installed FFIX field and interface resources.");
        using Ff9Resources resources = new(path);
        FieldResources field = resources.LoadField(112);
        DialogPage page = field.Page(97, 0);
        Assert.True(page.Masked);
        Assert.Equal((150, 10), page.Window);
        DialogState state = new() { ChoiceCount = page.Choices, ChoiceMask = 0x87 };
        Dictionary<int, int> values = new() { [0] = 0x7F };
        GameProgress progress = new();
        using GpuTestDevice device = new();
        using RenderTarget2D target = device.CreateTarget(960, 448);
        using PcmAudioOutput output = new(new PcmMixer());
        using Ff9Scene scene = new(device.Device, output, resources, "", new UiPreferences(), false);
        Ff9MessageLayout first = Measure();
        Assert.Equal([-1, -1, 0, 1, 2, 7], first.Lines.Select(entry => entry.Line.SourceLineIndex));
        Assert.Equal(first.LineHeight * 6, first.Height);
        Assert.Equal([0, 1, 2], Marked(first));
        Color[] unread = Draw(first);
        values[0] &= ~(1 << 1);
        Ff9MessageLayout read = Measure();
        Assert.Equal([0, 2], Marked(read));
        Assert.Equal(first.Height, read.Height);
        Color[] updated = Draw(read);
        Assert.False(unread.AsSpan().SequenceEqual(updated));
        float iconHeight = resources.NewIcon.Size.Y * 3 * 224 / 1080;
        float bottom = 3 * first.LineHeight + Math.Max(first.LineHeight, iconHeight);
        for (int y = 0; y < target.Height; y++)
        {
            if (y < MathF.Floor(3 * first.LineHeight) || y >= MathF.Ceiling(bottom))
            {
                Assert.True(unread.AsSpan(y * target.Width, target.Width).SequenceEqual(updated.AsSpan(y * target.Width, target.Width)));
            }
        }
        state.ChoiceMask = -1;
        Assert.Equal([0, 2, 3, 4, 5, 6], Marked(Measure()));
        values[0] = 0;
        Assert.Empty(Marked(Measure()));

        Ff9MessageLayout Measure()
        {
            IReadOnlyList<MessagePart> parts = progress.MessageParts(resources, field, page.Source, values);
            return scene.MeasureMessage(parts, state, target.Width, 24, page);
        }

        static int[] Marked(Ff9MessageLayout layout)
        {
            return layout.Lines.Where(entry => entry.Line.Runs.Any(run => run.Run.Icon == FieldMessages.NewIconId)).Select(entry => entry.Line.SourceLineIndex).ToArray();
        }

        Color[] Draw(Ff9MessageLayout layout)
        {
            device.Device.SetRenderTarget(target);
            device.Device.Clear(Color.Transparent);
            scene.Batch.Begin(samplerState: SamplerState.PointClamp);
            scene.PaintMessage(layout, target.Bounds, 24);
            scene.Batch.End();
            return GpuTestDevice.Read(target);
        }
    }
}
