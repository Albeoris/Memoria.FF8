using Memoria.FF8.Runtime;
using Memoria.FF8.Mods;
using Microsoft.Xna.Framework.Input;

namespace Memoria.FF8.Tests;

public sealed class StartupSequenceTests
{
    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    [InlineData(5)]
    [InlineData(6)]
    [InlineData(7)]
    [InlineData(8)]
    [InlineData(9)]
    [InlineData(10)]
    [InlineData(11)]
    [InlineData(12)]
    [InlineData(13)]
    [InlineData(14)]
    [InlineData(15)]
    public void Policy_skips_only_selected_stages_and_keeps_manual_skip_intrinsic(int mask)
    {
        StartupPolicy policy = new((mask & 1) != 0, (mask & 2) != 0, (mask & 4) != 0, (mask & 8) != 0);
        List<StartupStage> expected = [];
        if (!policy.SkipPublisherMovie)
        {
            expected.Add(StartupStage.SquareEnixMovie);
            expected.Add(StartupStage.PublisherMovie);
        }
        if (!policy.SkipSquareLogo)
        {
            expected.Add(StartupStage.SquareLogo);
        }
        if (!policy.SkipCreditsImages)
        {
            expected.Add(StartupStage.Credits);
        }
        StartupSequence sequence = new(true);
        sequence.Configure(policy);
        List<StartupStage> actual = [];
        while (sequence.Active)
        {
            actual.Add(sequence.Stage);
            sequence.Advance(TimeSpan.FromSeconds(1));
            Assert.True(sequence.HandleInput(true, false));
            Assert.Equal(TimeSpan.Zero, sequence.Elapsed);
        }
        Assert.Equal(expected, actual);
        Assert.Same(policy, sequence.Policy);

        StartupSequence cancelled = new(true);
        cancelled.Configure(policy);
        if (cancelled.Active)
        {
            cancelled.Advance(TimeSpan.FromSeconds(1));
            Assert.True(cancelled.HandleInput(false, true));
        }
        Assert.False(cancelled.Active);
        Assert.Equal(TimeSpan.Zero, cancelled.Elapsed);

        StartupSequence disabled = new(false);
        disabled.Configure(policy);
        disabled.RepeatCredits();
        Assert.False(disabled.Active);
    }

    [Theory]
    [InlineData(false, false, (int)StartupStage.SquareLogo)]
    [InlineData(true, false, (int)StartupStage.Credits)]
    [InlineData(false, true, (int)StartupStage.SquareLogo)]
    [InlineData(true, true, (int)StartupStage.Complete)]
    public void Natural_repeat_respects_skips_and_resets_elapsed(bool skipSquare, bool skipCredits, int expected)
    {
        StartupSequence sequence = new(true);
        sequence.Configure(new(SkipSquareLogo: skipSquare, SkipCreditsImages: skipCredits));
        sequence.Advance(TimeSpan.FromSeconds(3));
        sequence.RepeatCredits();
        Assert.Equal((StartupStage)expected, sequence.Stage);
        Assert.Equal(TimeSpan.Zero, sequence.Elapsed);
    }

    [Fact]
    public void Initial_unpublished_catalog_does_not_freeze_default_policy_before_real_publication()
    {
        StartupSequence sequence = new(true);
        Assert.False(sequence.TryConfigure(StartupPolicy.Default, 0));
        Assert.False(sequence.IsConfigured);
        Assert.Equal(StartupStage.SquareEnixMovie, sequence.Stage);
        Assert.Equal(TimeSpan.Zero, sequence.Elapsed);
        Assert.False(sequence.TryConfigure(StartupPolicy.Default, 0));
        Assert.True(sequence.TryConfigure(new(true, true, true, true), 1));
        Assert.True(sequence.IsConfigured);
        Assert.False(sequence.Active);
        Assert.Equal(TimeSpan.Zero, sequence.Elapsed);
    }

    [Fact]
    public void First_published_policy_keeps_disabled_startup_complete()
    {
        StartupSequence sequence = new(false);
        Assert.False(sequence.TryConfigure(StartupPolicy.Default, 0));
        Assert.False(sequence.Active);
        Assert.True(sequence.TryConfigure(new(true, true, true, true), 1));
        Assert.False(sequence.Active);
    }

    [Theory]
    [InlineData(0, 255, false)]
    [InlineData(250, 128, false)]
    [InlineData(499, 1, false)]
    [InlineData(500, 0, false)]
    [InlineData(4999, 0, false)]
    [InlineData(5000, 0, false)]
    [InlineData(5250, 127, false)]
    [InlineData(5499, 254, false)]
    [InlineData(5500, 255, true)]
    public void ArtworkFadeUsesElapsedMilliseconds(int milliseconds, byte overlay, bool finished)
    {
        StartupArtworkSlide slide = new(new(1, 1), 500, 4500, 500);
        var frame = slide.Sample(-1, TimeSpan.FromMilliseconds(milliseconds));
        Assert.False(frame.OverlayIsWhite);
        Assert.Equal(overlay, frame.OverlayValue);
        Assert.Equal(finished, frame.Finished);
    }

