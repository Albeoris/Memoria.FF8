using System.Buffers.Binary;
using Memoria.Battle;
using Memoria.FF7.Resources;
using Memoria.FF7.Runtime;
using Memoria.FF8.Assets;
using Memoria.FF8.Events;
using Memoria.FF8.GameUi;
using Memoria.FF8.Runtime;
using Memoria.FF9.Resources;
using Memoria.FF9.Runtime;

namespace Memoria.FF8.App.Tests;

public sealed class CrossRecoveryGuestInventoryTests
{
    [Fact]
    public void RecoveryRejectsDamageNoEffectRepeatedChargesAndIneligibleTargets()
    {
        FieldRecovery target = new(new(50, 100, 0, 20, 7));
        Assert.False(target.Stage(50));
        Assert.False(target.Stage(48, 10));
        Assert.False(target.Stage(101));
        Assert.False(target.Stage(50, 22));
        Assert.True(target.Stage(50, 10));
        Assert.False(target.Stage(100, 20));
        Assert.Equal(10, target.Result!.Value.Mp);
        Assert.False(new FieldRecovery(new(0, 100, 0, 20, 7)).Stage(0, 1));
        Assert.False(new FieldRecovery(new(1, 100, 0, 20, 7, false)).Stage(20));
        Assert.Throws<InvalidDataException>(() => new FieldRecovery(new(101, 100, 0, 0, 0)));
    }

