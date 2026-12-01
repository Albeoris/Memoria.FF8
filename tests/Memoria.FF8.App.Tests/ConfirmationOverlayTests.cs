using Memoria.FF8.GameUi;
using Memoria.FF8.Ui;
using SkiaSharp;

namespace Memoria.FF8.App.Tests;

public sealed class ConfirmationOverlayTests
{
    [Theory]
    [InlineData(320, 240)]
    [InlineData(1280, 720)]
    [InlineData(2560, 1440)]
    public async Task ExitConfirmationIsCompactAndCentered(int width, int height)
    {
        using GameConfirmationOverlay overlay = new(compact: true);
        var request = new GameConfirmationRequest("Выйти из игры?\nНесохранённый прогресс будет потерян.", "Выход из игры", "Отмена", "Выйти");
        Task<bool> decision = overlay.ShowAsync(request, TestContext.Current.CancellationToken);
        using SKBitmap image = new(width, height, SKColorType.Rgba8888, SKAlphaType.Unpremul);
        using BattlePreviewCanvas canvas = new(image, "");
        var theme = new VectorUiTheme();
        overlay.Draw(canvas, theme, new UiRect(0, 0, width, height), SystemFontCatalog.DefaultFamily);

        SKColor panel = new(16, 24, 36);
        int[] panelColumns = Enumerable.Range(0, width).Where(x => image.GetPixel(x, height / 2) == panel).ToArray();
        int[] panelRows = Enumerable.Range(0, height).Where(y => image.GetPixel(width / 2, y) == panel).ToArray();
        Assert.InRange(panelColumns[^1] - panelColumns[0], 200, 720);
        Assert.InRange(panelRows[^1] - panelRows[0], 60, 270);
        Assert.InRange(panelColumns[0] + panelColumns[^1], width - 3, width + 3);
        Assert.InRange(panelRows[0] + panelRows[^1], height - 3, height + 3);
        Assert.False(overlay.AcceptSelected);
        if (Environment.GetEnvironmentVariable("MEMORIA_FF8_PRESENTATION_OUTPUT") is { Length: > 0 } directory)
        {
            Directory.CreateDirectory(directory);
            image.SavePng(Path.Combine(directory, $"exit-confirmation-{width}x{height}.png"));
        }

        overlay.Handle(UiKey.Confirm);
        Assert.False(await decision);
    }

    [Fact]
    public async Task Retained_confirmation_draws_while_waiting_and_requires_a_new_mouse_press()
    {
        using GameConfirmationOverlay overlay = new();
        string review = string.Join("\n", Enumerable.Range(1, 35).Select(index => $"Change {index}: review preserved model data and progression."));
        Task<bool> decision = overlay.ShowAsync(review, "Review import changes", TestContext.Current.CancellationToken);
        using SKBitmap image = new(960, 672, SKColorType.Rgba8888, SKAlphaType.Unpremul);
        using BattlePreviewCanvas canvas = new(image, "");
        overlay.Draw(canvas, new VectorUiTheme(), new UiRect(0, 0, 960, 672), SystemFontCatalog.DefaultFamily);
        Assert.False(decision.IsCompleted);
        Assert.Contains(image.Pixels, color => color.Red > 160);
        overlay.Pointer(720, 578, true);
        Assert.False(decision.IsCompleted);
        overlay.Handle(UiKey.PageDown);
        overlay.Draw(canvas, new VectorUiTheme(), new UiRect(0, 0, 960, 672), SystemFontCatalog.DefaultFamily);
        if (Environment.GetEnvironmentVariable("MEMORIA_FF8_PRESENTATION_OUTPUT") is { Length: > 0 } directory)
        {
            Directory.CreateDirectory(directory);
            image.SavePng(Path.Combine(directory, "in-game-confirmation.png"));
        }
        overlay.Pointer(720, 578, false);
        overlay.Pointer(720, 578, true);
        Assert.True(await decision);
    }
}
