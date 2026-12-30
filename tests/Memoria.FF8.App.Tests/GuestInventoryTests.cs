using Memoria.FF7.Resources;
using Memoria.FF7.Runtime;
using Memoria.FF8.Assets;
using Memoria.FF8.Events;
using Memoria.FF8.GameUi;
using Memoria.FF8.Runtime;
using Memoria.FF9.Resources;
using Memoria.FF9.Runtime;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input;
using MenuInput = Memoria.FF8.GameUi.MenuInput;

namespace Memoria.FF8.App.Tests;

public sealed class GuestInventoryTests
{
    private static CharacterAppearanceMapping Guest(SessionGame host, SessionGame origin, int id = 0)
    {
        return new(host, 0, origin, id, CharacterMappingAssociations.GuestProfile);
    }

    private static GuestInventory.Entry[] Choices(GuestInventory menu, GuestInventorySection section)
    {
        return menu.Sections().Single(entry => entry.Section == section).Open();
    }

    private static CombinedSessionSave RoundTrip(CombinedSessionSave source)
    {
        using MemoryStream stream = new();
        CombinedSessionCodec.Write(stream, source);
        stream.Position = 0;
        return CombinedSessionCodec.Read(stream);
    }

    private sealed class Probe(CombinedSessionSave save, CharacterAppearanceMapping actor) : GuestInventory(save, actor, [actor], (_, fallback) => fallback)
    {
        internal override string Name => "Guest";
        internal override string Summary => "Summary";
        internal int Charges { get; private set; }

        protected override Entry[] OwnerSections()
        {
            return [Category(GuestInventorySection.Items, "Items", () =>
            [
                Action("Use", "", () =>
                {
                    Charges++;
                    return Source with { Ff9Payload = [2] };
                }),
                Action("Locked", "", () => throw new NotImplementedException(), Unavailable),
                Action("Wrong owner", "", () => Source with { Ff8Payload = [1] })
            ])];
        }

        protected override void Load(LaunchOptions options)
        {
        }

        protected override void Release()
        {
        }
    }

    [Fact]
    public void DraftEntriesRejectReplayStaleSelectionsAndForeignMutations()
    {
        CombinedSessionSave start = new() { ActiveGame = SessionGame.Ff9, Ff9Payload = [1] };
        CharacterAppearanceMapping guest = Guest(SessionGame.Ff7, SessionGame.Ff9);
        using Probe probe = new(start, guest);
        GuestInventory.Entry[] choices = Choices(probe, GuestInventorySection.Items);
        Assert.Throws<InvalidOperationException>(() => choices[0].Commit(start with { }));
        Assert.Throws<InvalidOperationException>(() => choices[1].Commit(start));
        Assert.Equal(0, probe.Charges);
        CombinedSessionSave next = choices[0].Commit(start);
        Assert.Equal(2, next.Ff9Payload![0]);
        Assert.Equal(1, start.Ff9Payload![0]);
        Assert.Throws<InvalidOperationException>(() => choices[0].Commit(start));
        Assert.Throws<InvalidOperationException>(() => Choices(probe, GuestInventorySection.Items));
        Assert.Throws<InvalidOperationException>(() => probe.Refresh(start));
        probe.Refresh(next);
        Assert.Throws<InvalidOperationException>(() => choices[0].Commit(next));
        Assert.Throws<InvalidOperationException>(() => choices[0].Commit(start));
        Assert.NotEmpty(Choices(probe, GuestInventorySection.Items));
        Assert.Equal(1, probe.Charges);
        using Probe rejected = new(start, guest);
        Assert.Throws<InvalidOperationException>(() => Choices(rejected, GuestInventorySection.Items)[2].Commit(start));
        using Probe closed = new(start, guest);
        GuestInventory.Entry canceled = Choices(closed, GuestInventorySection.Items)[0];
        closed.Dispose();
        Assert.Throws<ObjectDisposedException>(() => canceled.Commit(start));
        Assert.Equal(0, closed.Charges);
    }