    [Fact]
    public void MixedGroupUsesOneNativeDebitAndStatusHealingKeepsUnmappedBits()
    {
        string? viii = Environment.GetEnvironmentVariable("MEMORIA_FF8_GAME_DIR");
        string? ix = Environment.GetEnvironmentVariable("MEMORIA_FF9_GAME_DIR");
        Assert.SkipUnless(Directory.Exists(viii) && Directory.Exists(ix), "Select installed FFVIII and FFIX resources.");
        LaunchOptions options = CrossoverWorldSwitchMenuTests.InstalledOptions() with { GameDirectory = viii!, Ff9GameDirectory = ix };
        using GameAssets assets = new(viii!);
        LiveMenuCatalog catalog = LiveMenuCatalog.ReadInstalled(assets);
        GameplaySaveComponentDocument document = GameplaySaveSessionLoaderTests.Document(assets, world: false);
        NativeCharacterVitals vitals = document.RestoreCharacterVitals(assets.ReadNewGameCharacterVitals()).WithMemberFlags(1, true).WithSavedHitPoints(0, 1).WithSavedHitPoints(1, 1);
        vitals.Records[0] = vitals.Records[0] with { Status = 0x88 };
        NativeInputConfiguration input = assets.ReadNewGameInputConfiguration();
        RecoveryTarget blind = new(100, 100, 20, 20, 10, Conditions: CombatCondition.Blind);
        int multi = Enumerable.Range(1, 255).First(id => catalog.FieldItem(id)?.CanRecover(id, vitals, input, new(1, 100, 0, 0, 10), all: true) == true);
        int eye = Enumerable.Range(1, 255).First(id => catalog.FieldItem(id)?.CanRecover(id, vitals, input, blind) == true);
        NativeEconomy stock = document.Economy.Restore(assets.ReadNewGameEconomy()).AddItem(multi, 2, out _).AddItem(eye, 2, out _);
        document = document with { Characters = GameplaySaveCharacters.Capture(vitals), Economy = GameplaySaveEconomy.Capture(stock) };
        using Ff9Resources resources = new(ix!);
        Ff9Session home = Ff9Session.NewGame(resources, retainEffectGraphics: false);
        PartyMember caster = home.Progress.Party.Members[2];
        caster.Mp = caster.MaxMp;
        caster.Hp = 1;
        home.Progress.Party.Members[1].Hp = 1;
        home.Progress.Party.Members[1].Status = (int)(BattleCondition.Blind | BattleCondition.Virus);
        int spell = Enumerable.Range(0, home.Catalog.Abilities.Length).First(id =>
        {
            var action = home.Catalog.Abilities[id];
            return FieldMagic.CanCast(caster, action, home.HighSpellCost) && FieldMagic.CanSplit(action) && FieldMagic.CanTarget(home.Catalog, action, caster);
        });
        caster.Abilities = [spell];
        int drops = Enumerable.Range(0, home.Catalog.Items.Length).First(id => PartyMenu.CanRecover(id, home.Catalog, blind));
        home.Progress.AddItem(drops, 2);
        CombinedSessionSave original = CrossoverSaveAdapter.WithFf8(new()
        {
            ActiveGame = SessionGame.Ff9,
            Ff9Payload = home.Capture()
        }, document);

        GuestInventory Open(SessionGame owner, params int[] others)
        {
            SessionGame target = owner == SessionGame.Ff8 ? SessionGame.Ff9 : SessionGame.Ff8;
            CharacterAppearanceMapping actor = new(SessionGame.Ff7, 0, owner, owner == SessionGame.Ff9 ? 2 : 0, CharacterMappingAssociations.GuestProfile);
            return GuestInventory.Open(options, original, actor, [actor, .. others.Select((id, i) => actor with { StoryCharacter = i + 1, AppearanceGame = target, AppearanceCharacter = id })]);
        }

        static GuestInventory.Entry[] Select(GuestInventory owner, bool all)
        {
            GuestInventory.Entry[] recipients = owner.Sections().Single(section => section.Section == GuestInventorySection.Recovery).Open();
            return (all ? recipients.Single(row => row.Title == "All guests") : recipients[0]).Open();
        }

        Ff9Session Nine(CombinedSessionSave state) => Ff9Session.Restore(resources, state.Ff9Payload!, retainEffectGraphics: false);
        NativeCharacterVitals Eight(CombinedSessionSave state) => CrossoverSaveAdapter.ReadFf8(state).RestoreCharacterVitals(assets.ReadNewGameCharacterVitals());
        int Count(CombinedSessionSave state, int id) => CrossoverSaveAdapter.ReadFf8(state).Economy.Restore(assets.ReadNewGameEconomy()).Items.Single(item => item.ItemId == id).Count;

        using (GuestInventory owner = Open(SessionGame.Ff8, 1, 2))
        {
            GuestInventory.Entry item = Select(owner, true).Single(entry => entry.Title == catalog.ItemName(multi));
            CombinedSessionSave healed = item.Commit(original);
            Assert.Equal(Count(original, multi) - 1, Count(healed, multi));
            Assert.True(Eight(healed).Records[0].HitPoints.Minimum > 1);
            Assert.Equal(1, Eight(healed).Records[1].HitPoints.Minimum);
            Ff9Session result = Nine(healed);
            Assert.True(result.Progress.Party.Members[1].Hp > 1);
            Assert.True(result.Progress.Party.Members[2].Hp > 1);
            Assert.Throws<InvalidOperationException>(() => item.Commit(original));
        }
        using (GuestInventory owner = Open(SessionGame.Ff9, 0, 1))
        {
            GuestInventory.Entry magic = Select(owner, true).Single(entry => entry.Title == home.SpellName(spell));
            CombinedSessionSave healed = magic.Commit(original);
            Assert.True(Eight(healed).Records[0].HitPoints.Minimum > 1);
            Assert.True(Eight(healed).Records[1].HitPoints.Minimum > 1);
            PartyMember restored = Nine(healed).Progress.Party.Members[2];
            Assert.True(restored.Hp > 1);
            Assert.Equal(caster.Mp - FieldMagic.Cost(home.Catalog.Abilities[spell], home.HighSpellCost), restored.Mp);
            Assert.Equal(1, Nine(healed).Progress.Party.Members[1].Hp);
        }
        using (GuestInventory owner = Open(SessionGame.Ff8, 1))
        {
            GuestInventory.Entry remedy = Select(owner, false).Single(entry => entry.Title == catalog.ItemName(eye));
            CombinedSessionSave cured = remedy.Commit(original);
            Assert.Equal(Count(original, eye) - 1, Count(cured, eye));
            Assert.Equal((int)BattleCondition.Virus, Nine(cured).Progress.Party.Members[1].Status);
        }
        using (GuestInventory owner = Open(SessionGame.Ff9, 0))
        {
            GuestInventory.Entry remedy = Select(owner, false).Single(entry => entry.Title == home.Progress.ItemName(resources, drops));
            CombinedSessionSave cured = remedy.Commit(original);
            Assert.Equal(home.Progress.ItemCount(drops) - 1, Nine(cured).Progress.ItemCount(drops));
            Assert.Equal(0x80, Eight(cured).Records[0].Status);
            Assert.Equal(0x88, Eight(original).Records[0].Status);
        }
    }

