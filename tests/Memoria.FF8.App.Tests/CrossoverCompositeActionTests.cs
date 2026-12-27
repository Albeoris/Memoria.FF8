using System.Collections.Immutable;
using System.Reflection;
using System.Text.Json;
using Memoria.FF7.Formats;
using Memoria.FF7.Resources;
using Memoria.FF7.Runtime;
using Memoria.FF8.Assets;
using Memoria.FF8.Rendering;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.App.Tests;

public sealed class CrossoverCompositeActionTests(ITestOutputHelper output)
{
    [Theory]
    [InlineData("Meteor", (byte)0, (byte)0, 10)]
    [InlineData("Blood Pain", (byte)9, (byte)4, 6)]
    [InlineData("Tonberry", (byte)0, (byte)0, 1)]
    public void Original_composite_action_settles_every_occurrence_releases_resources_and_allows_following_Fire(string name, byte character, byte crisis, int expectedContacts)
    {
        using Fixture fixture = new(name, character, crisis);
        Result result = fixture.Execute(queuedRoundTrip: true);
        Assert.Equal(expectedContacts, result.Contacts.Length);
        if (expectedContacts > 1)
        {
            Assert.Contains(result.Contacts.GroupBy(contact => contact.HitDescription.PreparedContact!.Invocation.TargetSlot), contacts => contacts.Count() > 1);
        }
        if (name == "Blood Pain")
        {
            Assert.All(result.Contacts, contact => Assert.Equal(4, contact.HitDescription.PreparedContact!.Invocation.TargetSlot));
        }
        fixture.FollowWithFire();
        output.WriteLine($"{name}: {result.Contacts.Length} individually settled native occurrences, {result.VisualCallbacks} visual callbacks, queued JSON continuation and following Fire completed.");
    }

    [Theory]
    [InlineData("Meteor", (byte)0, (byte)0)]
    [InlineData("Blood Pain", (byte)9, (byte)4)]
    [InlineData("Tonberry", (byte)0, (byte)0)]
    public void Original_composite_target_draws_receipts_and_final_random_state_repeat_from_the_same_queued_boundary(string name, byte character, byte crisis)
    {
        using Fixture first = new(name, character, crisis);
        Result original = first.Execute();
        using Fixture second = new(name, character, crisis);
        Result restored = second.Execute(queuedRoundTrip: true);
        Assert.Equal(JsonSerializer.Serialize(original.Contacts), JsonSerializer.Serialize(restored.Contacts));
        Assert.Equal(original.Random, restored.Random);
        Assert.Equal(original.Actors, restored.Actors);
    }

    [Theory]
    [InlineData("Meteor", (byte)0, (byte)0)]
    [InlineData("Blood Pain", (byte)9, (byte)4)]
    [InlineData("Tonberry", (byte)0, (byte)0)]
    public void Dead_target_is_unavailable_and_refusal_does_not_mutate_queue_stock_or_random_owners(string name, byte character, byte crisis)
    {
        using Fixture fixture = new(name, character, crisis, deadTarget: 4);
        fixture.AssertRejected(1 << 4);
        Result result = fixture.Execute();
        Assert.DoesNotContain(result.Contacts, contact => contact.HitDescription.PreparedContact!.Invocation.TargetSlot == 4);
    }

    [Fact]
    public void Original_selected_repeated_action_rejects_a_group_without_mutating_the_queued_boundary()
    {
        using Fixture fixture = new("Blood Pain", 9, 4);
        fixture.AssertSelectedGroupRejected();
    }

    [Theory]
    [InlineData("Meteor", (byte)0, (byte)0)]
    [InlineData("Blood Pain", (byte)9, (byte)4)]
    [InlineData("Tonberry", (byte)0, (byte)0)]
    public void Original_source_catalog_requires_stock_owned_limit_selection_or_a_living_assigned_guardian(string name, byte character, byte crisis)
    {
        using Fixture fixture = new(name, character, crisis);
        fixture.AssertSourceAvailability();
    }

    internal sealed record Result(ImmutableArray<Ff7BattleGuestCompositeContact> Contacts, string Random, string Actors, int VisualCallbacks);

    internal sealed class Fixture : IDisposable
    {
        private readonly GameAssets game;
        private readonly BattleAssets assets;
        private readonly Ff7Session original;
        private readonly LgpArchive archive;
        private readonly LgpArchive magic;
        private readonly SceneFormation formation;
        private readonly ushort requestFlags;
        private readonly IReadOnlyList<KernelSection> kernel;
        private readonly Ff7PcExecutableData executable;
        private readonly Ff7BattleAnimationResources animations;
        private readonly Ff7Progress progress;
        private readonly NativeCharacterVitals origin;
        private readonly CrossoverFf8BattleKit kit;
        private GameplaySaveLimitProgress learned;
        private readonly CrossoverBattleRoster roster;
        private readonly CrossoverGuestAbility ability;
        private readonly BattleNativeAction action;
        private readonly BattleNativeAction fire;
        private readonly Ff7BattleRenderer renderer;
        private readonly int row;
        private readonly byte crisis;
        private readonly bool separateLinkedRig;
        private readonly bool nativeProcess;
        private readonly bool inclusiveLowHitPointThreshold;
        private readonly GameplayPreferences? preferences;
        private readonly CrossoverArenaSurfaceCapture? arenaCapture;
        private readonly NativePocketStationState? pocket;
        private readonly bool guardianOncePerBattle;
        private readonly int phoenixPinions;
        private Ff7BattleSession host;
        private CrossoverGunbladeHostAttack attack = null!;
        private CrossoverGuestHostActions provider = null!;

        public int SourceMaximumHp => kit.MaximumHitPoints;
        public int NativeHitCount => action.HitCount;
        public byte NativeTargetFlags => action.TargetFlags!.Value;

        private readonly CrossoverAngelWingRules? angelWingRules;

