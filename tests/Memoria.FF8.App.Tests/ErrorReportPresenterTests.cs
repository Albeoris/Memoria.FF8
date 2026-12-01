using Memoria.FF8.Platform;
using Memoria.FF8.Resources.Localization;
using Memoria.FF8.Runtime;
using Memoria.FF8.Ui;
using Microsoft.Xna.Framework.Input;

namespace Memoria.FF8.Tests;

public sealed class ErrorReportPresenterTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Fatal_exit_writes_an_archive_without_a_report_button_and_preserves_capture_failure(bool collectionFails)
    {
        string directory = Path.Combine(Path.GetTempPath(), "memoria-fatal-report-" + Guid.NewGuid().ToString("N"));
        try
        {
            ErrorIncident original = ErrorIncident.Capture(new InvalidOperationException("Original failure"), "game host");
            ErrorIncident complete = original.WithSaveUnavailableReason("No supported save boundary.");
            ErrorIncident? prepared = null;
            using ErrorReportPresenter presenter = new(_ => throw new InvalidOperationException("Clipboard must not be used during shutdown."), incident =>
            {
                prepared = incident;
                return ErrorReport.PrepareAsync(incident, directory);
            });
            presenter.Incident = original;
            TaskCompletionSource<ErrorIncident> evidence = new(TaskCreationOptions.RunContinuationsAsynchronously);
            presenter.Evidence = evidence.Task;
            Task<string?> pending = presenter.SaveForExitAsync();
            Assert.False(pending.IsCompleted);
            if (collectionFails)
            {
                evidence.SetException(new IOException("Collection interrupted."));
            }
            else
            {
                evidence.SetResult(complete);
            }
            string? archive = await pending;
            Assert.NotNull(archive);
            Assert.True(File.Exists(archive));
            Assert.NotNull(prepared);
            Assert.Equal(original.Id, prepared.Id);
            Assert.Equal("Original failure", prepared.Exception.Message);
            Assert.Equal(collectionFails ? "Save collection failed during shutdown: Collection interrupted." : complete.SaveUnavailableReason, prepared.SaveUnavailableReason);
        }
        finally
        {
            if (Directory.Exists(directory))
            {
                Directory.Delete(directory, recursive: true);
            }
            if (Directory.Exists(directory + ".pending"))
            {
                Directory.Delete(directory + ".pending", recursive: true);
            }
        }
    }

    [Theory]
    [InlineData("FFVIII field")]
    [InlineData("FFVII field")]
    public void SharedReportViewRetainsActionsAndCopiesCompleteNativeFault(string subsystem)
    {
        string? copied = null;
        using ErrorReportPresenter presenter = new(value => copied = value);
        presenter.Reset("Native fault: entity5 priority1 PC0447 opcodeF1");
        presenter.Incident = ErrorIncident.Capture(new InvalidDataException("Original native failure"), subsystem);
        UiView view = presenter.View("Game stopped");
        UiButton[] buttons = Descendants(view.Root).OfType<UiButton>().ToArray();
        Assert.Equal(new[] { "Report error", "Details", "Copy full description" }, buttons.Select(button => button.Text));
        Assert.Equal(960, view.DesignWidth);
        Assert.Equal(672, view.DesignHeight);
        buttons[2].Click!();
        Assert.Equal("Native fault: entity5 priority1 PC0447 opcodeF1", copied);
        buttons[1].Click!();
        Assert.Contains(Descendants(presenter.View("Game stopped").Root), element => element is UiScrollPanel);
        Assert.Contains(Descendants(view.Root).OfType<UiLabel>(), label => label.Text.Contains("will be public", StringComparison.Ordinal));
    }

    [Fact]
    public void PerformanceReportCanCloseAndCopyDetailsWithoutPreparingAnIssue()
    {
        string? copied = null;
        bool closed = false;
        using ErrorReportPresenter presenter = new(value => copied = value);
        string trace = Path.Combine(Path.GetTempPath(), "trace.csv");
        presenter.ShowPerformanceReport(trace, "Field 14", () => closed = true, "Viewport: 1280x720\nAdapter: confidential@example.com");
        UiButton[] buttons = Descendants(presenter.View("Performance trace recorded").Root).OfType<UiButton>().ToArray();
        Assert.Equal(new[] { "Report performance", "Details", "Copy full description", "Close" }, buttons.Select(button => button.Text));
        buttons[2].Click!();
        Assert.Contains("Field 14", copied);
        Assert.Contains("Viewport: 1280x720", copied);
        Assert.DoesNotContain("confidential@example.com", copied);
        Assert.DoesNotContain(trace, copied);
        buttons[3].Click!();
        Assert.True(closed);
    }

    [Fact]
    public void Performance_report_localizes_its_controls_and_keeps_copied_diagnostics_intact()
    {
        string? copied = null;
        using ErrorReportPresenter presenter = new(value => copied = value,
            localizePerformance: (id, fallback) => SystemTextCatalog.Translate(null, id, fallback, "fr"));
        string trace = Path.Combine(Path.GetTempPath(), "example-trace.csv");
        presenter.ShowPerformanceReport(trace, "Field 14", () => { }, "Viewport: 1280x720");
        UiView view = presenter.View("Enregistrement des FPS terminé");
        UiButton[] buttons = Descendants(view.Root).OfType<UiButton>().ToArray();
        Assert.Equal(new[] { "Signaler un problème de performances", "Détails", "Copier la description complète", "Fermer" }, buttons.Select(button => button.Text));
        buttons[2].Click!();
        Assert.Equal("Copié.", presenter.Status);
        Assert.Equal("Frame timing trace recorded. Scene: Field 14\n\nViewport: 1280x720", copied);
        buttons[1].Click!();
        Assert.Contains(Descendants(presenter.View("Enregistrement des FPS terminé").Root).OfType<UiLabel>(),
            label => label.Text.Contains("Fichier d’enregistrement : " + trace, StringComparison.Ordinal));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ErrorReportDefaultsToReportingAndCanReturnToMainMenu(bool usePointer)
    {
        int returns = 0;
        using ErrorReportPresenter presenter = new(_ => { }, returnToMainMenu: () => returns++);
        presenter.Reset("Original native failure");
        presenter.Incident = ErrorIncident.Capture(new InvalidDataException("Original native failure"), "FFVIII battle");
        UiView view = presenter.View("Game stopped");
        view.Resize(960, 672);
        Assert.Equal("Report error", Assert.IsType<UiButton>(view.FocusedElement).Text);
        UiButton returnButton = Assert.Single(Descendants(view.Root).OfType<UiButton>(), button => button.Text == "Return to main menu");
        KeyboardInput keyboard = new();
        if (usePointer)
        {
            MouseState mouse = new((int)(returnButton.Bounds.X + 10), (int)(returnButton.Bounds.Y + 10), 0, ButtonState.Pressed, ButtonState.Released, ButtonState.Released, ButtonState.Released, ButtonState.Released);
            Assert.True(presenter.Update("Game stopped", default, keyboard, mouse, 960, 672));
        }
        else
        {
            InputFrame right = default(InputFrame) with { MenuHorizontal = 1 };
            for (int index = 0; index < 3; index++)
            {
                Assert.True(presenter.Update("Game stopped", right, keyboard, default, 960, 672));
            }
            Assert.Same(returnButton, view.FocusedElement);
            Assert.True(presenter.Update("Game stopped", default(InputFrame) with { Confirm = true }, keyboard, default, 960, 672));
        }
        Assert.Equal(1, returns);
    }

    private static IEnumerable<UiElement> Descendants(UiElement element)
    {
        yield return element;
        foreach (UiElement child in element.Children)
        {
            foreach (UiElement nested in Descendants(child))
            {
                yield return nested;
            }
        }
    }
}
