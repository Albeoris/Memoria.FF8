using Memoria.FF8.Runtime;

namespace Memoria.FF8.App.Tests;

public sealed partial class NativeBattleComponentSourceTests
{
    [Fact]
    public void Installed_bridge_Renzokuken_completes_and_returns_to_original_resources()
    {
        CompleteOriginalRenzokuken(159, (13, 92));
    }

    [Fact]
    public void Installed_tower_Elvoret_Renzokuken_completes_after_original_allocation()
    {
        CompleteOriginalRenzokuken(161, (29, 91));
    }

    [Theory]
    [InlineData(10, 92, 159)]
    [InlineData(26, 92, 159)]
    [InlineData(27, 92, 159)]
    [InlineData(28, 92, 159)]
    [InlineData(284, 131, 161)]
    [InlineData(289, 131, 161)]
    [InlineData(333, 131, 161)]
    [InlineData(353, 131, 161)]
    [InlineData(425, 131, 161)]
    [InlineData(440, 131, 161)]
    [InlineData(460, 131, 161)]
    [InlineData(791, 131, 161)]
    [InlineData(798, 131, 161)]
    [InlineData(806, 131, 161)]
    [InlineData(981, 126, 340)]
    public void Installed_special_Renzokuken_completes_in_each_other_original_formation(int formation, int targetModel, ushort effect)
    {
        CompleteOriginalRenzokuken(effect, (formation, targetModel));
    }

    [Theory]
    [InlineData(159)]
    [InlineData(161)]
    [InlineData(334)]
    [InlineData(335)]
    [InlineData(336)]
    [InlineData(337)]
    [InlineData(339)]
    [InlineData(340)]
    [InlineData(341)]
    [InlineData(342)]
    [InlineData(343)]
    public void Installed_special_Renzokuken_completes_and_returns_to_original_resources(ushort effect)
    {
        CompleteOriginalRenzokuken(effect);
    }

    private static void CompleteOriginalRenzokuken(ushort effect, (int Formation, int TargetModel)? encounter = null)
    {
        string directory = TestResources.GameDirectory;
        GameSession session = GameWorld.CreateColdProcess(directory);
        session.StartNewGame();
        using GameWorld world = new(session, directory);
        if (encounter?.Formation is 508 or 511)
        {
            PrepareFinaleRenzokukenParty(session);
        }
        BattleSession battle = PrepareOriginalEffect141Component(world, CreateComponentRequest(effect), encounter);
        BattlePresentationProcess process = Assert.IsType<BattlePresentationProcess>(battle.Presentation);
        BattleCombatant caster = Assert.Single(battle.Combatants, actor => actor.IsPlayer && actor.NativeActorIndex == 0);
        BattleNativeRenzokukenState invocation = Assert.IsType<BattleNativeRenzokukenState>(battle.GetNativeRenzokuken(caster.Id));
        BattleModelOwner casterOwner = battle.ReadPresentationModelOwner(caster.Id);
        Assert.Equal(effect, invocation.MagicId);
        string targetId = battle.CaptureForContinuation().NativeTimedAction!.Command.TargetId;
        BattleModelOwner targetOwner = battle.ReadPresentationModelOwner(targetId);
        int initialEvent = battle.Events.Count;
        long token = Assert.IsType<long>(process.ActiveActionToken);
        int expectedContacts = battle.ReadDefinition().NativeRenzokukenResources.Single(resource => resource.MagicId == effect).Timeline.InputThresholds.Length;
        List<int> contacts = [];
        int completions = 0;
        bool actorBound = false;
        bool targetBound = false;
        for (int callback = 0; callback < 3600 && (process.ActiveActionToken is not null || battle.GetNativeRenzokuken(caster.Id) is not null || battle.ActiveAction is not null); callback++)
        {
            if (battle.NativeRenzokukenTriggerWindowOpen)
            {
                Assert.True(battle.TriggerNativeRenzokuken());
            }
            battle.AdvanceNativeGraphicsPresentation(BattlePresentationTiming.ElapsedForCallbacks(1));
            actorBound |= process.Graphics.ActorModels.Get(casterOwner).ResourceMagicId == effect;
            targetBound |= process.Graphics.ActorModels.Get(targetOwner).ResourceRenzokukenTargetBank is not null;
            if (process.LastFrameServices is { } services)
            {
                foreach (NativeBattlePresentationReceipt receipt in services.ReadOrderedReceipts())
                {
                    if (receipt is NativeBattlePresentationContactReceived { Renzokuken: { } hit } contact && hit.Token == token)
                    {
                        Assert.Equal(casterOwner, hit.Owner.Actor);
                        Assert.Equal(targetOwner, contact.Packet.Primary.Recipient);
                        contacts.Add(hit.Index);
                    }
                    if (receipt is NativeBattlePresentationCompletionRequested { Callback: 0x47DE70 } completion && completion.Owner == casterOwner)
                    {
                        completions++;
                    }
                }
            }
        }
        Assert.True(actorBound);
        Assert.True(targetBound);
        Assert.Equal(Enumerable.Range(1, expectedContacts), contacts);
        Assert.Equal(1, completions);
        Assert.Single(battle.Events.Skip(initialEvent), entry => entry.Kind == "ActionComplete" && entry.ActorId == caster.Id);
        Assert.Equal(expectedContacts, battle.Events.Skip(initialEvent).Count(entry => entry.Kind == "Damage" && entry.ActorId == caster.Id && entry.TargetId == targetId));
        Assert.True(process.IsActionComplete(token));
        Assert.Null(process.ActiveActionToken);
        Assert.Null(battle.ActiveAction);
        Assert.Null(battle.GetNativeRenzokuken(caster.Id));
        Assert.Null(process.TriggerWidget);
        AssertOriginalResource(casterOwner);
        AssertOriginalResource(targetOwner);
        long completedCallback = process.Graphics.Callback;
        battle.AdvanceNativeGraphicsPresentation(BattlePresentationTiming.ElapsedForCallbacks(1));
        Assert.True(process.Graphics.Callback > completedCallback);
        AssertOriginalResource(casterOwner);
        AssertOriginalResource(targetOwner);

        void AssertOriginalResource(BattleModelOwner owner)
        {
            NativeBattleGraphicsModel model = process.Graphics.ActorModels.Get(owner);
            Assert.Null(model.ResourceMagicId);
            Assert.Null(model.ResourceRenzokukenTargetBank);
            Assert.Null(model.ActiveStagedResourceRow100);
            Assert.Equal(model.OriginalResourceRow104, model.ActiveResourceRow100);
        }
    }
}