        public Fixture(string name, byte character, byte crisis, int? deadTarget = null, CrossoverArenaSurfaceCapture? arenaCapture = null, bool soloGuestParty = false, bool damagedAllies = false, int? sourceHP = null, bool nativeProcess = false, bool allFinishers = false, GameplayPreferences? preferences = null, AngelWingPolicy? angelWingTactics = null, string? weightedAngelWingSpell = null, IReadOnlyList<string>? additionalStockedSpells = null, bool guardianBoost = false, bool acquiredGuardianForSupport = false, bool inclusiveLowHitPointThreshold = false, int formationId = 300, ushort requestFlags = 4, GuardianDefinition? guardianDefinition = null, ushort? guardianHp = null, int? fragileEnemySlot = null, uint fragileEnemyHp = 1, NativePocketStationState? pocket = null, bool guardianOncePerBattle = false, Func<Ff7BattleGuestVitalsBinding, Ff7BattleGuestVitalsBinding>? configureGuest = null, int phoenixPinions = 0)
        {
            string? ff8 = Environment.GetEnvironmentVariable("MEMORIA_FF8_GAME_DIR");
            string? ff7 = Environment.GetEnvironmentVariable("MEMORIA_FF7_GAME_DIR");
            Assert.SkipUnless(!string.IsNullOrWhiteSpace(ff8) && !string.IsNullOrWhiteSpace(ff7), "Select both original game installations.");
            this.crisis = crisis;
            this.nativeProcess = nativeProcess;
            this.inclusiveLowHitPointThreshold = inclusiveLowHitPointThreshold;
            this.preferences = preferences;
            this.arenaCapture = arenaCapture;
            this.pocket = pocket;
            this.guardianOncePerBattle = guardianOncePerBattle;
            this.phoenixPinions = phoenixPinions;
            game = new(ff8!);
            assets = new(ff8!);
            if (character >= 6)
            {
                BattleNativeAction source = Assert.Single(assets.NativeActions, item => item.Name == name && item.CharacterId is >= 6 and <= 10 && NativeBattleLimitRules.GuestActionId(item.CharacterId.Value) == item.ActionId);
                Assert.Equal(character, source.CharacterId);
                character = checked((byte)source.CharacterId!.Value);
            }
            origin = game.ReadNewGameCharacterVitals().DeepCopy();
            if (character >= 6)
            {
                origin = origin.WithExtendedRoster(true);
            }
            row = CrossoverGuestRecord.FindOriginalRow(origin, character);
            int magicCommand = origin.MenuDefinitions.CommandAbilityCommands.IndexOf((byte)2) + 20;
            ushort sourceHitPoints = checked((ushort)(sourceHP ?? 9000));
            origin.Records[row] = origin.Records[row] with { BonusSources = null, HitPointBonus = 9999, HitPoints = new(sourceHitPoints, sourceHitPoints), Status = 0, Junction = origin.Records[row].Junction with { Commands = (uint)magicCommand } };
            origin = origin with { MagicSystem = origin.MagicSystem with { SharedMagicStock = true } };
            fire = Assert.Single(assets.NativeActions, item => item.Command == 2 && item.Name == "Fire");
            origin = origin.ChangeMagicStock(row, fire.ActionId, 4, MagicOperationReason.ScriptReward, out _);
            foreach (string additionalStockedSpell in additionalStockedSpells ?? [])
            {
                ushort additional = Assert.Single(assets.NativeActions, item => item.Command == 2 && item.Name == additionalStockedSpell).ActionId;
                origin = origin.ChangeMagicStock(row, additional, 4, MagicOperationReason.ScriptReward, out _);
            }
            BattleNativeAction? spell = assets.NativeActions.SingleOrDefault(item => item.Command == 2 && item.Name == name);
            if (spell is not null)
            {
                origin = origin.ChangeMagicStock(row, spell.ActionId, 4, MagicOperationReason.ScriptReward, out _);
            }
            BattleActionDefinition? guardian = assets.ActionDefinitions.SingleOrDefault(item => item.Ability == BattleAbility.GuardianForce && (item.DisplayName ?? item.Name) == name);
            if (guardianDefinition is not null)
            {
                int id = guardianDefinition.NativeId ?? 16;
                origin = origin.WithGuardianRoster([guardianDefinition]).AcquireGuardianForce(id).RefreshGuardianForces();
                NativeGuardianForceVital extra = origin.GuardianForces[id];
                origin.GuardianForces[id] = extra with { HitPoints = guardianHp ?? origin.Definitions.GuardianForceMaximum(id, extra) };
                origin = origin.ToggleGuardianForceJunction(row, id);
                int guardianCommand = origin.MenuDefinitions.CommandAbilityCommands.IndexOf((byte)3) + 20;
                int itemCommand = phoenixPinions > 0 ? origin.MenuDefinitions.CommandAbilityCommands.IndexOf((byte)4) + 20 : 0;
                origin.Records[row] = origin.Records[row] with { Junction = origin.Records[row].Junction with { Commands = (uint)(magicCommand | guardianCommand << 8 | itemCommand << 16) } };
            }
            else if (guardian is not null)
            {
                int guardianCommand = origin.MenuDefinitions.CommandAbilityCommands.IndexOf((byte)3) + 20;
                origin.Records[row] = origin.Records[row] with { Junction = origin.Records[row].Junction with { Commands = (uint)(magicCommand | guardianCommand << 8), GuardianForces = checked((ushort)(1 << guardian.Id)) } };
                NativeGuardianForceVital acquired = origin.GuardianForces[guardian.Id] with { Flags = (byte)(origin.GuardianForces[guardian.Id].Flags | 1) };
                int boost = Assert.Single(Enumerable.Range(19, 9), index => (origin.Definitions.GuardianForceModifiers[index - 19].Flags & 1) != 0);
                acquired = acquired with { LearnedBank = acquired.LearnedBank with { High = guardianBoost ? acquired.LearnedBank.High | (1UL << boost) : acquired.LearnedBank.High & ~(1UL << boost) } };
                origin.GuardianForces[guardian.Id] = acquired with { HitPoints = origin.Definitions.GuardianForceMaximum(guardian.Id, acquired) };
            }
            if (acquiredGuardianForSupport)
            {
                NativeGuardianForceVital acquired = origin.GuardianForces[0];
                origin.GuardianForces[0] = acquired with { Flags = (byte)(acquired.Flags | 1) };
            }
            if (allFinishers)
            {
                byte weapon = checked((byte)assets.WeaponDefinitions.Where(item => item.CharacterId == character).OrderByDescending(item => item.Tier).First().Id);
                origin.Records[row] = origin.Records[row] with { Weapon = weapon };
            }
            kit = CrossoverFf8BattleKit.Read(origin, assets, character);
            if (weightedAngelWingSpell is not null)
            {
                ushort spellId = Assert.Single(assets.NativeActions, item => item.Command == 2 && item.Name == weightedAngelWingSpell).ActionId;
                angelWingRules = new(null, new([new(kit.Weapon, [new(checked((byte)spellId), 256)])]));
            }
            else if (angelWingTactics is not null)
            {
                angelWingRules = new(angelWingTactics, null);
            }
            separateLinkedRig = assets.ReadNativeGraphicsResource(new() { IsPlayer = true, ModelId = kit.CharacterId, WeaponId = kit.Weapon }).LinkedPoseSource is not null;
            learned = GameplaySaveLimitProgress.Capture(game.ReadNewGameLimitProgress()) with { BlueMagicFlags = ushort.MaxValue, DuelFlags = ushort.MaxValue, AngeloFlags = 255 };
            ability = Assert.Single(CrossoverGuestAbilityCatalog.Read(assets, origin, kit, learned, crisis, pocket: pocket), item => item.Name == name);
            action = nativeProcess ? fire : Assert.IsType<BattleNativeAction>(ability.NativeAction);
            Ff7Installation installation = Ff7Installation.Discover(ff7!);
            original = Ff7Session.NewGame(installation);
            archive = LgpArchive.Open(installation.GetRequired(Ff7ResourceRole.BattleArchive).Path);
            magic = LgpArchive.Open(installation.GetRequired(Ff7ResourceRole.MagicArchive).Path);
            formation = SceneArchive.Read(File.ReadAllBytes(installation.GetRequired(Ff7ResourceRole.BattleScenes).Path)).Single(item => item.FormationId == formationId);
            this.requestFlags = requestFlags;
            executable = Ff7PcExecutableData.Load(installation);
            kernel = KernelArchive.Read(File.ReadAllBytes(installation.GetRequired(Ff7ResourceRole.Kernel).Path));
            animations = new(archive, Ff7PcExecutableData.LoadBattlePlacement(installation), magic, Ff7PcExecutableData.LoadBattleJumpDeltas(installation), Ff7PcExecutableData.LoadBattleHitmarks(installation), Ff7PcExecutableData.LoadBattleActorModelResources(installation));
            progress = original.Progress with { Party = soloGuestParty ? [0, 255, 255] : [0, 1, 255] };
            host = Create();
            roster = CrossoverBattleRoster.Create(Guid.Parse("4024f7ec-2c66-4ecf-8d4c-38ed9513e82b"), host.Capture(), [new(0, 0, character)], []);
            Ff7BattleGuestProjection projection = CrossoverGuestHostActions.Projection(kit);
            Ff7BattleGuestVitalsBinding binding = new(roster.EncounterId, new('A', 64), 0, 0, character, row, kit.HitPoints, (ushort)kit.MaximumHitPoints, projection.Level, projection.Luck, projection.Defense, projection.MagicDefense);
            host.BindGuestVitals(configureGuest?.Invoke(binding) ?? binding);
            Ff7BattleSnapshot fixture = host.Capture();
            fixture = fixture with
            {
                Actors = fixture.Actors.Select(actor => actor.Actor.Slot == 0 ? actor with { Gauge = ushort.MaxValue, AwaitingTurn = true } : actor with
                {
                    Gauge = 0,
                    AwaitingTurn = false,
                    Actor = actor.Actor with { HitPoints = actor.Actor.Slot == deadTarget ? 0u : actor.Actor.Slot == fragileEnemySlot ? fragileEnemyHp : damagedAllies && actor.Actor.Slot < 3 ? 30000u : 60000u, MaxHitPoints = 60000u, Statuses = actor.Actor.Slot == deadTarget ? 1u : 0x400u },
                    Timers = Ff7NativeBattleStatusClock.Apply(actor.Timers, actor.Actor.Statuses, actor.Actor.Slot == deadTarget ? 1u : 0x400u)
                }).ToArray()
            };
            host = Create(fixture);
            renderer = new(archive, formation.LocationId);
            Bind();
            Assert.Equal(separateLinkedRig, provider.Visual!.Model.LinkedTransform is not null);
            Ready();
        }