    [Fact]
    public void TitleDraftCanEditTheLoadedOwnerBeforeCreatingTheDestination()
    {
        CombinedSessionSave draft = new() { ActiveGame = SessionGame.Ff7, Ff9Payload = [1] };
        using Probe probe = new(draft, Guest(SessionGame.Ff7, SessionGame.Ff9));
        CombinedSessionSave changed = Choices(probe, GuestInventorySection.Items)[0].Commit(draft);
        Assert.Equal(SessionGame.Ff7, changed.ActiveGame);
        Assert.Null(changed.Ff7);
        Assert.Equal(2, changed.Ff9Payload![0]);
        Assert.Equal(1, draft.Ff9Payload![0]);
    }

    [Fact]
    public void SevenConsumesItsItemAndRemovesMateriaWithoutReplacingTheSavedParty()
    {
        string? path = Environment.GetEnvironmentVariable("MEMORIA_FF7_GAME_DIR");
        Assert.SkipUnless(Directory.Exists(path), "Select installed FFVII resources.");
        LaunchOptions options = CrossoverWorldSwitchMenuTests.InstalledOptions() with { Ff7GameDirectory = path };
        Ff7Installation installation = Ff7Installation.Discover(path!);
        using Ff7Session home = Ff7Session.NewGame(installation);
        Ff7SessionSave initial = home.Capture();
        CrossoverFf7Guest hero = new(installation, initial, 0);
        Ff7SessionSave wounded = hero.Apply(initial, 1, hero.Stats.MagicPoints, 0, 0);
        wounded = wounded with { Progress = wounded.Progress with { Inventory = [new(0, 2)] } };
        CombinedSessionSave save = new() { ActiveGame = SessionGame.Ff7, Ff7 = wounded };
        CombinedSessionSave renamed = save with { CharacterNameOverrides = new() { [0] = "Guest" } };
        Assert.Equal("Guest", CrossWorldMenu.ReadRosterNames(renamed, SessionGame.Ff7, options, story: true)[0]);
        Assert.Equal(hero.Name, CrossWorldMenu.ReadRosterNames(renamed, SessionGame.Ff7, options)[0]);
        CharacterAppearanceMapping actor = Guest(SessionGame.Ff8, SessionGame.Ff7);
        using GuestInventory inventory = GuestInventory.Open(options, save, actor, [actor]);
        GuestInventory.Entry potion = Assert.Single(Choices(inventory, GuestInventorySection.Items));
        CombinedSessionSave changed = RoundTrip(potion.Commit(save));
        Assert.Throws<InvalidOperationException>(() => potion.Commit(save));
        Assert.Equal(1, Assert.Single(changed.Ff7!.Progress.Inventory).Quantity);
        Assert.Equal(2, Assert.Single(wounded.Progress.Inventory).Quantity);
        Assert.Equal(wounded.Progress.Party, changed.Ff7.Progress.Party);
        Assert.True(new CrossoverFf7Guest(installation, changed.Ff7, 0).Stats.HitPoints > 1);
        Assert.Equal(1, new CrossoverFf7Guest(installation, wounded, 0).Stats.HitPoints);
        using GuestInventory updated = GuestInventory.Open(options, changed, actor, [actor]);
        GuestInventory.Entry remove = Choices(updated, GuestInventorySection.Materia).SelectMany(slot => slot.Open()).First(entry => entry.Title == "Remove");
        CombinedSessionSave edited = RoundTrip(remove.Commit(changed));
        using Ff7Session resumed = Ff7Session.Restore(installation, edited.Ff7!);
        Assert.Equal(changed.Ff7.Progress.Materia.Length + 1, resumed.Progress.Materia.Length);
        Assert.Equal(wounded.Progress.Party, resumed.Progress.Party);
    }