    [Fact]
    public void AdditionalSlidesAreSkippableAndPlayOnlyOnTheFirstPass()
    {
        StartupArtworkSlide still = new(new(1, 1), 0, 1, 0);
        StartupSequence sequence = new(true);
        StartupPolicy policy = new(SkipPublisherMovie: true) { Slides = [still, still] };
        sequence.Configure(policy);
        Assert.Equal(StartupStage.AdditionalArtwork, sequence.Stage);
        Assert.Equal(0, sequence.SlideIndex);
        Assert.Equal((byte)0, still.Sample(-1, TimeSpan.Zero).OverlayValue);
        Assert.True(still.Sample(-1, TimeSpan.FromMilliseconds(1)).Finished);
        sequence.Advance(TimeSpan.FromMilliseconds(1));
        sequence.Next();
        Assert.Equal(1, sequence.SlideIndex);
        Assert.Equal(TimeSpan.Zero, sequence.Elapsed);
        Assert.True(sequence.HandleInput(true, false));
        Assert.Equal(StartupStage.SquareLogo, sequence.Stage);
        sequence.Next();
        Assert.Equal(StartupStage.Credits, sequence.Stage);
        sequence.RepeatCredits();
        Assert.Equal(StartupStage.SquareLogo, sequence.Stage);

        StartupSequence cancelled = new(true);
        cancelled.Configure(policy);
        Assert.True(cancelled.HandleInput(false, true));
        Assert.False(cancelled.Active);
    }

    [Fact]
    public void StartupArtworkBindsImagesWithinItsOwnEnabledPackage()
    {
        ModPackage owner = NativeGameplayFixture.Package("slides", ModEffectiveStatus.Active);
        ModPackage higher = NativeGameplayFixture.Package("other", ModEffectiveStatus.Active);
        byte[] image = Memoria.FF8.Assets.Localization.LocalizationArtworkExporter.EncodePng(new(2, 1));
        ModFile picture = new(owner.Id, ModFormat.Memoria, "shell/picture.png", 1, () => image);
        ModFile other = new(higher.Id, ModFormat.Memoria, picture.RelativePath, 1, () => throw new InvalidOperationException());
        ModFile document = new(owner.Id, ModFormat.Memoria, StartupArtworkSlides.DocumentPath, 1,
            () => """{"schemaVersion":1,"slides":[{"image":"shell/picture.png","fadeInMilliseconds":0,"holdMilliseconds":10,"fadeOutMilliseconds":0}]}"""u8.ToArray());
        ModCatalogSnapshot catalog = new(1, [higher, owner], [other, document, picture]);
        var slide = Assert.Single(StartupPolicy.FromCatalog(catalog).Slides);
        Assert.Equal(2, slide.Image.Width);
        Assert.Equal(10, slide.HoldMilliseconds);
        Assert.False(StartupArtworkSlides.TryPrepare(new(2, [higher, owner], [document, other]), out _, out var diagnostics));
        Assert.Equal(owner.Id, Assert.Single(diagnostics).PackageId);
        Assert.Empty(StartupPolicy.FromCatalog(new(3, [owner with { Status = ModEffectiveStatus.Disabled }], [document])).Slides);
    }

    [Fact]
    public void Policy_is_frozen_for_the_current_presentation()
    {
        StartupSequence sequence = new(true);
        sequence.Configure(new(SkipPublisherMovie: true));
        Assert.Throws<InvalidOperationException>(() => sequence.Configure(StartupPolicy.Default));
        Assert.Equal(StartupStage.SquareLogo, sequence.Stage);
    }

    [Fact]
    public void OnlyActiveNativePackagesContributeOptionalStartupPolicy()
    {
        foreach (ModEffectiveStatus status in Enum.GetValues<ModEffectiveStatus>())
        {
            ModPackage package = NativeGameplayFixture.Package("policy", status);
            ModFile rules = NativeGameplayFixture.Rules(package, startup: Enum.GetValues<NativeStartupRule>());
            StartupPolicy policy = StartupPolicy.FromCatalog(new(1, [package], [rules]));
            Assert.Equal(status == ModEffectiveStatus.Active ? new(true, true, true, true) : StartupPolicy.Default, policy);
        }
        ModPackage intrinsic = NativeGameplayFixture.Package("manual-skip", ModEffectiveStatus.Active) with { Format = ModFormat.Junction, JunctionMetadata = new() { Behaviors = [JunctionBehavior.InstantManualSkip] } };
        Assert.Equal(StartupPolicy.Default, StartupPolicy.FromCatalog(new(3, [intrinsic], [])));
    }