        public void AssertRejected(ushort targets)
        {
            Ff7BattleCommandOption option = Option();
            Assert.Equal(0, option.ValidTargets & targets);
            Assert.NotNull(host.GuestAbilityTargetUnsupportedReason(0, Ff7BattleCommand.Magic, ability.Key, 4));
            string before = JsonSerializer.Serialize(host.Capture());
            string stock = JsonSerializer.Serialize(provider.Capture());
            Assert.False(host.Submit(0, Ff7BattleCommand.Magic, ability.Key, targets));
            Assert.Equal(before, JsonSerializer.Serialize(host.Capture()));
            Assert.Equal(stock, JsonSerializer.Serialize(provider.Capture()));
            Assert.Null(provider.Invocation);
        }

        public void AssertSelectedGroupRejected()
        {
            Ff7BattleCommandOption option = Option();
            Assert.True(option.SelectSingle);
            Assert.Equal(0, option.GroupUses);
            string before = JsonSerializer.Serialize(host.Capture());
            string source = JsonSerializer.Serialize(provider.Capture());
            Assert.False(host.Submit(0, Ff7BattleCommand.Magic, ability.Key, 0x30));
            Assert.Equal(before, JsonSerializer.Serialize(host.Capture()));
            Assert.Equal(source, JsonSerializer.Serialize(provider.Capture()));
        }

        public void AssertSourceAvailability()
        {
            NativeCharacterVitals unavailable = origin.DeepCopy();
            GameplaySaveLimitProgress progress = learned;
            byte selectedCrisis = crisis;
            if (action.Command == 2)
            {
                unavailable = unavailable.ChangeMagicStock(row, action.ActionId, -4, MagicOperationReason.ScriptReward, out _);
            }
            else if (action.Command == 15)
            {
                progress = learned with { BlueMagicFlags = (ushort)(learned.BlueMagicFlags & ~(1 << action.ActionId)) };
            }
            else if (action.Command == 254)
            {
                int guardian = Assert.Single(unavailable.Records[row].Junction.GuardianForceAssignments);
                unavailable.GuardianForces[guardian] = unavailable.GuardianForces[guardian] with { HitPoints = 0 };
            }
            else
            {
                Assert.Equal(NativeBattleLimitRules.GuestActionId(kit.CharacterId), action.ActionId);
                selectedCrisis = 0;
            }
            CrossoverFf8BattleKit current = CrossoverFf8BattleKit.Read(unavailable, assets, kit.CharacterId);
            IReadOnlyList<CrossoverGuestAbility> choices = CrossoverGuestAbilityCatalog.Read(assets, unavailable, current, progress, selectedCrisis);
            if (action.Command == 254)
            {
                CrossoverGuestAbility knockedOut = Assert.Single(choices, choice => choice.Key == ability.Key);
                Assert.Equal(0, knockedOut.Stock);
                Assert.Equal("This Guardian Force is knocked out.", knockedOut.RuleUnsupportedReason);
            }
            else
            {
                Assert.DoesNotContain(choices, choice => choice.Key == ability.Key);
            }
            CrossoverGuestAbility available = Assert.Single(CrossoverGuestAbilityCatalog.Read(assets, origin, kit, learned, crisis), choice => choice.Key == ability.Key);
            Assert.Null(available.RuleUnsupportedReason);
        }