    [Fact]
    public void EightSpendsStockAndJunctionsWithoutChangingStoryIdentity()
    {
        string? path = Environment.GetEnvironmentVariable("MEMORIA_FF8_GAME_DIR");
        Assert.SkipUnless(Directory.Exists(path), "Select installed FFVIII resources.");
        LaunchOptions options = CrossoverWorldSwitchMenuTests.InstalledOptions() with { GameDirectory = path! };
        using GameAssets assets = new(path!);
        LiveMenuCatalog catalog = LiveMenuCatalog.ReadInstalled(assets);
        int cure = Enumerable.Range(1, 56).Single(id => catalog.MagicName(id) == "Cure");
        int gfPotion = Enumerable.Range(1, 255).First(id => catalog.FieldItem(id) is { SupportsGuardianForceUse: true, Type: 3, Power: > 0 });
        GameplaySaveComponentDocument document = GameplaySaveSessionLoaderTests.Document(assets, world: false);
        NativeCharacterVitals vitals = document.RestoreCharacterVitals(assets.ReadNewGameCharacterVitals()).WithSavedHitPoints(0, 1).AcquireGuardianForce(0).ChangeMagicStock(0, cure, 3, MagicOperationReason.ScriptReward, out _);
        vitals.GuardianForces[0] = vitals.GuardianForces[0] with { HitPoints = 1 };
        NativeEconomy economy = document.Economy.Restore(assets.ReadNewGameEconomy()).AddItem(gfPotion, 2, out _);
        document = document with { Characters = GameplaySaveCharacters.Capture(vitals), Economy = GameplaySaveEconomy.Capture(economy) };
        CombinedSessionSave save = CrossoverSaveAdapter.WithFf8(new() { ActiveGame = SessionGame.Ff8 }, document);
        Assert.Equal(CrossoverGuestFieldVitals.ReadGuestName(document, 0), CrossWorldMenu.ReadRosterNames(save, SessionGame.Ff8, options)[0]);
        CharacterAppearanceMapping actor = Guest(SessionGame.Ff9, SessionGame.Ff8);
        using GuestInventory inventory = GuestInventory.Open(options, save, actor, [actor]);
        GuestInventory.Entry potion = Choices(inventory, GuestInventorySection.Items).Single(entry => entry.Title == "Potion");
        CombinedSessionSave changed = potion.Commit(save);
        GameplaySaveComponentDocument restored = CrossoverSaveAdapter.ReadFf8(RoundTrip(changed));
        Assert.True(restored.Characters.Records[0].HitPoints.Minimum > 1);
        Assert.Equal(6, restored.Economy.Restore(assets.ReadNewGameEconomy()).Items[0].Count);
        Assert.Equal(7, document.Economy.Restore(assets.ReadNewGameEconomy()).Items[0].Count);
        Assert.Equal(document.Characters.CombatParty, restored.Characters.CombatParty);
        Assert.Equal(document.Characters.DreamEnabled, restored.Characters.DreamEnabled);
        Assert.Equal(document.Characters.Records.Select(record => record.CharacterId), restored.Characters.Records.Select(record => record.CharacterId));
        inventory.Refresh(changed);
        GuestInventory.Entry guardianPotion = Choices(inventory, GuestInventorySection.Items).Single(entry => entry.Title == catalog.ItemName(gfPotion));
        GameplaySaveComponentDocument guardian = CrossoverSaveAdapter.ReadFf8(RoundTrip(guardianPotion.Open()[0].Commit(changed)));
        Assert.True(guardian.RestoreCharacterVitals(assets.ReadNewGameCharacterVitals()).GuardianForces[0].HitPoints > 1);
        Assert.Equal(economy.Items.Single(item => item.ItemId == gfPotion).Count - 1, guardian.Economy.Restore(assets.ReadNewGameEconomy()).Items.Single(item => item.ItemId == gfPotion).Count);
        Assert.Equal(restored.Characters.Records[0].HitPoints, guardian.Characters.Records[0].HitPoints);
        using GuestInventory casting = GuestInventory.Open(options, save, actor, [actor]);
        GuestInventory.Entry spell = Choices(casting, GuestInventorySection.Magic).Single(entry => entry.Title == "Cure");
        CombinedSessionSave healed = RoundTrip(Assert.Single(spell.Open()).Commit(save));
        NativeCharacterVitals after = CrossoverSaveAdapter.ReadFf8(healed).RestoreCharacterVitals(assets.ReadNewGameCharacterVitals());
        Assert.Equal(vitals.GetMagicCount(0, cure) - 1, after.GetMagicCount(0, cure));
        Assert.True(after.Records[0].HitPoints.Minimum > 1);
        using GuestInventory linking = GuestInventory.Open(options, healed, actor, [actor]);
        GuestInventory.Entry link = Choices(linking, GuestInventorySection.GuardianForces).SelectMany(force => force.Open()).First(entry => entry.Title == "Junction");
        CombinedSessionSave linked = RoundTrip(link.Commit(healed));
        using GuestInventory linkedInventory = GuestInventory.Open(options, linked, actor, [actor]);
        Assert.Contains(Choices(linkedInventory, GuestInventorySection.GuardianForces).SelectMany(force => force.Open()), entry => entry.Title == "Remove");
        Assert.NotEmpty(Choices(linkedInventory, GuestInventorySection.Commands));
        Assert.NotEmpty(Choices(linkedInventory, GuestInventorySection.Abilities));
    }

