using Memoria.FF7.Formats;
using Memoria.FF7.Resources;
using Memoria.FF7.Runtime;
using Memoria.FF8.GameUi;
using Memoria.FF8.Ui;

namespace Memoria.FF8.App.Tests;

public sealed class Ff7BattlePresentationSettingsTests
{
    [Theory]
    [InlineData((byte)0x20, null, false, false)]
    [InlineData((byte)0x20, 4, true, true)]
    [InlineData((byte)Ff7BattleCommand.Magic, 4, false, false)]
    [InlineData((byte)Ff7BattleCommand.Magic, 4, true, true)]
    [InlineData((byte)Ff7BattleCommand.Magic, 0, false, true)]
    [InlineData((byte)Ff7BattleCommand.Magic, null, false, true)]
    public void EnemyPreferenceUsesTheTitleOwner(byte command, int? actorSlot, bool preference, bool shown)
    {
        Ff7BattleActionTitle title = new(command, 0) { ActorSlot = actorSlot };

        Assert.Equal(shown, Ff7Scene.ShowBattleActionTitle(title, preference));
    }

    [Fact]
    public void ChangesInPartyHpUseTheSharedColorsAndExpire()
    {
        Ff7Scene.Ff7PartyHpFeedback feedback = default;
        feedback = feedback.Observe(new(0, 100, 100), 0);
        Assert.Equal(0f, feedback.Change.Read(0).Strength);

        feedback = feedback.Observe(new(0, 40, 100), 1);
        var lost = feedback.Change.Read(1);
        Assert.Equal((1f, 0.4f, 1f, false), lost);
        Assert.Equal(0f, feedback.Change.Read(2).Strength);

        feedback = feedback.Observe(new(0, 60, 100), 2);
        var restored = feedback.Change.Read(2);
        Assert.Equal((0.4f, 0.6f, 1f, true), restored);
        Assert.Equal(0f, feedback.Observe(new(1, 45, 100), 2).Change.Read(2).Strength);
        Assert.Equal(0f, feedback.Observe(new(0, 60, 150), 2).Change.Read(2).Strength);

        BattleUiTests.TestCanvas canvas = new();
        VectorUiTheme theme = new();
        UiRect gauge = new(0, 0, 100, 4);
        BattleHudElement.DrawHpGauge(canvas, theme, gauge, lost.ToRatio, lost);
        BattleHudElement.DrawHpGauge(canvas, theme, gauge with { Y = 4 }, restored.ToRatio, restored);

        Assert.Contains(canvas.Fills, draw => draw.Color == new UiColor(255, 88, 85, 224));
        Assert.Contains(canvas.Fills, draw => draw.Color == new UiColor(80, 240, 118, 224));
    }

    [Fact]
    public void TargetRowsDrawKnownDefensesAndKeepUnknownValuesConcealed()
    {
        var profile = ((ushort)1, Ff7NativeBattleActionResolver.Poison);
        Ff7TargetScan resistant = Scan(4, -100, Ff7NativeBattleActionResolver.Poison);
        BattleResistanceBadge[] known = Ff7Scene.Ff7ResistanceBadges(profile, resistant);
        BattleResistanceBadge[] unknown = Ff7Scene.Ff7ResistanceBadges(profile, null);
        Assert.Collection(known,
            badge => Assert.Equal(BattleResistanceTone.Favorable, badge.Tone),
            badge => Assert.Equal(BattleResistanceTone.Immune, badge.Tone));
        Assert.All(unknown, badge => Assert.Equal("??", badge.Value));

        BattleHudLayout layout = new(new(0, 0, 960, 672));
        BattleUiTests.TestCanvas canvas = new();
        Ff7Scene.DrawBattleTargetChoices(canvas, new UiTheme(), layout, 1, [new(4, "Known", ResistanceBadges: known), new(5, "Unknown", ResistanceBadges: unknown)], 0, false);

        Assert.Contains(canvas.TextDraws, draw => draw.Text == known[0].Value);
        Assert.Contains(canvas.TextDraws, draw => draw.Text == known[1].Value);
        Assert.Equal(2, canvas.TextDraws.Count(draw => draw.Text == "??"));
        Assert.Contains(canvas.TextDraws, draw => draw.Text == "Unknown");
    }