        public Result Execute(bool queuedRoundTrip = false, Action<Ff7BattleRenderer, Ff7BattleSession, CrossoverGuestHostActions>? observe = null, int? targetSlot = null)
        {
            Ff7BattleCommandOption option = Option();
            Assert.True(option.UnsupportedReason is null, option.UnsupportedReason);
            ushort targets = (ushort)((option.CandidateTargets ?? option.ValidTargets) & (option.DefaultsToEnemies ? 0x3F0 : 7));
            if (targetSlot is int selected)
            {
                ushort selectedMask = checked((ushort)(1 << selected));
                Assert.NotEqual(0, (option.CandidateTargets ?? option.ValidTargets) & selectedMask);
                targets = option.SelectSingle && option.GroupUses == 0 ? selectedMask : (ushort)((option.CandidateTargets ?? option.ValidTargets) & (selected < 3 ? 7 : 0x3F0));
            }
            if (option.SelectSingle && option.GroupUses == 0)
            {
                targets = (ushort)(targets & -targets);
            }
            Assert.NotEqual((ushort)0, targets);
            int targetsPerHit = (action.TargetFlags.GetValueOrDefault() & 2) == 0 ? System.Numerics.BitOperations.PopCount((uint)targets) : 1;
            int expectedContacts = checked(action.HitCount * targetsPerHit);
            string stock = JsonSerializer.Serialize(provider.WorkingStock);
            Assert.True(host.Submit(0, Ff7BattleCommand.Magic, ability.Key, targets));
            if (ability.Command == 254)
            {
                Assert.Equal(targets, provider.Capture().GuardianCharge!.Targets);
                Assert.Empty(host.Capture().Queue.Ready.OfType<Ff7BattleQueuedCommand>());
            }
            else
            {
                Assert.Equal(targets, Assert.Single(host.Capture().Queue.Ready.OfType<Ff7BattleQueuedCommand>()).TargetMask);
            }
            Assert.Equal(stock, JsonSerializer.Serialize(provider.WorkingStock));
            if (queuedRoundTrip)
            {
                Ff7BattleSnapshot saved = RoundTrip(host.Capture());
                CrossoverGunbladeHostSnapshot caster = RoundTrip(attack.Capture());
                CrossoverGuestHostActionsSnapshot savedProvider = RoundTrip(provider.Capture());
                host = Create(saved);
                Bind(caster, savedProvider);
            }
            ImmutableArray<Ff7BattleGuestCompositeContact> contacts = [];
            int settled = 0;
            int visualCallbacks = 0;
            bool began = false;
            NativeBattleEffectPresentation? effect = null;
            Dictionary<int, Ff7BattleActionVitals> projected = [];
            for (int tick = 0; tick < 10000; tick++)
            {
                host.Advance(waitForCommand: true);
                Assert.True(host.GuestAbilityFailure is null, host.GuestAbilityFailure?.Reason);
                observe?.Invoke(renderer, host, provider);
                began |= provider.Invocation is not null;
                if (host.Action?.GuestComposite is { } composite)
                {
                    if (contacts.IsEmpty)
                    {
                        contacts = composite.Contacts;
                        Assert.Equal(Enumerable.Range(0, contacts.Length), contacts.Select(contact => contact.Ordinal));
                        Assert.All(contacts, contact => Assert.Equal(0, contact.Phase));
                        Assert.Equal(Enumerable.Range(0, action.HitCount).SelectMany(hit => Enumerable.Repeat(hit, targetsPerHit)), contacts.Select(contact => contact.Hit));
                        foreach (Ff7BattleGuestCompositeContact contact in contacts)
                        {
                            Ff7BattleGuestPreparedContact receipt = Assert.IsType<Ff7BattleGuestPreparedContact>(contact.HitDescription.PreparedContact);
                            int target = receipt.Invocation.TargetSlot;
                            if (projected.TryGetValue(target, out Ff7BattleActionVitals previous))
                            {
                                Assert.Equal(previous with { OriginSavedStatuses = Ff7GuestBattleStatuses.ToOrigin(previous.Statuses, previous.OriginSavedStatuses) }, receipt.TargetBefore);
                            }
                            projected[target] = receipt.Receipt.Target;
                        }
                    }
                    Assert.InRange(composite.NextContact, settled, contacts.Length);
                }
                foreach (IGrouping<int, Ff7BattleGuestCompositeContact> sameTarget in host.PresentedGuestContacts.GroupBy(contact => contact.HitDescription.PreparedContact!.Invocation.TargetSlot))
                {
                    Ff7BattleGuestPreparedContact receipt = sameTarget.Last().HitDescription.PreparedContact!;
                    Ff7BattleAiActor actual = host.Actors.Single(actor => actor.Actor.Slot == sameTarget.Key).Actor;
                    Assert.Equal(receipt.Receipt.Target.Hp, actual.HitPoints);
                    Assert.Equal(receipt.Receipt.Target.Statuses, actual.Statuses);
                    if (receipt.Receipt.AddedOriginBattleStatuses != 0)
                    {
                        Assert.Equal(receipt.Receipt.AddedOriginBattleStatuses, host.GetOriginBattleStatuses(sameTarget.Key) & receipt.Receipt.AddedOriginBattleStatuses);
                    }
                }
                settled += host.PresentedGuestContacts.Length;
                if (provider.ActiveAbility is { } active)
                {
                    effect = active.Presentation.Effect ?? effect;
                    visualCallbacks += !active.Presentation.Draws.IsEmpty || active.Presentation.Ordering is { Packets.Count: > 0 } ? 1 : 0;
                }
                if (began && provider.Invocation is null && host.Action is null)
                {
                    break;
                }
            }
            Assert.True(began);
            Assert.False(contacts.IsEmpty);
            Assert.Equal(expectedContacts, contacts.Length);
            Assert.Equal(contacts.Length, settled);
            Assert.True(visualCallbacks > 0);
            Assert.Null(provider.Invocation);
            Assert.Null(host.Action);
            Assert.NotNull(effect);
            Assert.True(effect.Complete);
            Assert.Equal(action.MagicId, effect.Graphics.OriginalEffect!.RequestedEffect);
            Assert.Empty(effect.ArenaReplacements);
            Assert.Null(provider.EffectVisual);
            Assert.Equal((byte)1, provider.Visual!.Model.Sequence);
            Assert.Null(provider.Visual.Model.ResourceMagicId);
            Assert.Null(provider.Visual.Model.ActiveStagedResourceRow100);
            Assert.Equal(provider.Visual.Model.OriginalResourceRow104, provider.Visual.Model.ActiveResourceRow100);
            Assert.Equal(separateLinkedRig, provider.Visual.Model.LinkedTransform is not null);
            if (action.Command == 2)
            {
                Assert.Equal(3, provider.WorkingStock.GetMagicCount(row, action.ActionId));
                Assert.Single(provider.Capture().CommittedSpells!.Value);
            }
            else
            {
                Assert.Equal(stock, JsonSerializer.Serialize(provider.WorkingStock));
            }
            Assert.Equal(4, provider.WorkingStock.GetMagicCount(row, fire.ActionId));
            return new(contacts, JsonSerializer.Serialize(host.Capture().Random), JsonSerializer.Serialize(host.Actors.Select(actor => actor.Actor)), visualCallbacks);
        }

        public void FollowWithFire()
        {
            int stockBefore = provider.WorkingStock.GetMagicCount(row, fire.ActionId);
            Ready();
            Ff7BattleCommandOption option = Assert.Single(host.Commands(0), choice => choice.Command == Ff7BattleCommand.Magic && choice.Argument == fire.ActionId);
            Assert.Null(option.UnsupportedReason);
            int target = host.Actors.First(actor => actor.Actor.Slot >= 4 && (option.ValidTargets & 1 << actor.Actor.Slot) != 0).Actor.Slot;
            Assert.True(host.SubmitGuestMagicSequence(0, fire.ActionId, [(ushort)(1 << target)]));
            bool began = false;
            int contacts = 0;
            for (int tick = 0; tick < 4000; tick++)
            {
                host.Advance(waitForCommand: true);
                Assert.True(host.GuestAbilityFailure is null, host.GuestAbilityFailure?.Reason);
                began |= provider.Invocation is not null;
                if (host.Action?.GuestComposite is { } composite)
                {
                    Assert.Single(composite.Contacts);
                    contacts = Math.Max(contacts, composite.NextContact);
                }
                if (began && provider.Invocation is null && host.Action is null)
                {
                    break;
                }
            }
            Assert.True(began);
            Assert.Null(provider.Invocation);
            Assert.Null(host.Action);
            Assert.Equal(1, contacts);
            Assert.Equal(stockBefore - 1, provider.WorkingStock.GetMagicCount(row, fire.ActionId));
        }

        public void RestoreCapturedGuest(CrossoverGuestHostActionsSnapshot snapshot)
        {
            host = Create(RoundTrip(host.Capture()));
            Bind(RoundTrip(attack.Capture()), RoundTrip(snapshot));
        }

        public Ff7BattleSession ProcessHost => host;
        public CrossoverGuestHostActions ProcessProvider => provider;
        private byte? automaticSupportFlags;

        public void BindAutomaticSupport(byte flags, byte angelo)
        {
            automaticSupportFlags = flags;
            learned = learned with { AngeloFlags = angelo };
            provider.BindLimitProgress(learned);
            provider.BindLimitProcessOwners(255, flags);
            host.BindGuestAutomaticSupport(provider);
        }