    [Fact]
    public void EightInventoryInSevenUsesTheDraftBraceletAndLevelForItemAndMagicRecovery()
    {
        string? vii = Environment.GetEnvironmentVariable("MEMORIA_FF7_GAME_DIR");
        string? viii = Environment.GetEnvironmentVariable("MEMORIA_FF8_GAME_DIR");
        Assert.SkipUnless(Directory.Exists(vii) && Directory.Exists(viii), "Select installed FFVII and FFVIII resources.");
        LaunchOptions options = CrossoverWorldSwitchMenuTests.InstalledOptions() with { Ff7GameDirectory = vii, GameDirectory = viii! };
        Ff7Installation installation = Ff7Installation.Discover(vii!);
        using Ff7Session seven = Ff7Session.NewGame(installation);
        using GameAssets assets = new(viii!);
        GameplaySaveComponentDocument document = GameplaySaveSessionLoaderTests.Document(assets, world: false);
        NativeCharacterVitals vitals = document.RestoreCharacterVitals(assets.ReadNewGameCharacterVitals());
        const int cure = 21;
        const int fire = 1;
        vitals = vitals.ChangeMagicStock(0, cure, 4, MagicOperationReason.ScriptReward, out _);
        vitals = vitals.ChangeMagicStock(0, fire, 100 - vitals.GetMagicCount(0, fire), MagicOperationReason.ScriptReward, out _);
        NativeCharacterVital guest = vitals.Records[0];
        byte[] junctions = guest.Junction.MagicJunctions.ToArray();
        junctions[0] = fire;
        vitals.Records[0] = guest with { Experience = 99000, Junction = guest.Junction with { MagicJunctions = junctions } };
        Ff7GuestBalance rules = Ff7Scene.ReadGuestInventoryBalance(options, installation.Language);
        CrossoverGuestBalance balance = new(seven, () => rules, () => null);
        NativeCharacterVitals projected = vitals with { Definitions = vitals.Definitions with { StatPolicies = balance.Resolve([new(0, 0)]) } };
        ushort maximum = projected.GetMagicMaximumHitPoints(0);
        Assert.True(maximum < vitals.GetMagicMaximumHitPoints(0));
        vitals = vitals.WithSavedHitPoints(0, maximum - 1);
        CombinedSessionSave source = CrossoverSaveAdapter.WithFf8(new() { ActiveGame = SessionGame.Ff7, Ff7 = seven.Capture() }, document with { Characters = GameplaySaveCharacters.Capture(vitals) });
        CharacterAppearanceMapping actor = Guest(SessionGame.Ff7, SessionGame.Ff8);
        CombinedSessionSave beforeVisit = source with { Ff7 = null, ActiveGame = SessionGame.Ff8 };
        using (GuestInventory preview = GuestInventory.Open(options, beforeVisit, actor, [actor]))
        {
            Assert.Equal($"HP {maximum - 1}/{maximum}", preview.Summary);
            CombinedSessionSave edited = Choices(preview, GuestInventorySection.Items).Single(entry => entry.Title == "Potion").Commit(beforeVisit);
            Assert.Null(edited.Ff7);
            Assert.Equal(maximum, CrossoverSaveAdapter.ReadFf8(edited).Characters.Records[0].HitPoints.Minimum);
        }
        using GuestInventory inventory = GuestInventory.Open(options, source, actor, [actor]);
        Assert.Equal($"HP {maximum - 1}/{maximum}", inventory.Summary);
        CombinedSessionSave healed = Choices(inventory, GuestInventorySection.Items).Single(entry => entry.Title == "Potion").Commit(source);
        inventory.Refresh(healed);
        Assert.Equal($"HP {maximum}/{maximum}", inventory.Summary);
        GameplaySaveComponentDocument restored = CrossoverSaveAdapter.ReadFf8(RoundTrip(healed));
        Assert.Equal(maximum, restored.Characters.Records[0].HitPoints.Minimum);
        Assert.Equal(vitals.Records[0].Experience, restored.Characters.Records[0].Experience);
        Assert.Equal(6, restored.Economy.Restore(assets.ReadNewGameEconomy()).Items[0].Count);
        using GuestInventory casting = GuestInventory.Open(options, source, actor, [actor]);
        GuestInventory.Entry target = Assert.Single(Choices(casting, GuestInventorySection.Magic).Single(entry => entry.Title == "Cure").Open());
        Assert.Equal(casting.Summary, target.Detail);
        NativeCharacterVitals result = CrossoverSaveAdapter.ReadFf8(RoundTrip(target.Commit(source))).RestoreCharacterVitals(assets.ReadNewGameCharacterVitals());
        Assert.Equal(maximum, result.Records[0].HitPoints.Minimum);
        Assert.Equal(vitals.GetMagicCount(0, cure) - 1, result.GetMagicCount(0, cure));
    }

