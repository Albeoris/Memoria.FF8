using static Memoria.FF8.App.Tests.NativeBattleOriginalModelAssertions;
using static Memoria.FF8.Tests.NativeBattleTypedFixture;
using System.Collections.Immutable;
using System.Text.Json;
using Memoria.FF8.Assets;
using Memoria.FF8.Assets.Remastered;
using Memoria.FF8.Resources;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.App.Tests;

internal sealed record NativeBattleHeroStackFixture(NativeBattleExecutionStack ExecutionStack, NativeBattleHeroCrtStackContract HeroCrtStackContract);

public sealed class NativeBattleHeroPresentationTests
{
    [Fact]
    public void Installed_helix_retires_its_original_self_target_contact()
    {
        string directory = TestResources.GameDirectory;
        string? profile = NativeExecutionStackSelection.ConfiguredPath;
        Assert.SkipUnless(profile is not null && NativeExecutionStackSelection.Read(profile)?.HeroCrtStack is not null, "Select a verified Hero execution profile.");
        using RemasteredGameDataSource source = ExpandedNativePresentationTests.OpenSelectedLooseBattleResources();
        ResourceService resources = new(source, "en");
        using GameAssets assets = new(directory, resources: resources);
        GameSession session = GameWorld.CreateColdProcess(assets);
        session.StartNewGame();
        using GameWorld world = new(session, directory, resources: resources, sharedAssets: assets);
        BattleSession battle = world.StartDiagnosticBattle(new(981, 1, 0x80, 0, 0)
        {
            BattleMusic = 5,
            PrimaryMusicChannel = -1,
            AtbMode = BattleAtbMode.Normal,
            Fixture = new([], [], true) { CombatParty = [0, 255, 255] }
        });
        BattleCombatant caster = Assert.Single(battle.Combatants, actor => actor.ModelId == 126 && !actor.IsPlayer);
        NativeBattleAiDefinition ai = caster.NativeAi!;
        int slot = Enumerable.Range(0, 16).Single(index => ai.Abilities[ai.LevelBand * 16 + index] is { Command: 8, Id: 270, Sequence: 11 });
        BattleDiagnosticEnemyAbility ability = new(126, caster.SceneSlot!.Value, ai.LevelBand, slot, 8, 270, 11, 200);
        for (int tick = 0; tick < 1400 && !battle.CanSubmitDiagnosticEnemyAbility(caster.Id, ability); tick++)
        {
            battle.Tick();
        }
        Assert.True(battle.CanSubmitDiagnosticEnemyAbility(caster.Id, ability));
        int firstEvent = battle.Events.Count;
        battle.SubmitDiagnosticEnemyAbility(caster.Id, ability, 309);
        BattlePresentationProcess process = battle.Presentation!;
        long? token = null;
        for (int tick = 0; tick < 500; tick++)
        {
            battle.Tick();
            if (process.Graphics.OriginalEffect?.RequestedEffect == 309)
            {
                token ??= process.ActiveActionToken;
            }
            if (token is long selected && process.IsActionComplete(selected))
            {
                break;
            }
        }
        Assert.True(token is long completed && process.IsActionComplete(completed));
        Assert.Single(battle.Events.Skip(firstEvent), entry => entry.Kind == "EffectContact" && entry.ActorId == caster.Id && entry.TargetId == caster.Id);
    }

    private static bool Released(BattleSnapshot snapshot)
    {
        NativeBattleGraphicsState graphics = snapshot.ReadFixturePresentation().NativeGraphics!;
        return snapshot.ActiveAction is null && snapshot.QueuedActions.Length == 0 && snapshot.ReadFixturePresentation().NativeEffectMemory!.Active == 0 && !graphics.Descriptors.Queue.Any(index => graphics.Descriptors.Packets[index].Command == 104) && graphics.OriginalEffect is { ReturnedDescriptor: 0 } effect && effect.Pools.All(pool => pool.Slots.All(task => (task.Flags & 1) == 0));
    }

    private static int CountRgbChanges(byte[] first, byte[] second)
    {
        Assert.Equal(first.Length, second.Length);
        int changed = 0;
        for (int offset = 0; offset < first.Length; offset += 4)
        {
            if (!first.AsSpan(offset, 3).SequenceEqual(second.AsSpan(offset, 3)))
            {
                changed++;
            }
        }
        return changed;
    }
}
