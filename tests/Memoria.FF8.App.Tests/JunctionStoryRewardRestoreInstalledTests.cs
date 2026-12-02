using System.Numerics;
using System.Text.Json;
using Memoria.FF8.Assets;
using Memoria.FF8.Events;
using Memoria.FF8.Mods;
using Memoria.FF8.Platform;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.App.Tests;

public sealed class JunctionStoryRewardRestoreInstalledTests
{
    private sealed record RewardFixture(string Archive, string Catalog, string BeforeReward, string ProgramSha256);

    [Fact]
    public void SelectedHotelGrantsZellRewardOnceAcrossAColdRestoreAndReentry()
    {
        const int hotel = 108;
        const int street = 125;
        const int magazine = 186;
        const int zellCard = 105;
        const int claimAddress = 660;
        const int claimMask = 0x40;

        string? game = Environment.GetEnvironmentVariable("MEMORIA_FF8_GAME_DIR");
        string? fixtureCatalog = Environment.GetEnvironmentVariable("MEMORIA_FF8_TEST_FIXTURE_CATALOG");
        Assert.SkipUnless(Directory.Exists(game) && File.Exists(fixtureCatalog), "Configure the optional fixture catalog and installed Classic game.");
        Dictionary<string, string> fixtures = JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(fixtureCatalog!))!;
        Assert.SkipUnless(fixtures.TryGetValue("junction-hotel-reward-restore", out string? configured), "Configure the optional hotel continuation fixture.");
        string fixturePath = Path.GetFullPath(configured!, Path.GetDirectoryName(Path.GetFullPath(fixtureCatalog!))!);
        string directory = Path.GetDirectoryName(fixturePath)!;
        RewardFixture fixture = JsonSerializer.Deserialize<RewardFixture>(File.ReadAllText(fixturePath)) ?? throw new InvalidDataException("A hotel fixture requires its archive, catalog, continuation and selected script identity.");
        string temporary = Directory.CreateTempSubdirectory("ff8-junction-reward-").FullName;
        try
        {
            string mods = Path.Combine(temporary, "Mods");
            string junction = Path.Combine(mods, "Junction");
            Directory.CreateDirectory(junction);
            string archive = Path.Combine(junction, "selected.iroj");
            File.Copy(Path.GetFullPath(fixture.Archive, directory), archive);
            File.WriteAllText(archive + ".ini", "enabled = 1\noption.Difficulty = 2\n");
            using GameResourceHost host = new(game!, applicationBaseDirectory: temporary, watch: false, modLocations: new ModDirectories(mods, [], mods, mods), compatibilityCatalogDirectory: Path.GetFullPath(fixture.Catalog, directory));
            using GameAssets assets = new(game!, resources: host.Resources, modelOverrides: host);
            Assert.Equal(fixture.ProgramSha256, assets.ReadFieldProgramHash(hotel), ignoreCase: true);

            GameSession session = new(Load(Path.GetFullPath(fixture.BeforeReward, directory)));
            Assert.Equal(hotel, session.State.FieldId);
            Assert.Equal(0x40, session.State.EventMemory.Read(659, 1).RequireExact() & 0x40);
            Assert.Equal(0x04, session.State.EventMemory.Read(665, 1).RequireExact() & 0x04);
            Assert.Equal(0, session.State.EventMemory.Read(claimAddress, 1).RequireExact() & claimMask);
            Assert.Contains((byte)1, session.State.CharacterVitals!.CombatParty);
            int itemsBefore = Stock(session.State, magazine);
            List<ScriptCommand> awards = [];
            string saved = Path.Combine(temporary, "claimed.ff8game");
            using (GameWorld active = CreateWorld(session))
            {
                Assert.True(active.EnsureField());
                active.Events.CommandExecuted += RecordAward;
                AutoPlayTarget trigger = active.DiscoverAutoPlayTargets().First(target => target.CoverageId == "108:line:16");
                AutoPlayWalkResult walk = active.WalkAutoPlayApproach(trigger, () => { });
                if (walk.Arrived && !walk.ContactTriggered)
                {
                    active.WalkAutoPlayContact(trigger, () => { });
                }
                for (int callback = 0; callback < 600 && (session.State.EventMemory.Read(claimAddress, 1).RequireExact() & claimMask) == 0; callback++)
                {
                    Advance(active);
                }
                Assert.False(active.Events.LastFault is not null, active.Events.LastFault?.Message);
                Assert.Equal(claimMask, session.State.EventMemory.Read(claimAddress, 1).RequireExact() & claimMask);
                Assert.Equal(itemsBefore + 1, Stock(session.State, magazine));
                Assert.Equal(1, session.State.CardInventory!.AvailableCount(zellCard));
                Assert.Collection(awards,
                    item =>
                    {
                        Assert.Equal("ADDITEM", item.Name);
                        Assert.Equal([1, magazine], item.Arguments);
                    },
                    card =>
                    {
                        Assert.Equal("GETCARD", card.Name);
                        Assert.Equal([zellCard], card.Arguments);
                    });
                active.WriteGameplaySave(saved);
            }

            GameSession fork = new(Load(saved));
            using GameWorld restored = CreateWorld(fork);
            Assert.True(restored.EnsureField());
            Assert.Equal(claimMask, fork.State.EventMemory.Read(claimAddress, 1).RequireExact() & claimMask);
            restored.Events.CommandExecuted += RecordAward;
            WalkGateway(restored, fork, street);
            WalkGateway(restored, fork, hotel);
            for (int callback = 0; callback < 120; callback++)
            {
                Advance(restored);
            }
            Assert.Equal(hotel, fork.State.FieldId);
            Assert.DoesNotContain(restored.DiscoverAutoPlayTargets(), target => target.CoverageId is "108:line:16" or "108:line:17");
            Assert.Equal(claimMask, fork.State.EventMemory.Read(claimAddress, 1).RequireExact() & claimMask);
            Assert.Equal(itemsBefore + 1, Stock(fork.State, magazine));
            Assert.Equal(1, fork.State.CardInventory!.AvailableCount(zellCard));
            Assert.Equal(2, awards.Count);

            GameState Load(string source) => GameplaySaveSessionLoader.Load(source, game!, assets, host.Resources, host, prepareCharacterDefinitions: value => GameplaySaveGuardianForceDefinitions.Select(value, host));

            GameWorld CreateWorld(GameSession owner) => new(owner, game!, resources: host.Resources, sharedAssets: assets, modelOverrides: host, validateWorldPresentation: false);

            void RecordAward(ScriptCommand command)
            {
                if (command.FieldId == hotel && command.Name is "ADDITEM" or "GETCARD")
                {
                    awards.Add(command);
                }
            }
        }
        finally
        {
            Directory.Delete(temporary, recursive: true);
        }
    }

    private static void WalkGateway(GameWorld active, GameSession session, int destination)
    {
        int source = session.State.FieldId;
        for (int variant = 0; variant < 18 && session.State.FieldId == source; variant++)
        {
            for (int callback = 0; callback < 300 && active.NextTrigger.Kind != PlayerTriggerKind.Playable; callback++)
            {
                Advance(active);
            }
            AutoPlayTarget[] targets = active.DiscoverAutoPlayTargets().Where(target => target.Kind == AutoPlayTargetKind.Gateway && target.DestinationField == destination).ToArray();
            Assert.NotEmpty(targets);
            AutoPlayTarget target = targets[variant % targets.Length];
            AutoPlayWalkResult approach = active.WalkAutoPlayApproach(target, () => { });
            if (approach.Arrived && session.State.FieldId == source && !approach.ContactTriggered)
            {
                active.WalkAutoPlayContact(target, () => { });
                if (session.State.FieldId == source)
                {
                    Vector2 heading = new(target.X - (target.ApproachX ?? target.X), target.Y - (target.ApproachY ?? target.Y));
                    if (heading.LengthSquared() > 0)
                    {
                        Vector2 axes = active.Events.AutoPlayMovementAxes(Vector2.Normalize(heading));
                        active.Apply(new(PlayerActionKind.Move, Horizontal: axes.X, Vertical: axes.Y, Frames: 6));
                    }
                }
            }
            Advance(active);
        }
        Assert.Equal(destination, session.State.FieldId);
    }

    private static void Advance(GameWorld world)
    {
        if (world.Events.CurrentDialogue is { FirstChoice: null, CanConfirm: true, IsNamePrompt: false } dialogue && world.Events.CanReceiveDialogueInput(dialogue))
        {
            PlayerActionResult result = world.Apply(new(PlayerActionKind.Confirm));
            Assert.True(result.Accepted, result.Detail);
        }
        else
        {
            world.AdvanceAutoPlayInputFrame();
        }
    }

    private static int Stock(GameState state, int item) => state.Economy!.Items.Where(stock => stock.ItemId == item).Sum(stock => stock.Count);
}