    [Fact]
    public void NineRosterUsesTheCurrentActorOfEachSlotAndKeepsCustomNames()
    {
        string? path = Environment.GetEnvironmentVariable("MEMORIA_FF9_GAME_DIR");
        Assert.SkipUnless(Directory.Exists(path), "Select installed FFIX resources.");
        LaunchOptions options = CrossoverWorldSwitchMenuTests.InstalledOptions() with { Ff9GameDirectory = path };
        using Ff9Resources resources = new(path!);
        Ff9Session home = Ff9Session.NewGame(resources, retainEffectGraphics: false);
        string[] initial = home.Progress.Party.Members.Select(home.CharacterName).ToArray();
        Assert.Equal(initial, CrossWorldMenu.ReadRosterNames(new(), SessionGame.Ff9, options));
        Assert.Contains(home.Progress.Party.Members, member => member.MenuType != member.Slot);
        home.Progress.Names[1] = "Wizard";
        CombinedSessionSave source = new() { ActiveGame = SessionGame.Ff9, Ff9Payload = home.Capture() };
        string[] saved = CrossWorldMenu.ReadRosterNames(source, SessionGame.Ff9, options);
        Assert.Equal("Wizard", saved[1]);
        Assert.Equal(home.Progress.Party.Members.Select(home.CharacterName), saved);
        Assert.NotEqual(initial[1], saved[1]);
    }

    [Fact]
    public void NineSplitsFieldMagicOnceBetweenMappedMembersOfItsOwnParty()
    {
        string? path = Environment.GetEnvironmentVariable("MEMORIA_FF9_GAME_DIR");
        Assert.SkipUnless(Directory.Exists(path), "Select installed FFIX resources.");
        LaunchOptions options = CrossoverWorldSwitchMenuTests.InstalledOptions() with { Ff9GameDirectory = path };
        using Ff9Resources resources = new(path!);
        Ff9Session home = Ff9Session.NewGame(resources, retainEffectGraphics: false);
        PartyMember caster = home.Progress.Party.Members[2];
        caster.Mp = caster.MaxMp;
        caster.Hp = 1;
        home.Progress.Party.Members[1].Hp = 1;
        home.Progress.Party.Members[0].Hp = 1;
        int spell = Enumerable.Range(0, home.Catalog.Abilities.Length).First(id =>
        {
            var action = home.Catalog.Abilities[id];
            return FieldMagic.CanCast(caster, action, home.HighSpellCost) && FieldMagic.CanSplit(action) && FieldMagic.CanTarget(home.Catalog, action, caster);
        });
        caster.Abilities = [spell];
        CombinedSessionSave save = new() { ActiveGame = SessionGame.Ff9, Ff9Payload = home.Capture() };
        CharacterAppearanceMapping actor = Guest(SessionGame.Ff8, SessionGame.Ff9, 2);
        CharacterAppearanceMapping target = actor with { StoryCharacter = 1, AppearanceCharacter = 1 };
        CharacterAppearanceMapping otherHost = Guest(SessionGame.Ff7, SessionGame.Ff9);
        using GuestInventory inventory = GuestInventory.Open(options, save, actor, [actor, target, otherHost]);
        GuestInventory.Entry[] targets = Assert.Single(Choices(inventory, GuestInventorySection.Magic)).Open();
        Assert.Equal(3, targets.Length);
        GuestInventory.Entry group = targets.Single(entry => entry.Title == "All guests");
        CombinedSessionSave changed = group.Commit(save);
        inventory.Refresh(changed);
        Assert.Throws<InvalidOperationException>(() => group.Commit(changed));
        Ff9Session result = Ff9Session.Restore(resources, RoundTrip(changed).Ff9Payload!, retainEffectGraphics: false);
        Assert.True(result.Progress.Party.Members[1].Hp > 1);
        Assert.True(result.Progress.Party.Members[2].Hp > 1);
        Assert.Equal(1, result.Progress.Party.Members[0].Hp);
        Assert.Equal(caster.Mp - FieldMagic.Cost(home.Catalog.Abilities[spell], home.HighSpellCost), result.Progress.Party.Members[2].Mp);
        Assert.NotEqual(home.Progress.Random.State, result.Progress.Random.State);
        Assert.Equal(home.Progress.Party.Slots, result.Progress.Party.Slots);
    }

