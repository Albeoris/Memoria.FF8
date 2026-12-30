using System.Text.Json;
using Memoria.FF7.Formats;
using Memoria.FF7.Resources;
using Memoria.FF7.Runtime;
using Memoria.FF9.Resources;
using Memoria.FF9.Runtime;

namespace Memoria.FF8.App.Tests;

public sealed class Ff7VisitorTheftTests
{
    [Theory]
    [InlineData(false, true)]
    [InlineData(true, true)]
    [InlineData(false, false)]
    public void SuccessfulVisitorTheftSurvivesRestoreAndReachesTheOriginalCounter(bool mug, bool available)
    {
        string? seventh = Environment.GetEnvironmentVariable("MEMORIA_FF7_GAME_DIR");
        string? ninth = Environment.GetEnvironmentVariable("MEMORIA_FF9_GAME_DIR");
        Assert.SkipUnless(Directory.Exists(seventh) && Directory.Exists(ninth), "Select installed FFVII and FFIX resources.");
        Ff7Installation installation = Ff7Installation.Discover(seventh!);
        using Ff7Session original = Ff7Session.NewGame(installation);
        using Ff9Resources resources = new(ninth!);
        Ff9Session nine = Ff9Session.NewGame(resources, retainEffectGraphics: false);
        nine.Progress.StealCount = 12;
        byte[] source = nine.Capture();
        using CrossoverFf9Guest visitors = new(ninth, source);
        if (mug)
        {
            visitors.Member(0).EquippedSupport |= 1UL << (int)SupportAbility.Mug;
        }
        IReadOnlyList<KernelSection> kernel = KernelArchive.Read(File.ReadAllBytes(installation.GetRequired(Ff7ResourceRole.Kernel).Path));
        Ff7BattleVisitor thief = Ff7Scene.PrepareBattleVisitor(0, visitors, 0, Ff7NativeBattleSpells.Catalog(kernel).ToArray());
        thief = thief with { Stats = thief.Stats with { Actor = thief.Stats.Actor with { Level = 99 } } };
        SceneFormation scene = SceneArchive.Read(File.ReadAllBytes(installation.GetRequired(Ff7ResourceRole.BattleScenes).Path))[324];
        SceneFormation formation = scene with { EnemyRewards = scene.EnemyRewards.Select(enemy => enemy with { Items = available ? [new(14, 0xBF)] : [] }).ToArray() };
        var modifiers = Ff7PcExecutableData.Load(installation).NativeMateriaStatModifiers;
        Ff7BattleSystemMessages messages = Ff7BattleSystemMessages.Load(installation);
        using LgpArchive archive = LgpArchive.Open(installation.GetRequired(Ff7ResourceRole.BattleArchive).Path);
        using LgpArchive magic = LgpArchive.Open(installation.GetRequired(Ff7ResourceRole.MagicArchive).Path);
        Ff7BattleAnimationResources animations = new(archive, Ff7PcExecutableData.LoadBattlePlacement(installation), magic, Ff7PcExecutableData.LoadBattleJumpDeltas(installation), Ff7PcExecutableData.LoadBattleHitmarks(installation), Ff7PcExecutableData.LoadBattleActorModelResources(installation));
        Ff7BattleSession Start(Ff7BattleSnapshot? snapshot = null)
        {
            return new(formation, original.Progress with { Party = [0, 255, 255] }, kernel, modifiers, 1, requestFlags: 4, animations: animations, snapshot: snapshot, battleVisitors: [thief], systemMessages: messages);
        }
        Ff7BattleSnapshot initial = Start().Capture();
        Ff7BattleSession battle = Start(initial with { Actors = initial.Actors.Select(actor => actor with { Gauge = actor.Actor.Slot == 0 ? ushort.MaxValue : (ushort)0, AwaitingTurn = actor.Actor.Slot == 0 }).ToArray() });
        Ff7BattleCommandOption option = battle.PlayerMenuCommands(0).Single(choice => choice.Command == (mug ? Ff7BattleCommand.Mug : Ff7BattleCommand.Steal));
        Assert.True(battle.Submit(0, option.Command, option.Argument, 16));
        for (int tick = 0; tick < 3600 && battle.LastHit?.Source != 0; tick++)
        {
            battle.Advance();
        }
        Assert.True(battle.LastHit is { Source: 0, Target: 4 }, $"Last hit at tick {battle.Tick} was {battle.LastHit}.");
        Assert.True(available == battle.Actors.Single(actor => actor.Actor.Slot == 4).PlayerTheftConsumed, $"Theft did not match item availability at {battle.LastHit}.");
        Ff7BattleSnapshot saved = JsonSerializer.Deserialize<Ff7BattleSnapshot>(JsonSerializer.Serialize(battle.Capture()))!;
        Ff7BattleSession restored = Start(saved);
        Assert.Equal(available ? 1 : 0, restored.VisitorSuccessfulThefts);
        restored.Advance();
        byte[] settled = Ff7Scene.SettledVisitorPayload(ninth, source, restored, null);
        Ff9Session returned = Ff9Session.Restore(resources, settled, retainEffectGraphics: false);
        Assert.Equal(available ? 13 : 12, returned.Progress.StealCount);
        Assert.Equal(12, nine.Progress.StealCount);
        PartyMember member = returned.Progress.Party.Members[0];
        member.Abilities = returned.Catalog.Menus[member.MenuType].SelectMany(id => returned.Catalog.Commands[id].Abilities).ToArray();
        var thievery = returned.VisitorTechniques(member, false).Single(technique => returned.Catalog.Abilities[technique.SourceId].Program == 67);
        Assert.Equal(returned.Progress.StealCount * member.Dexterity / 2, thievery.Contact!.Power);
    }
}