    [Fact]
    public void Held_confirmation_skips_one_stage_and_release_allows_the_next_skip()
    {
        KeyboardInput keyboard = new() { Profile = ControlsProfile.CreateDefault().WithBinding(ControlAction.Confirm, ControlDevice.Keyboard, new InputChord([Keys.K], []), replaceConflicts: true) };
        StartupSequence sequence = new(true);
        InputFrame first = keyboard.Read(new KeyboardState(Keys.K), true);
        Assert.True(sequence.HandleInput(first.Confirm, first.Cancel));
        InputFrame held = keyboard.Read(new KeyboardState(Keys.K), true);
        Assert.False(sequence.HandleInput(held.Confirm, held.Cancel));
        Assert.Equal(StartupStage.PublisherMovie, sequence.Stage);
        keyboard.Read(default, true);
        InputFrame next = keyboard.Read(new KeyboardState(Keys.K), true);
        Assert.True(sequence.HandleInput(next.Confirm, next.Cancel));
        Assert.Equal(StartupStage.SquareLogo, sequence.Stage);
    }

    [Fact]
    public void Native_repeat_returns_through_square_without_replaying_publisher_logos()
    {
        StartupSequence sequence = new(true);
        sequence.RepeatCredits();
        Assert.Equal(StartupStage.SquareLogo, sequence.Stage);
        sequence.Next();
        Assert.Equal(StartupStage.Credits, sequence.Stage);
        sequence.HandleInput(true, false);
        Assert.False(sequence.Active);
    }

    [Fact]
    public void Confirm_skips_each_unpresented_stage_without_starting_a_new_game()
    {
        StartupSequence sequence = new(true);
        Assert.Equal(StartupStage.SquareEnixMovie, sequence.Stage);
        foreach (StartupStage expected in new[] { StartupStage.PublisherMovie, StartupStage.SquareLogo, StartupStage.Credits, StartupStage.Complete })
        {
            Assert.True(sequence.HandleInput(true, false));
            Assert.Equal(expected, sequence.Stage);
            Assert.Equal(TimeSpan.Zero, sequence.Elapsed);
        }
        Assert.False(sequence.HandleInput(false, false));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    public void Cancel_goes_directly_to_title_before_or_after_presentation(int stage)
    {
        foreach (int elapsed in new[] { 0, 2 })
        {
            StartupSequence sequence = new(true);
            for (int index = 0; index < stage; index++)
            {
                sequence.Next();
            }
            sequence.Advance(TimeSpan.FromSeconds(elapsed));
            Assert.True(sequence.HandleInput(true, true));
            Assert.Equal(StartupStage.Complete, sequence.Stage);
        }
    }

    [Fact]
    public void Confirm_after_visible_content_resets_the_next_stage_clock()
    {
        StartupSequence sequence = new(true);
        sequence.Advance(TimeSpan.FromSeconds(3));
        sequence.HandleInput(true, false);
        Assert.Equal(StartupStage.PublisherMovie, sequence.Stage);
        Assert.Equal(TimeSpan.Zero, sequence.Elapsed);
        sequence.Advance(TimeSpan.FromSeconds(1));
        Assert.Equal(TimeSpan.FromSeconds(1), sequence.Elapsed);
    }

    [Fact]
    public void Direct_mod_manager_launch_bypasses_the_startup_input_gate()
    {
        LaunchOptions options = LaunchOptions.Parse(["--open-mod-manager"]);
        Assert.True(options.OpenModManager);
        Assert.True(options.AcceptsPhysicalInput);
        Assert.Equal(SceneKind.Title, options.InitialState.Scene);
        StartupSequence sequence = new(StartupSequence.ShouldPlay(options));
        Assert.Equal(StartupStage.Complete, sequence.Stage);
        Assert.False(sequence.HandleInput(confirm: true, cancel: false));
    }

    [Fact]
    public void Startup_only_runs_on_a_fresh_title_launch()
    {
        LaunchOptions options = new();
        Assert.True(StartupSequence.ShouldPlay(options));
        Assert.False(StartupSequence.ShouldPlay(options with { StatePath = "standalone.json" }));
        Assert.False(StartupSequence.ShouldPlay(options with { InitialState = new GameState { Scene = SceneKind.Field } }));
        Assert.False(StartupSequence.ShouldPlay(options with { DebugUiScreen = "debug-room" }));
        StartupSequence disabled = new(false);
        Assert.False(disabled.HandleInput(true, true));
        disabled.Next();
        Assert.False(disabled.Active);
    }
}