    [Fact]
    public void NineRestoresNativeItemChargesAndReturnsRemovedEquipment()
    {
        string? path = Environment.GetEnvironmentVariable("MEMORIA_FF9_GAME_DIR");
        Assert.SkipUnless(Directory.Exists(path), "Select installed FFIX resources.");
        LaunchOptions options = CrossoverWorldSwitchMenuTests.InstalledOptions() with { Ff9GameDirectory = path };
        using Ff9Resources resources = new(path!);
        Ff9Session home = Ff9Session.NewGame(resources, retainEffectGraphics: false);
        PartyMember member = home.Progress.Party.Members[1];
        member.Hp = 1;
        int item = Enumerable.Range(0, home.Catalog.Items.Length).First(id => PartyMenu.CanUseItem(id, home.Catalog, member));
        home.Progress.AddItem(item, 2);
        int count = home.Progress.ItemCount(item);
        CombinedSessionSave save = new() { ActiveGame = SessionGame.Ff9, Ff9Payload = home.Capture() };
        CharacterAppearanceMapping actor = Guest(SessionGame.Ff7, SessionGame.Ff9, 1);
        using GuestInventory inventory = GuestInventory.Open(options, save, actor, [actor]);
        GuestInventory.Entry potion = Choices(inventory, GuestInventorySection.Items).Single(entry => entry.Title == home.Progress.ItemName(resources, item));
        CombinedSessionSave healed = RoundTrip(potion.Commit(save));
        Ff9Session restored = Ff9Session.Restore(resources, healed.Ff9Payload!, retainEffectGraphics: false);
        Assert.Equal(count - 1, restored.Progress.ItemCount(item));
        Assert.True(restored.Progress.Party.Members[1].Hp > 1);
        Assert.Equal(1, Ff9Session.Restore(resources, save.Ff9Payload!, retainEffectGraphics: false).Progress.Party.Members[1].Hp);
        Assert.Equal(home.Progress.Party.Slots, restored.Progress.Party.Slots);
        using GuestInventory updated = GuestInventory.Open(options, healed, actor, [actor]);
        int slot = Enumerable.Range(1, member.Equipment.Length - 1).First(index => member.Equipment[index] != byte.MaxValue);
        int gear = member.Equipment[slot];
        GuestInventory.Entry remove = Choices(updated, GuestInventorySection.Equipment)[slot].Open().Single(entry => entry.Title == "Remove");
        CombinedSessionSave edited = RoundTrip(remove.Commit(healed));
        Ff9Session resumed = Ff9Session.Restore(resources, edited.Ff9Payload!, retainEffectGraphics: false);
        Assert.Equal(byte.MaxValue, resumed.Progress.Party.Members[1].Equipment[slot]);
        Assert.Equal(restored.Progress.ItemCount(gear) + 1, resumed.Progress.ItemCount(gear));
    }
}