        public void SetSupportClock(bool entry, ushort cooldown = 0, byte remainder = 89)
        {
            Ff7BattleSnapshot state = host.Capture() with { GuestAutomaticSupport = new(entry, cooldown, false), OriginStatusClockRemainder = remainder };
            typeof(Ff7BattleSession).GetField("state", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(host, state);
        }

        public void SelectBattleRandom(Func<Ff7BattleRng, bool> desired)
        {
            Ff7BattleRng random = (Ff7BattleRng)typeof(Ff7BattleSession).GetField("random", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(host)!;
            Ff7BattleRngState original = random.Capture();
            Ff7BattleRngState selected = Enumerable.Range(0, 256).Select(seed => original with { Indices = Enumerable.Repeat(checked((byte)seed), 8).ToArray() })
                .First(candidate => desired(new Ff7BattleRng(kernel[2].Data.Span, candidate)));
            random.Restore(selected);
        }
        private CrossoverGuestItemInventory ProcessItems => ((CrossoverGuestEncounter)typeof(CrossoverGuestHostActions).GetField("encounter", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(provider)!).Items!;
        public void OpenNativeSelection(ushort? selection = null)
        {
            Ff7BattleCommandOption invocation = Option(selection);
            Assert.Null(invocation.UnsupportedReason);
            provider.ExecuteOperation(invocation.Argument, 4, () => throw new InvalidOperationException("Limit selection must use its source random owner."));
        }

        public void AdvanceToNativeInput()
        {
            for (int tick = 0; tick < 12000; tick++)
            {
                if (provider.DuelProcess is { Phase: BattleNativeDuelPhase.Ready, WidgetPhase: 4 } || provider.ShotProcess?.Phase == BattleNativeShotPhase.Ready || provider.SlotsChoosing)
                {
                    return;
                }
                host.Advance(waitForCommand: true);
                Assert.True(host.GuestAbilityFailure is null, host.GuestAbilityFailure?.Reason);
            }
            throw new InvalidDataException("The original Limit process did not reach its native input acknowledgement.");
        }

        public void SelectSlotsSpell(string name)
        {
            BattleNativeAction selected = assets.NativeActions.Single(action => action.Command == 16 && action.Name == name);
            typeof(CrossoverGuestHostActions).GetField("mixedSlots", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(provider, new BattleNativeSlotsRoll(checked((byte)selected.ActionId), 1));
        }

        public void AssertCardSlotsDeal()
        {
            Ff7BattleCommandOption invocation = Option();
            Assert.Null(invocation.UnsupportedReason);
            NativeBattleRandomState random = provider.Capture().LimitSelection!.Random;
            _ = attack.GlobalRandom.Draw(out ushort reveal);
            Assert.Equal("Slot", provider.ExecuteOperation(invocation.Argument, 0, () => throw new InvalidOperationException("Card Slots must use the source random owners.")));
            BattleNativeSlotsDeal deal = Assert.IsType<BattleNativeSlotsDeal>(provider.SlotsDeal);
            Assert.Equal(2 * crisis + 1, deal.Candidates.Length);
            Assert.Equal(reveal & ((1 << deal.Candidates.Length) - 1), deal.RevealMask);
            foreach (BattleNativeSlotsRoll roll in deal.Candidates)
            {
                random = random.Draw(out byte level).Draw(out byte bucket).Draw(out byte spell).Draw(out byte repeats);
                Assert.Equal(NativeBattleSlotsRules.Roll(kit.Limit, kit.Level, crisis, level, bucket, spell, repeats), roll);
            }
            Assert.Throws<InvalidOperationException>(provider.RerollProcessSlots);
            Assert.True(provider.SelectSlotsCard(deal.Id, 0));
            Assert.False(provider.SelectSlotsCard(deal.Id, 1));
            Assert.Equal(0, provider.SlotsDeal!.SelectedIndex);
        }

        public void ExecuteNativeProcess(byte command, ushort? selection = null, bool automaticDuel = false, byte? angeloFlags = null, byte? duelAction = null)
        {
            if (automaticDuel)
            {
                typeof(CrossoverGuestHostActions).GetField("limitOptions", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(provider, (ushort)2);
            }
            if (angeloFlags is byte learnedAngelo)
            {
                learned = learned with { AngeloFlags = learnedAngelo };
                provider.BindLimitProgress(learned);
            }
            Ff7BattleCommandOption invocation = Option(selection);
            Assert.Null(invocation.UnsupportedReason);
            Assert.True(host.Submit(0, Ff7BattleCommand.Magic, invocation.Argument, command is 16 or 19 ? (ushort)1 : (ushort)(1 << 4)));
            bool began = false;
            bool inputSeen = false;
            bool queuedMove = false;
            byte? openingAmmo = null;
            int pulse = 0;
            int completedPhases = 0;
            ushort? previousPhase = null;
            HashSet<ushort> seenPhases = [];
            HashSet<(ushort Ability, long StartedAt)> ordinaryDuelInvocations = [];
            NativeBattleEffectPresentation? nativeProcessOwner = null;
            byte? recipeMoveSet = null;
            bool desiredRecipeSubmitted = false;
            int submittedRecipes = 0;
            short? initialDuelTimer = null;
            short? remainingDuelTimer = null;
            for (int tick = 0; tick < 16000; tick++)
            {
                if (queuedMove && !automaticDuel)
                {
                    provider.SetProcessButtons(0);
                }
                if (provider.DuelProcess is { Phase: BattleNativeDuelPhase.Ready, WidgetPhase: 4 })
                {
                    inputSeen = true;
                    BattleNativeDuelChoice move = duelAction is byte desired ? DuelRoute(provider.DuelProcess!.MoveSetId, desired) : provider.DuelProcessChoices.First(choice => choice.Learned);
                    if (recipeMoveSet != provider.DuelProcess!.MoveSetId && !desiredRecipeSubmitted)
                    {
                        queuedMove = false;
                        pulse = 0;
                        recipeMoveSet = provider.DuelProcess.MoveSetId;
                    }
                    if (!queuedMove && !automaticDuel && !desiredRecipeSubmitted)
                    {
                        provider.SetProcessButtons((pulse & 1) == 0 ? move.Buttons[pulse / 2] : (ushort)0);
                        pulse++;
                        if (pulse >= 2 * move.Buttons.Length - 1)
                        {
                            submittedRecipes++;
                            queuedMove = true;
                            desiredRecipeSubmitted = duelAction is null || duelAction == move.ActionId;
                        }
                    }
                }
                if (provider.SlotsChoosing)
                {
                    inputSeen = true;
                    provider.RerollProcessSlots();
                    Assert.NotNull(provider.SlotsProcess);
                    if (provider.SlotsCastUnsupportedReason is null)
                    {
                        provider.AcceptProcessSlots();
                    }
                }
                if (provider.ShotProcess is { Phase: BattleNativeShotPhase.Ready } shot)
                {
                    inputSeen = true;
                    openingAmmo ??= shot.RemainingAmmo;
                    if (!queuedMove)
                    {
                        provider.TriggerProcessShot();
                        queuedMove = true;
                    }
                    else if (shot.RemainingAmmo < openingAmmo)
                    {
                        provider.FinishProcessShot();
                    }
                }
                host.Advance(waitForCommand: true);
                Assert.True(host.GuestAbilityFailure is null, host.GuestAbilityFailure?.Reason);
                Assert.True(provider.ProcessFailure is null, provider.ProcessFailure);
                if (provider.Invocation is { GuestAbility: >= 0xF100 and <= 0xF105 } duelInvocation)
                {
                    ordinaryDuelInvocations.Add((duelInvocation.GuestAbility, duelInvocation.StartedAt));
                }
                began |= provider.ProcessActive;
                if (provider.DuelProcess is { } timer)
                {
                    initialDuelTimer ??= timer.InitialTimer;
                    Assert.Equal(initialDuelTimer.Value, timer.InitialTimer);
                    Assert.True(remainingDuelTimer is null || timer.RemainingTimer <= remainingDuelTimer.Value, $"The original Duel timer restarted at host tick {host.Tick}: {remainingDuelTimer} -> {timer.RemainingTimer} in {timer.Phase}.");
                    remainingDuelTimer = timer.RemainingTimer;
                }
                CrossoverGuestFireHostState? presented = (CrossoverGuestFireHostState?)typeof(CrossoverGuestHostActions).GetProperty("PresentedFire", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(provider);
                if ((command is 11 or 14) && presented?.Presentation.Effect is { } nativeEffect && presented.Presentation.Command != 239)
                {
                    nativeProcessOwner ??= nativeEffect;
                    Assert.Same(nativeProcessOwner, nativeEffect);
                }
                if (provider.Invocation?.GuestAbility is ushort phase && previousPhase != phase)
                {
                    previousPhase = phase;
                    seenPhases.Add(phase);
                    completedPhases++;
                }
                if (began && !provider.ProcessActive && provider.Invocation is null && host.Action is null)
                {
                    break;
                }
            }
            Assert.True(began);
            if (duelAction is byte expectedMove)
            {
                ushort expectedAbility = (ushort)(((expectedMove >= 6 ? 239 : 241) << 8) | expectedMove);
                Assert.Contains(expectedAbility, seenPhases);
                if (expectedMove == NativeBattleDuelRules.ActionId(kit.Limit, NativeBattleDuelRules.InitialMoveSet(kit.Limit, crisis)))
                {
                    Assert.True(ordinaryDuelInvocations.Count(invocation => invocation.Ability == expectedAbility) >= 2, "The requested input move must execute after its independent native opening phase.");
                }
            }
            Assert.True(inputSeen || command == 19);
            if (command == 11 && !automaticDuel && duelAction is null)
            {
                Assert.Equal(1, submittedRecipes);
                Assert.Equal(2, ordinaryDuelInvocations.Count);
            }
            Assert.True(completedPhases > 0);
            Assert.False(provider.ProcessActive, $"Native Limit still owns its turn: Duel {provider.DuelProcess?.Phase} timer {provider.DuelProcess?.RemainingTimer}/{initialDuelTimer}; Shot {provider.ShotProcess?.Phase}; invocation {provider.Invocation}.");
            Assert.Null(provider.Invocation);
            Assert.Null(host.Action);
        }

        public Result ExecuteSelectedFinisher(byte id, bool overkill = false, Action<Ff7BattleRenderer, Ff7BattleSession, CrossoverGuestHostActions>? observe = null)
        {
            BattleNativeAction selected = Assert.Single(assets.NativeActions, action => action.Command == 249 && action.ActionId == id);
            CrossoverNativeRenzokukenSelection selection = Enumerable.Range(0, 256).Select(seed => new CrossoverNativeRenzokukenSelection(NativeBattleRandomState.Initialize((byte)seed), host.Tick, 4)).First(candidate =>
            {
                _ = candidate.Select(kit.FinisherFlags, CrossoverNativeRenzokukenSelection.ReadDefaultTargetSelectors(assets), out CrossoverNativeRenzokukenPlan plan);
                return plan.Finisher == id;
            });
            if (overkill)
            {
                Ff7BattleSnapshot snapshot = host.Capture();
                snapshot = snapshot with { Actors = snapshot.Actors.Select(actor => actor.Actor.Slot == 4 ? actor with { Actor = actor.Actor with { HitPoints = 1 } } : actor).ToArray() };
                host = Create(snapshot);
                Bind();
            }
            typeof(CrossoverGuestHostActions).GetField("limitSelection", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(provider, selection);
            Assert.True(provider.LimitReady);
            Assert.True(provider.SupportsLimit(host.GuestAbilityTarget(4)), provider.LimitTargetUnsupportedReason(host.GuestAbilityTarget(4)));
            string stock = JsonSerializer.Serialize(provider.WorkingStock);
            int[] expectedTargets = (selected.TargetFlags!.Value & 0x30) == 0x10 ? [4] : host.Actors.Where(actor => actor.Actor.Slot >= 4 && actor.Actor.HitPoints > 0).Select(actor => actor.Actor.Slot).Order().ToArray();
            Assert.True(host.SubmitGuestLimit(0, 4));
            List<Ff7BattleGuestCompositeContact> contacts = [];
            HashSet<int> ordinals = [];
            bool child = false;
            bool parent = false;
            int visualCallbacks = 0;
            for (int tick = 0; tick < 16000; tick++)
            {
                if (provider.RenzokukenTrigger?.TriggerWindowOpen == true)
                {
                    provider.PressTrigger();
                }
                host.Advance(waitForCommand: true);
                Assert.True(host.GuestAbilityFailure is null, host.GuestAbilityFailure?.Reason);
                parent |= host.Action?.GuestLimit is not null;
                if (host.Action?.GuestContinuation is { } continuation)
                {
                    child = true;
                    Assert.Equal((byte)Ff7BattleCommand.Limit, continuation.Origin.CommandId);
                    Assert.False(host.Actors.Single(actor => actor.Actor.Slot == 0).AwaitingTurn);
                    Assert.Null(host.ReadyPlayer);
                }
                foreach (Ff7BattleGuestCompositeContact contact in host.PresentedGuestContacts)
                {
                    Assert.True(ordinals.Add(contact.Ordinal));
                    contacts.Add(contact);
                    Assert.Equal(CrossoverGuestAbilityCatalog.Key(selected.Command, selected.ActionId), contact.HitDescription.PreparedContact!.Invocation.GuestAbility);
                }
                if (provider.ActiveAbility?.Presentation.Effect is { } effect)
                {
                    Assert.Equal(0x50BC20u, effect.Graphics.ActionGraphics!.Callback);
                }
                if (provider.EffectVisual?.Ordering is { Packets.Count: > 0 })
                {
                    visualCallbacks++;
                }
                observe?.Invoke(renderer, host, provider);
                if (parent && child && provider.Invocation is null && host.Action is null)
                {
                    break;
                }
            }
            Assert.True(parent && child);
            Assert.Equal(selected.HitCount * expectedTargets.Length, contacts.Count);
            Assert.Equal(Enumerable.Range(0, contacts.Count), contacts.Select(contact => contact.Ordinal));
            Assert.Equal(expectedTargets, contacts.Select(contact => contact.HitDescription.PreparedContact!.Invocation.TargetSlot).Distinct().Order());
            Assert.True(visualCallbacks > 0);
            Assert.Null(provider.Invocation);
            Assert.Null(host.Action);
            Assert.Null(provider.EffectVisual);
            Assert.Null(provider.Visual!.Model.ResourceMagicId);
            Assert.Equal((byte)1, provider.Visual.Model.Sequence);
            Assert.Equal(stock, JsonSerializer.Serialize(provider.WorkingStock));
            return new(contacts.ToImmutableArray(), JsonSerializer.Serialize(host.Capture().Random), JsonSerializer.Serialize(host.Actors.Select(actor => actor.Actor)), visualCallbacks);
        }

        public void AssertProcessCancellation(bool acceptedShot)
        {
            OpenNativeSelection();
            AdvanceToNativeInput();
            Assert.IsType<NativeBattleEffectPresentation>(PresentedProcess()?.Presentation.Effect);
            int beforeAmmo = ProcessItems.Slots.Single(item => item.ItemId == 101).Count;
            if (acceptedShot)
            {
                provider.TriggerProcessShot();
                int nativePeriod = checked((int)Math.Ceiling(Ff7BattleSession.LogicUpdatesPerSecond / BattlePresentationTiming.CallbacksPerSecond));
                for (int tick = 0; tick < nativePeriod && ProcessItems.Slots.Single(item => item.ItemId == 101).Count == beforeAmmo; tick++)
                {
                    host.Advance(waitForCommand: true);
                }
                Assert.Equal(beforeAmmo - 1, ProcessItems.Slots.Single(item => item.ItemId == 101).Count);
                Assert.Null(provider.Invocation);
                Ff7BattleCommandQueueState queue = host.Capture().Queue;
                Assert.Single(queue.Ready.Concat(queue.Slots.Select(entry => entry?.Command)), command => command is { ActorSlot: 0, GuestAbility: 0xED00 });
            }
            Ff7BattleSnapshot state = host.Capture();
            state = state with
            {
                Actors = state.Actors.Select(actor => actor.Actor.Slot == 0 ? actor with
                {
                    Actor = actor.Actor with { HitPoints = 0, Statuses = actor.Actor.Statuses | 1 },
                    Timers = Ff7NativeBattleStatusClock.Apply(actor.Timers, actor.Actor.Statuses, actor.Actor.Statuses | 1)
                } : actor).ToArray()
            };
            typeof(Ff7BattleSession).GetField("state", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(host, state);
            bool cancellationSeen = false;
            HashSet<ushort> phases = [];
            for (int tick = 0; tick < 16000; tick++)
            {
                host.Advance(waitForCommand: true);
                Assert.True(host.GuestAbilityFailure is null, host.GuestAbilityFailure?.Reason);
                cancellationSeen |= provider.ProcessCancelling;
                if (provider.Invocation is { } invocation)
                {
                    phases.Add(invocation.GuestAbility);
                }
                if (!provider.ProcessActive && provider.Invocation is null && host.Action is null)
                {
                    break;
                }
            }
            Assert.True(cancellationSeen);
            Assert.False(provider.ProcessActive);
            Assert.Null(provider.Invocation);
            Assert.Null(host.Action);
            Assert.False(provider.HasProcessBackground);
            Assert.DoesNotContain(host.Capture().Queue.Slots, entry => entry?.Command.ActorSlot == 0);
            Assert.DoesNotContain(host.Capture().Queue.Ready, command => command?.ActorSlot == 0);
            if (acceptedShot)
            {
                Assert.DoesNotContain((ushort)0xED00, phases);
                Assert.Equal(beforeAmmo - 1, ProcessItems.Slots.Single(item => item.ItemId == 101).Count);
                Assert.Single(ProcessItems.Ledger, debit => !debit.Refunded && debit.Selection.ItemId == 101);
            }

            CrossoverGuestFireHostState? PresentedProcess() => (CrossoverGuestFireHostState?)typeof(CrossoverGuestHostActions).GetProperty("PresentedFire", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(provider);
        }

        public void AssertRetainedPreflightIsolation()
        {
            OpenNativeSelection();
            AdvanceToNativeInput();
            CrossoverGuestFireHostState? retained = null;
            for (int tick = 0; tick < 10000; tick++)
            {
                retained = (CrossoverGuestFireHostState?)typeof(CrossoverGuestHostActions).GetProperty("PresentedFire", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(provider);
                if (retained?.Presentation.Effect is { ServiceComplete: true })
                {
                    break;
                }
                host.Advance(waitForCommand: true);
                Assert.True(host.GuestAbilityFailure is null, host.GuestAbilityFailure?.Reason);
            }
            NativeBattleEffectPresentation effect = Assert.IsType<NativeBattleEffectPresentation>(retained?.Presentation.Effect);
            string before = CaptureNative();
            string working = JsonSerializer.Serialize(provider.WorkingStock);
            BattleNativeDuelChoice choice = provider.DuelProcessChoices.First(choice => !choice.Finisher);
            Assert.Null(provider.DuelProcessChoiceUnsupportedReason(choice));
            Assert.Equal(before, CaptureNative());
            Assert.Equal(working, JsonSerializer.Serialize(provider.WorkingStock));

            string CaptureNative() => JsonSerializer.Serialize(NativeBattleStorageSnapshots.Capture(effect.Graphics)) + JsonSerializer.Serialize(NativeBattleStorageSnapshots.Capture(effect.Memory)) + JsonSerializer.Serialize(effect.Random) + JsonSerializer.Serialize(effect.Source);
        }

        public void ExecuteAngelWingTurns(uint repetitionStatus = 0, int expectedCasts = 1, string spellName = "Fire")
        {
            if (repetitionStatus != 0)
            {
                Ff7BattleSnapshot state = host.Capture() with { GuestOriginStatuses = [new(0, repetitionStatus)] };
                typeof(Ff7BattleSession).GetField("state", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(host, state);
            }
            Ff7BattleCommandOption invocation = Option(0x1304);
            Assert.Null(invocation.UnsupportedReason);
            ushort spell = Assert.Single(assets.NativeActions, item => item.Command == 2 && item.Name == spellName).ActionId;
            int initialStock = provider.WorkingStock.GetMagicCount(row, spell);
            if (angelWingRules?.Weapons is not null)
            {
                Assert.Equal(0, initialStock);
            }
            Assert.True(host.Submit(0, Ff7BattleCommand.Magic, invocation.Argument, 1));
            bool activated = false;
            bool forced = false;
            bool forcedContact = false;
            HashSet<long> forcedInvocations = [];
            for (int tick = 0; tick < 20000; tick++)
            {
                host.Advance();
                Assert.True(host.GuestAbilityFailure is null, host.GuestAbilityFailure?.Reason);
                activated |= provider.ProcessOwnsReadyTurn;
                if (activated)
                {
                    Assert.Null(host.ReadyPlayer);
                    Ff7BattleGuestPhysicalHit query = new(CrossoverGunbladeHostAttack.ProjectPhysicalSource(kit), new(0, 0, 255), 0);
                    Assert.Equal(Ff7GuestBattleStatuses.ToHostStatuses(0x30, 0x4000), host.GuestContactContext(0, 0, query, false).TargetVitals.AbsoluteAddStatusImmunities);
                }
                if (host.Action is { Command.GuestAbility: var ability, GuestComposite: { } contacts } && ability == spell)
                {
                    forced = true;
                    forcedInvocations.Add(host.Action.StartedAt);
                    Assert.All(contacts.Contacts, contact =>
                    {
                        Assert.Equal(5, contact.HitDescription.Attack.OriginDamageMultiplier);
                        Assert.Equal(expectedCasts == 3 ? 75 : 100, contact.HitDescription.Attack.DamageScalePercent);
                    });
                    forcedContact |= contacts.NextContact > 0;
                }
                if (forced && forcedContact && provider.Invocation is null && host.Action is null && !provider.ProcessActive)
                {
                    break;
                }
            }
            Assert.True(activated);
            Assert.True(forced);
            Assert.True(forcedContact);
            Assert.Equal(expectedCasts, forcedInvocations.Count);
            Assert.Empty(host.Capture().GuestMagicSequences);
            Assert.Equal(initialStock, provider.WorkingStock.GetMagicCount(row, spell));
            provider.AdvanceIdle(host.Tick + 1, 1, null);
            Assert.False(provider.ProcessOwnsReadyTurn);
            Ff7BattleGuestPhysicalHit released = new(CrossoverGunbladeHostAttack.ProjectPhysicalSource(kit), new(0, 0, 255), 0);
            Assert.Equal(0u, host.GuestContactContext(0, 0, released, false).TargetVitals.AbsoluteAddStatusImmunities);
        }

        public void RestoreOrderedAngelWingTurn()
        {
            Ff7BattleCommandOption invocation = Option(0x1304);
            Assert.True(host.Submit(0, Ff7BattleCommand.Magic, invocation.Argument, 1));
            ushort? completedFirst = null;
            for (int tick = 0; tick < 20000; tick++)
            {
                host.Advance();
                Assert.True(host.GuestAbilityFailure is null, host.GuestAbilityFailure?.Reason);
                if (host.Action is { Command.GuestAbility: < 64 and var spell, GuestComposite: { NextContact: > 0 } })
                {
                    completedFirst ??= spell;
                }
                if (completedFirst.HasValue && provider.ProcessActive && provider.Invocation is null && host.Action is null)
                {
                    break;
                }
            }
            Assert.NotNull(completedFirst);
            Assert.Null(host.Action);
            Assert.Null(provider.Invocation);
            CrossoverGuestHostActionsSnapshot guest = RoundTrip(provider.Capture());
            CrossoverAngelWingTurn turn = Assert.IsType<CrossoverAngelWingTurn>(guest.AngelWingTurn);
            Assert.NotNull(turn.Current);
            byte second = turn.Current!.Spell;
            byte third = Assert.Single(turn.Pending).Spell;
            Assert.Equal(3, new ushort[] { completedFirst.Value, second, third }.Distinct().Count());

            Ff7BattleSnapshot saved = RoundTrip(host.Capture());
            CrossoverGunbladeHostSnapshot caster = RoundTrip(attack.Capture());
            AssertRejectedTurn(turn with { Current = null });
            AssertRejectedTurn(turn with { Pending = [turn.Pending[0] with { Spell = second }] });
            host = Create(saved);
            Bind(caster, guest);
            CrossoverGuestHostActionsSnapshot restored = provider.Capture();
            Assert.Equal(JsonSerializer.Serialize(turn), JsonSerializer.Serialize(restored.AngelWingTurn));
            Assert.Equal(JsonSerializer.Serialize(guest.LimitSelection), JsonSerializer.Serialize(restored.LimitSelection));

            List<ushort> completed = [];
            long? lastInvocation = null;
            for (int tick = 0; tick < 20000; tick++)
            {
                host.Advance();
                Assert.True(host.GuestAbilityFailure is null, host.GuestAbilityFailure?.Reason);
                if (host.Action is { Command.GuestAbility: < 64 and var spell, GuestComposite: { NextContact: > 0 } } action && action.StartedAt != lastInvocation)
                {
                    completed.Add(spell);
                    lastInvocation = action.StartedAt;
                }
                if (!provider.ProcessActive && provider.Invocation is null && host.Action is null)
                {
                    break;
                }
            }
            Assert.Equal(new ushort[] { second, third }, completed);

            void AssertRejectedTurn(CrossoverAngelWingTurn invalid)
            {
                host = Create(saved);
                InvalidDataException error = Assert.Throws<InvalidDataException>(() => Bind(caster, RoundTrip(guest with { AngelWingTurn = invalid })));
                Assert.Equal("The saved Angel Wing turn does not belong to the current guest or encounter policy.", error.Message);
            }
        }

        private BattleNativeDuelChoice DuelRoute(byte initial, byte desired)
        {
            Queue<(byte MoveSet, BattleNativeDuelChoice? First)> pending = new();
            HashSet<byte> visited = [];
            pending.Enqueue((initial, null));
            while (pending.TryDequeue(out var state))
            {
                if (!visited.Add(state.MoveSet))
                {
                    continue;
                }
                IReadOnlyList<BattleNativeDuelChoice> choices = NativeBattleDuelRules.Choices(kit.Limit, state.MoveSet, learned.DuelFlags, assets.NativeActions);
                foreach (BattleNativeDuelChoice choice in choices.Where(choice => DuelRecipeIsSelectable(choices, choice)))
                {
                    BattleNativeDuelChoice first = state.First ?? choice;
                    if (choice.ActionId == desired)
                    {
                        return first;
                    }
                    if (!choice.Finisher)
                    {
                        pending.Enqueue((choice.MoveSetId, first));
                    }
                }
            }
            throw new InvalidDataException($"No native Duel recipe route reaches source action {desired}.");
        }

        private static bool DuelRecipeIsSelectable(IReadOnlyList<BattleNativeDuelChoice> choices, BattleNativeDuelChoice selected)
        {
            ImmutableArray<ushort> ring = ImmutableArray.Create<ushort>(0, 0, 0, 0, 0, 0, 0, 0);
            byte cursor = 0;
            for (int index = 0; index < selected.Buttons.Length; index++)
            {
                cursor = (byte)((cursor + 1) & 7);
                ring = ring.SetItem(cursor, selected.Buttons[index]);
                BattleNativeDuelChoice? matched = choices.FirstOrDefault(choice => NativeBattleDuelRules.Matches(choice, ring, cursor));
                if (matched is not null)
                {
                    return index == selected.Buttons.Length - 1 && matched.MoveSetId == selected.MoveSetId;
                }
            }
            return false;
        }

        private Ff7BattleSession Create(Ff7BattleSnapshot? saved = null) => new(formation, progress, kernel, executable.NativeMateriaStatModifiers, 1, requestFlags: requestFlags, snapshot: saved, animations: animations);

        private void Bind(CrossoverGunbladeHostSnapshot? caster = null, CrossoverGuestHostActionsSnapshot? saved = null)
        {
            attack = new(roster, kit, assets, game, game.ReadNewGameGlobalRandom(), () => host.RenderCameraOutput, _ => 128, caster, host.GuestEffectTargetAnchor, host.GuestEffectTargetBone);
            if (caster is null)
            {
                attack.PrepareStanding(host.VisualPlacement(0));
            }
            GameplaySaveEconomy? economy = nativeProcess || phoenixPinions > 0 ? GameplaySaveEconomy.Capture(game.ReadNewGameEconomy()) : null;
            if (economy is not null)
            {
                NativeItemStock[] items = economy.Items.ToArray();
                if (phoenixPinions > 0)
                {
                    Assert.Equal(phoenixPinions, NativeBattleItemStockRules.Add(items, CrossoverGuestHostActions.PhoenixPinion, phoenixPinions));
                }
                for (int item = 101; item <= 108; item++)
                {
                    NativeBattleItemStockRules.Add(items, item, 3);
                }
                economy = economy with { Items = items };
            }
            CrossoverGuestEncounter encounter = new(roster, origin, host, attack.GlobalRandom, NativeCrtRandomState.FromColdProcess(), economy, saved?.EncounterState(), preferences) { AngelWingRules = angelWingRules, InclusiveLowHitPointThreshold = inclusiveLowHitPointThreshold, PocketStation = pocket, GuardianOncePerBattle = guardianOncePerBattle, HasCompleteSavedBattleFlags = phoenixPinions > 0 };
            provider = new(roster, kit, attack, host, game, assets, encounter, saved?.ActorState(), originLimitOptions: nativeProcess ? (ushort)0 : null, originLimitUiRandom: nativeProcess ? NativePlaytimeState.FromColdProcess().CreateBattleUiRandom() : null);
            provider.BindLimitProgress(learned);
            if (nativeProcess)
            {
                provider.BindLimitProcessOwners(255, 0x20);
            }
            MethodInfo actorVisual = typeof(Ff7Scene).GetMethod("BattleActorVisual", BindingFlags.Static | BindingFlags.NonPublic)!;
            provider.BindForeignGeometry(slot => renderer.CaptureActorGeometry((Ff7BattleActorVisual)actorVisual.Invoke(null, [host, host.Actors.Single(actor => actor.Actor.Slot == slot)])!));
            provider.BindArena(renderer.CaptureArenaGeometry, arenaCapture is null ? null : arenaCapture.Resolve);
            host.BindGuestAttack(provider);
            if (automaticSupportFlags is byte flags)
            {
                provider.BindLimitProcessOwners(255, flags);
                host.BindGuestAutomaticSupport(provider);
            }
        }

        public IReadOnlyList<Ff7BattleCommandOption> CommandsAtCrisis()
        {
            typeof(CrossoverGuestHostActions).GetField("limitSelection", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(provider, new CrossoverNativeRenzokukenSelection(NativeBattleRandomState.Initialize(0), host.Tick, crisis));
            return host.Commands(0);
        }

        private Ff7BattleCommandOption Option(ushort? selection = null)
        {
            return Assert.Single(CommandsAtCrisis(), choice => choice.Command == Ff7BattleCommand.Magic && choice.Argument == (selection ?? ability.Key));
        }

        private void Ready()
        {
            for (int tick = 0; tick < 10000 && host.ReadyPlayer != 0; tick++)
            {
                host.Advance();
            }
            Assert.Equal(0, host.ReadyPlayer);
        }

        private static T RoundTrip<T>(T value) => JsonSerializer.Deserialize<T>(JsonSerializer.Serialize(value))!;

        public void Dispose()
        {
            if (nativeProcess)
            {
                provider.CancelAtTerminal();
            }
            magic.Dispose();
            archive.Dispose();
            original.Dispose();
            assets.Dispose();
            game.Dispose();
        }
    }
}
