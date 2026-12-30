using Memoria.FF7.Formats;
using Memoria.FF7.Resources;
using Memoria.FF7.Runtime;

namespace Memoria.FF8.App.Tests;

public sealed class Ff7BattleLocalizationTests
{
    private sealed record Localizer(IReadOnlyDictionary<string, string> Values) : IFf7TextLocalizer
    {
        public string? Find(string key) => Values.GetValueOrDefault(key);
    }

    [Fact]
    public void BadgesAndResistanceHintsLookUpTheSameStatus()
    {
        Localizer localizer = new(new Dictionary<string, string>
        {
            [Ff7TextKeys.Executable("battleStatus", 3)] = "Яд",
            [Ff7TextKeys.Executable("element", 5)] = "Гравитация"
        });
        Assert.Equal("Яд", Assert.Single(Ff7Scene.Ff7StatusBadges(8, localizer)).Name);
        var hints = Ff7Scene.Ff7ResistanceBadges((32, 8), null, new(Localizer: localizer));
        Assert.Equal(new[] { "Гравитация", "Яд" }, hints.Select(badge => badge.Label));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void QueuedSceneTextSurvivesRestoreWithOrWithoutTheOriginalMessageOffset(bool hasOffset)
    {
        string? root = Environment.GetEnvironmentVariable("MEMORIA_FF7_GAME_DIR");
        Assert.SkipWhen(string.IsNullOrWhiteSpace(root), "Select original FFVII resources for the scene message check.");
        Localizer localizer = new(new Dictionary<string, string>
        {
            [Ff7TextKeys.Kernel(8, 2)] = "Магия",
            [Ff7TextKeys.CharacterName(0)] = "Боец",
            [Ff7TextKeys.SceneAttack(81, 0)] = "Удар",
            [Ff7TextKeys.SceneEnemy(81, 22)] = "Враг",
            [Ff7TextKeys.EnemyMessage(81, 22, 1, 1)] = "{character:0} — текст"
        });
        Ff7Installation installation = Ff7Installation.Discover(root).WithLocalizer(localizer);
        IReadOnlyList<KernelSection> kernel = KernelArchive.Read(File.ReadAllBytes(installation.GetRequired(Ff7ResourceRole.Kernel).Path));
        IReadOnlyList<short> modifiers = Ff7PcExecutableData.Load(installation).NativeMateriaStatModifiers;
        var group = Ff7Scene.HostBattleMenuGroup((Ff7BattleCommand.Magic, "Magic"), [new(Ff7BattleCommand.Magic, 1, 0, true, true)]);
        Assert.Equal("Магия", Ff7Scene.BattleGroupName(installation, group, guest: false));
        Assert.Equal("Magic", Ff7Scene.BattleGroupName(installation, group, guest: true));
        Assert.Equal((Ff7BattleCommand.Magic, "Magic"), group.Category);
        using Ff7Session session = Ff7Session.NewGame(installation);
        Ff7Progress progress = session.Progress with { Party = [0, 1, 255] };
        byte[] scenes = File.ReadAllBytes(installation.GetRequired(Ff7ResourceRole.BattleScenes).Path);
        SceneFormation formation = SceneArchive.Read(scenes)[324];
        Ff7BattleSession first = new(formation, progress, kernel, modifiers, 1, installation: installation);
        ReadOnlySpan<byte> script = first.Data.Enemies[0].Scripts![1].Span;
        Range range = Ff7BattleText.MessageRanges(script)[1];
        string exported = Ff7GameTextExport.Scenes(scenes)[Ff7TextKeys.EnemyMessage(81, 22, 1, 1)];
        Assert.Equal(Ff7BattleText.Decode(script[range]), exported);
        Ff7BattleQueuedCommand command = Ff7BattleQueuedCommand.FromAi(new(4, 0x21, 0, -1, 0, script[range].ToArray(), 1, 0) { MessageOffset = hasOffset ? range.Start.Value : null });
        Ff7BattleSnapshot snapshot = first.Capture();
        Ff7BattleCommandQueueState queue = Ff7BattleCommandQueue.Enqueue(snapshot.Queue, command);
        Ff7BattleSession restored = new(formation, progress, kernel, modifiers, 1, snapshot: snapshot with { Queue = queue }, installation: installation);
        Assert.Equal("Боец", restored.Name(0));
        Assert.Equal("Враг", restored.Name(4));
        Assert.Equal("Удар", restored.SceneAttackName(0));
        for (int frame = 0; frame < 60 && restored.Message is null; frame++)
        {
            restored.Advance();
        }
        Assert.Equal("Боец — текст", restored.Message);
    }
}