[Collection("GPU rendering")]
public sealed class CrossWorldGuestInventoryTests
{
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ConfirmIsReversibleUntilTheCrossWorldPartyIsApplied(bool apply)
    {
        string? vii = Environment.GetEnvironmentVariable("MEMORIA_FF7_GAME_DIR");
        string? ix = Environment.GetEnvironmentVariable("MEMORIA_FF9_GAME_DIR");
        Assert.SkipUnless(Directory.Exists(vii) && Directory.Exists(ix), "Select installed FFVII and FFIX resources.");
        LaunchOptions options = CrossoverWorldSwitchMenuTests.InstalledOptions() with { Ff7GameDirectory = vii, Ff9GameDirectory = ix };
        Ff7Installation installation = Ff7Installation.Discover(vii!);
        using Ff7Session home = Ff7Session.NewGame(installation);
        Ff7SessionSave initial = home.Capture();
        CrossoverFf7Guest hero = new(installation, initial, 0);
        Ff7SessionSave wounded = hero.Apply(initial, 1, hero.Stats.MagicPoints, 0, 0);
        wounded = wounded with { Progress = wounded.Progress with { Inventory = [new(0, 2)] } };
        using Ff9Resources resources = new(ix!);
        CombinedSessionSave source = new()
        {
            ActiveGame = SessionGame.Ff9,
            Ff9Payload = Ff9Session.NewGame(resources, retainEffectGraphics: false).Capture(),
            Ff7 = wounded,
            Mappings = CharacterMappingAssociations.Assign([], SessionGame.Ff9, 0, SessionGame.Ff7, 0)
        };
        CombinedSessionSave? accepted = null;
        bool canceled = false;
        using GpuTestDevice device = new();
        using SpriteBatch batch = new(device.Device);
        using RenderTarget2D screen = device.CreateTarget(960, 720);
        device.Device.SetRenderTarget(screen);
        using CrossWorldMenu menu = new(device.Device, options, source, default, result => accepted = result, () => canceled = true, starting: true);
        menu.Apply(MenuInput.PageDown);
        menu.Apply(MenuInput.Up);
        menu.Apply(MenuInput.Confirm);
        menu.Draw(batch, screen.Bounds, "Arial");
        menu.Apply(MenuInput.Confirm);
        menu.Apply(MenuInput.Confirm);
        menu.Apply(MenuInput.Confirm);
        menu.Draw(batch, screen.Bounds, "Arial");
        menu.Apply(MenuInput.Cancel);
        menu.Apply(MenuInput.Confirm);
        if (apply)
        {
            MouseState confirm = new(600, 545, 0, ButtonState.Pressed, ButtonState.Released, ButtonState.Released, ButtonState.Released, ButtonState.Released);
            menu.Update(default, confirm, screen.Bounds, false);
        }
        else
        {
            menu.Apply(MenuInput.Confirm);
        }
        menu.Apply(MenuInput.Cancel);
        menu.Apply(MenuInput.Cancel);
        Assert.Null(accepted);
        Assert.False(canceled);
        if (apply)
        {
            menu.Apply(MenuInput.PageDown);
            menu.Apply(MenuInput.Confirm);
            Assert.True(SpinWait.SpinUntil(() =>
            {
                menu.Update(default, default, screen.Bounds, false);
                return accepted != null;
            }, TimeSpan.FromSeconds(30)));
            Assert.NotNull(accepted);
            Assert.Equal(1, Assert.Single(accepted.Ff7!.Progress.Inventory).Quantity);
            Assert.True(new CrossoverFf7Guest(installation, accepted.Ff7, 0).Stats.HitPoints > 1);
            Assert.Equal(source.Ff9Payload, accepted.Ff9Payload);
            Assert.Equal(source.Mappings, accepted.Mappings);
        }
        else
        {
            menu.Apply(MenuInput.Cancel);
            Assert.True(canceled);
            Assert.Null(accepted);
        }
        device.Device.SetRenderTarget(null);
        Assert.Equal(1, new CrossoverFf7Guest(installation, source.Ff7, 0).Stats.HitPoints);
        Assert.Equal(2, Assert.Single(source.Ff7.Progress.Inventory).Quantity);
    }
}