    [Fact]
    public void FullHintsColorTheSpellNameWhenTheEligibleEnemiesEstablishAResult()
    {
        var profile = ((ushort)1, 0u);
        Dictionary<int, Ff7TargetScan> scans = new() { [4] = Scan(4, 100), [5] = Scan(5, -100) };
        Assert.Equal(BattleResistanceTone.Normal, Ff7Scene.Ff7MagicHintTone(profile, (1 << 4) | (1 << 6), scans));
        Assert.Equal(BattleResistanceTone.Warning, Ff7Scene.Ff7MagicHintTone(profile, 1 << 4, scans));
        BattleResistanceTone tone = Ff7Scene.Ff7MagicHintTone(profile, (1 << 4) | (1 << 5), scans);
        Assert.Equal(BattleResistanceTone.Favorable, tone);

        BattleHudLayout layout = new(new(0, 0, 960, 672));
        BattleUiTests.TestCanvas canvas = new();
        UiTheme theme = new();
        Ff7Scene.DrawBattleChoices(canvas, theme, layout, 1, "MAGIC", [new("Fire", "4 MP", Tone: tone)], 0, magic: true);

        Assert.Contains(canvas.TextDraws, draw => draw.Text == "Fire" && draw.Color == tone.Color(theme));
        Assert.Contains(canvas.TextDraws, draw => draw.Text == "4 MP" && draw.Color == theme.Foreground);
    }

    [Fact]
    public void ScannedEnemyTypeSurvivesAFieldSaveAndIsOptionalInOlderSaves()
    {
        string? root = Environment.GetEnvironmentVariable("MEMORIA_FF7_GAME_DIR");
        Assert.SkipUnless(!string.IsNullOrWhiteSpace(root), "Select original FFVII resources.");
        Ff7Installation installation = Ff7Installation.Discover(root!);
        using Ff7Session session = Ff7Session.NewGame(installation);
        Ff7SessionSave before = RoundTrip(session.Capture());
        SceneFormation formation = SceneArchive.Read(File.ReadAllBytes(installation.GetRequired(Ff7ResourceRole.BattleScenes).Path))[300];
        IReadOnlyList<KernelSection> kernel = KernelArchive.Read(File.ReadAllBytes(installation.GetRequired(Ff7ResourceRole.Kernel).Path));
        Ff7BattleSession battle = new(formation, session.Progress, kernel, Ff7PcExecutableData.Load(installation).NativeMateriaStatModifiers, 1);
        Ff7BattleActorState enemy = battle.Actors.First(actor => actor.Actor.Slot >= 4);
        Ff7TargetScan scan = battle.ReadTargetScan(enemy.Actor.Slot, "Sense");

        using Ff7Session older = Ff7Session.Restore(installation, before);
        Assert.Null(before.ScannedEnemies);
        Assert.False(older.IsEnemyScanned(enemy.Identity));
        session.RecordTargetScan(scan);
        session.RecordTargetScan(scan);
        Ff7SessionSave after = RoundTrip(session.Capture());
        using Ff7Session restored = Ff7Session.Restore(installation, after);

        Assert.Equal(scan.EnemyId, Assert.Single(after.ScannedEnemies!));
        Assert.True(restored.IsEnemyScanned(enemy.Identity));
        Assert.Equal(before.Progress.Gil, after.Progress.Gil);
        Assert.Equal(before.Process.Tick, after.Process.Tick);

        static Ff7SessionSave RoundTrip(Ff7SessionSave save)
        {
            using MemoryStream stream = new();
            CombinedSessionCodec.Write(stream, new() { ActiveGame = SessionGame.Ff7, Ff7 = save });
            stream.Position = 0;
            return CombinedSessionCodec.Read(stream).Ff7!;
        }
    }

    private static Ff7TargetScan Scan(int slot, int fireResistance, uint immunities = 0)
    {
        return new(1, slot, "Sense", "Target", "", 4, 50, 100, 1, 1, 1, 1, 1, 1, [fireResistance, 0, 0, 0, 0, 0, 0, 0, 0], immunities);
    }
}