    [Fact]
    public void SixDirectionsUseThePayerAndOnlyPublishTheSelectedRecipientsVitals()
    {
        string? vii = Environment.GetEnvironmentVariable("MEMORIA_FF7_GAME_DIR");
        string? viii = Environment.GetEnvironmentVariable("MEMORIA_FF8_GAME_DIR");
        string? ix = Environment.GetEnvironmentVariable("MEMORIA_FF9_GAME_DIR");
        Assert.SkipUnless(Directory.Exists(vii) && Directory.Exists(viii) && Directory.Exists(ix), "Select installed FFVII, FFVIII and FFIX resources.");
        LaunchOptions options = CrossoverWorldSwitchMenuTests.InstalledOptions() with { Ff7GameDirectory = vii, GameDirectory = viii!, Ff9GameDirectory = ix };
        Ff7Installation installation = Ff7Installation.Discover(vii!);
        using Ff7Session seven = Ff7Session.NewGame(installation);
        Ff7SessionSave initial = seven.Capture();
        int restore = installation.KernelText.MateriaNames.ToList().IndexOf("Restore");
        Assert.True(restore >= 0);
        BinaryPrimitives.WriteUInt32LittleEndian(initial.Progress.Characters.Single(character => character.Id == 0).NativeRecord.AsSpan(64), checked((uint)restore));
        CrossoverFf7Guest hero = new(installation, initial, 0);
        Ff7SessionSave sevenSave = hero.Apply(initial, 1, hero.Stats.MagicPoints, 0, 0);
        sevenSave = sevenSave with { Progress = sevenSave.Progress with { Inventory = [new(0, 2), new(3, 2), new(7, 2)] } };
        using GameAssets assets = new(viii!);
        LiveMenuCatalog catalog = LiveMenuCatalog.ReadInstalled(assets);
        int cure = Enumerable.Range(1, 56).Single(id => catalog.MagicName(id) == "Cure");
        GameplaySaveComponentDocument document = GameplaySaveSessionLoaderTests.Document(assets, world: false);
        NativeCharacterVitals vitals = document.RestoreCharacterVitals(assets.ReadNewGameCharacterVitals()).WithSavedHitPoints(0, 1).ChangeMagicStock(0, cure, 4, MagicOperationReason.ScriptReward, out _);
        document = document with { Characters = GameplaySaveCharacters.Capture(vitals) };
        NativeInputConfiguration input = assets.ReadNewGameInputConfiguration();
        NativeInputConfiguration sealedMenu = input with { Options = input.Options | (uint)(NativeCommandSeal.Item | NativeCommandSeal.Magic) << 24 };
        NativeEconomy economy = document.Economy.Restore(assets.ReadNewGameEconomy());
        NativeFieldItem potionEight = catalog.FieldItem(economy.Items[0].ItemId)!;
        FieldRecovery sealedTarget = new(new(1, 200, 0, 0, 10));
        Assert.Same(economy, potionEight.Recover(economy.Items[0].ItemId, vitals, economy, sealedMenu, sealedTarget));
        Assert.Same(vitals, NativeMagicMenuInput.ApplyRecovery(vitals, 0, cure, sealedTarget, null, _ => throw new InvalidOperationException("Sealed magic reached a caster."), sealedMenu, catalog.IsFieldMagic));
        Assert.Null(sealedTarget.Result);
        Assert.Same(economy, potionEight.Recover(economy.Items[0].ItemId, vitals, economy, input, new FieldRecovery(new(200, 200, 1, 20, 10))));
        using Ff9Resources resources = new(ix!);
        Ff9Session nine = Ff9Session.NewGame(resources, retainEffectGraphics: false);
        PartyMember caster = nine.Progress.Party.Members[2];
        caster.Mp = caster.MaxMp;
        caster.Hp = 1;
        int spell = Enumerable.Range(0, nine.Catalog.Abilities.Length).First(id =>
        {
            var action = nine.Catalog.Abilities[id];
            return FieldMagic.CanCast(caster, action, nine.HighSpellCost) && FieldMagic.CanTarget(nine.Catalog, action, caster);
        });
        caster.Abilities = [spell];
        int potion = Enumerable.Range(0, nine.Catalog.Items.Length).First(id => PartyMenu.CanUseItem(id, nine.Catalog, caster));
        nine.Progress.AddItem(potion, 2);
        ulong random = nine.Progress.Random.State;
        int stock = nine.Progress.ItemCount(potion);
        int mp = caster.Mp;
        FieldRecovery full = new(new(200, 200, 20, 20, 10));
        Assert.False(nine.RecoverWithItem(2, potion, full));
        Assert.False(nine.RecoverWithMagic(2, spell, full));
        Assert.Equal(stock, nine.Progress.ItemCount(potion));
        Assert.Equal(mp, caster.Mp);
        Assert.Equal(random, nine.Progress.Random.State);
        CombinedSessionSave baseline = CrossoverSaveAdapter.WithFf8(new()
        {
            ActiveGame = SessionGame.Ff7,
            Ff7 = sevenSave,
            Ff9Payload = nine.Capture()
        }, document);

        GuestInventory Open(SessionGame owner, SessionGame target, CombinedSessionSave source)
        {
            SessionGame host = Enum.GetValues<SessionGame>().Single(game => game != owner && game != target);
            CharacterAppearanceMapping actor = new(host, 0, owner, owner == SessionGame.Ff9 ? 2 : 0, CharacterMappingAssociations.GuestProfile);
            CharacterAppearanceMapping receiver = new(host, 1, target, target == SessionGame.Ff9 ? 2 : 0, CharacterMappingAssociations.GuestProfile);
            return GuestInventory.Open(options, source, actor, [actor, receiver]);
        }

        static GuestInventory.Entry[] Actions(GuestInventory owner)
        {
            GuestInventory.Entry section = owner.Sections().Single(section => section.Section == GuestInventorySection.Recovery);
            return section.Open().First().Open();
        }

        static CombinedSessionSave Execute(GuestInventory owner, string title, CombinedSessionSave source)
        {
            GuestInventory.Entry action = Actions(owner).Single(entry => entry.Title == title);
            Assert.Null(action.Unavailable);
            Assert.Throws<InvalidOperationException>(() => action.Commit(source with { }));
            CombinedSessionSave result = action.Commit(source);
            Assert.Throws<InvalidOperationException>(() => action.Commit(source));
            using MemoryStream stream = new();
            CombinedSessionCodec.Write(stream, result);
            stream.Position = 0;
            CombinedSessionSave restored = CombinedSessionCodec.Read(stream);
            Assert.Equal(result.ActiveGame, restored.ActiveGame);
            owner.Refresh(result);
            return result;
        }

        Ff9Session Nine(CombinedSessionSave source) => Ff9Session.Restore(resources, source.Ff9Payload!, retainEffectGraphics: false);
        Ff7CharacterSheetStats Seven(CombinedSessionSave source) => new CrossoverFf7Guest(installation, source.Ff7!, 0).Stats;
        NativeCharacterVitals Eight(CombinedSessionSave source) => CrossoverSaveAdapter.ReadFf8(source).RestoreCharacterVitals(assets.ReadNewGameCharacterVitals());

        using (GuestInventory owner = Open(SessionGame.Ff7, SessionGame.Ff8, baseline))
        {
            CombinedSessionSave result = Execute(owner, "Cure", baseline);
            Assert.True(Eight(result).Records[0].HitPoints.Minimum > 1);
            Assert.True(Seven(result).MagicPoints < Seven(baseline).MagicPoints);
            Assert.Equal(1, Seven(result).HitPoints);
            Assert.Equal(baseline.Ff9Payload, result.Ff9Payload);
        }
        using (GuestInventory owner = Open(SessionGame.Ff8, SessionGame.Ff7, baseline))
        {
            CombinedSessionSave result = Execute(owner, "Cure", baseline);
            Assert.True(Seven(result).HitPoints > 1);
            Assert.Equal(Seven(baseline).MagicPoints, Seven(result).MagicPoints);
            Assert.Equal(vitals.GetMagicCount(0, cure) - 1, Eight(result).GetMagicCount(0, cure));
            Assert.Equal(1, Eight(result).Records[0].HitPoints.Minimum);
        }
        using (GuestInventory owner = Open(SessionGame.Ff9, SessionGame.Ff8, baseline))
        {
            CombinedSessionSave result = Execute(owner, nine.SpellName(spell), baseline);
            Assert.True(Eight(result).Records[0].HitPoints.Minimum > 1);
            Assert.Equal(caster.Mp - FieldMagic.Cost(nine.Catalog.Abilities[spell], nine.HighSpellCost), Nine(result).Progress.Party.Members[2].Mp);
            Assert.NotEqual(nine.Progress.Random.State, Nine(result).Progress.Random.State);
            Assert.Equal(nine.Progress.Random.State, Nine(baseline).Progress.Random.State);
        }
        using (GuestInventory owner = Open(SessionGame.Ff8, SessionGame.Ff9, baseline))
        {
            CombinedSessionSave result = Execute(owner, "Potion", baseline);
            Assert.True(Nine(result).Progress.Party.Members[2].Hp > 1);
            Assert.Equal(6, CrossoverSaveAdapter.ReadFf8(result).Economy.Restore(assets.ReadNewGameEconomy()).Items[0].Count);
        }
        NativeCharacterVitals veteran = vitals.DeepCopy();
        veteran.Records[0] = veteran.Records[0] with { Experience = 99000 };
        ushort nativeMaximum = veteran.GetMagicMaximumHitPoints(0);
        CombinedSessionSave fullEight = CrossoverSaveAdapter.WithFf8(baseline, document with { Characters = GameplaySaveCharacters.Capture(veteran.WithSavedHitPoints(0, nativeMaximum)) });
        using (GuestInventory owner = Open(SessionGame.Ff8, SessionGame.Ff9, fullEight))
        {
            CombinedSessionSave paid = Execute(owner, "Potion", fullEight);
            Assert.Equal(nativeMaximum, Eight(paid).Records[0].HitPoints.Minimum);
        }
        Ff7GuestBalance rules = Ff7Scene.ReadGuestInventoryBalance(options, installation.Language);
        CrossoverGuestBalance balance = new(seven, () => rules, () => null);
        NativeCharacterVitals projected = veteran with { Definitions = veteran.Definitions with { StatPolicies = balance.Resolve([new(1, 0)]) } };
        ushort maximum = projected.GetMagicMaximumHitPoints(0);
        Assert.True(maximum < nativeMaximum);
        CombinedSessionSave wounded = CrossoverSaveAdapter.WithFf8(baseline, document with { Characters = GameplaySaveCharacters.Capture(veteran.WithSavedHitPoints(0, maximum - 1)) });
        using (GuestInventory owner = Open(SessionGame.Ff9, SessionGame.Ff8, wounded))
        {
            CombinedSessionSave result = Execute(owner, nine.SpellName(spell), wounded);
            Assert.Equal(maximum, Eight(result).Records[0].HitPoints.Minimum);
            Assert.NotNull(Assert.Single(Actions(owner)).Unavailable);
            Assert.Equal(caster.Mp - FieldMagic.Cost(nine.Catalog.Abilities[spell], nine.HighSpellCost), Nine(result).Progress.Party.Members[2].Mp);
        }
        using (GuestInventory owner = Open(SessionGame.Ff9, SessionGame.Ff7, baseline))
        {
            CombinedSessionSave result = Execute(owner, nine.Progress.ItemName(resources, potion), baseline);
            Assert.True(Seven(result).HitPoints > 1);
            Assert.Equal(nine.Progress.ItemCount(potion) - 1, Nine(result).Progress.ItemCount(potion));
        }
        caster.Mp = 0;
        caster.Hp = 0;
        CombinedSessionSave down = baseline with { Ff9Payload = nine.Capture() };
        using (GuestInventory owner = Open(SessionGame.Ff7, SessionGame.Ff9, down))
        {
            GuestInventory.Entry blocked = Actions(owner).Single(entry => entry.Title == "Potion");
            Assert.NotNull(blocked.Unavailable);
            Assert.Throws<InvalidOperationException>(() => blocked.Commit(down));
            CombinedSessionSave revived = Execute(owner, "Phoenix Down", down);
            Assert.Equal(caster.MaxHp / 4, Nine(revived).Progress.Party.Members[2].Hp);
            Assert.Equal(1, revived.Ff7!.Progress.Inventory.Single(item => item.ItemId == 7).Quantity);
            CombinedSessionSave charged = Execute(owner, "Ether", revived);
            Assert.True(Nine(charged).Progress.Party.Members[2].Mp > 0);
            Assert.Equal(1, charged.Ff7!.Progress.Inventory.Single(item => item.ItemId == 3).Quantity);
            Assert.Equal(0, Nine(down).Progress.Party.Members[2].Mp);
            Assert.Equal(0, Nine(down).Progress.Party.Members[2].Hp);
        }
        GuestInventory canceled = Open(SessionGame.Ff7, SessionGame.Ff9, down);
        GuestInventory.Entry pending = Actions(canceled).Single(entry => entry.Title == "Phoenix Down");
        canceled.Dispose();
        Assert.Throws<ObjectDisposedException>(() => pending.Commit(down));
        Assert.Equal(2, down.Ff7!.Progress.Inventory.Single(item => item.ItemId == 7).Quantity);
        Assert.Equal(0, Nine(down).Progress.Party.Members[2].Hp);
        Assert.Equal(1, Seven(baseline).HitPoints);
        Assert.Equal(1, Eight(baseline).Records[0].HitPoints.Minimum);
        Assert.Equal(1, Nine(baseline).Progress.Party.Members[2].Hp);
    }
}
