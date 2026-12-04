using System.Collections.Immutable;
using Memoria.FF7.Runtime;
using Memoria.FF8.Assets;
using Memoria.FF8.GameUi;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.App.Tests;

public sealed class CrossoverGuestStatusTests
{
    [Fact]
    public void GuestStatusUsesOriginJunctionsLoadoutAndConditionsAndRefreshesWithItsInputs()
    {
        string? root = Environment.GetEnvironmentVariable("MEMORIA_FF8_GAME_DIR");
        Assert.SkipUnless(!string.IsNullOrWhiteSpace(root), "Select installed original FFVIII resources.");
        using GameAssets assets = new(root!);
        LiveMenuCatalog catalog = LiveMenuCatalog.ReadInstalled(assets);
        GameplaySaveComponentDocument document = GameplaySaveSessionLoaderTests.Document(assets, world: false);
        NativeCharacterVitals vitals = document.RestoreCharacterVitals(assets.ReadNewGameCharacterVitals());
        const int cure = 21;
        const int equippedWeapon = 3;
        const int storyCharacter = 7;
        vitals = vitals.ChangeMagicStock(0, cure, 80 - vitals.GetMagicCount(0, cure), MagicOperationReason.ScriptReward, out _);
        NativeCharacterVital saved = vitals.Records[0];
        byte[] junctions = saved.Junction.MagicJunctions.ToArray();
        junctions[0] = cure;
        vitals.Records[0] = saved with { Status = 2, Experience = 4000, Weapon = 0, Junction = saved.Junction with { Commands = 22, MagicJunctions = junctions } };
        document = document with
        {
            Characters = GameplaySaveCharacters.Capture(vitals),
            BattleLoadouts = new() { Characters = ImmutableSortedDictionary<int, BattleCharacterLoadoutOverride>.Empty.Add(0, new() { WeaponId = equippedWeapon }) }
        };
        CombinedSessionSave envelope = CrossoverSaveAdapter.WithFf8(new() { ActiveGame = SessionGame.Ff8, MixedCombat = new(storyCharacter, 0) }, document);
        byte[] unchanged = envelope.Ff8Payload!.ToArray();
        CrossoverSuspendedGuestState owner = new(envelope);
        CrossoverGuestFieldVitals guest = new(owner, envelope.GetMixedCombatBindings(), assets.ReadNewGameCharacterVitals);

        CrossoverGuestStatus status = Assert.IsType<CrossoverGuestStatus>(guest.ReadStatus(storyCharacter, assets, catalog, (_, text) => text, "en"));
        Assert.Equal(catalog.WeaponName(equippedWeapon), status.Weapon);
        Assert.Equal(new[] { Assert.IsType<string>(catalog.CommandName(1)), Assert.IsType<string>(catalog.AbilityName(22)) }, status.Commands);
        Assert.Equal("Poison", Assert.Single(status.Conditions));
        Assert.Equal(LiveMenuData.ExperienceToNextLevel(4000, vitals.Definitions.Characters[0], vitals.MaximumCharacterLevel), status.RemainingExperience);
        BattleNativePlayerStatRules rules = catalog.ReadStatRules(vitals, 0, equippedWeapon);
        BattleNativePlayerStatistics expected = rules.Project(vitals.GetMagicInventory(0), vitals.Records[0].Growth);
        Assert.Equal((int)expected.MaximumHp, status.Statistics["HP"]);
        Assert.Equal(expected.Strength, status.Statistics["Str"]);
        Assert.Equal(expected.Hit, status.Statistics["Hit"]);
        Assert.DoesNotContain("MP", status.Statistics.Keys);
        Assert.Equal(unchanged, owner.Capture(envelope).Ff8Payload);
        Assert.Equal(0, owner.Revision);
        Assert.Null(guest.ReadStatus(0, assets, catalog, (_, text) => text, "en"));
        Assert.Same(status, guest.ReadStatus(storyCharacter, assets, catalog, (_, text) => text, "en"));
        GameplaySaveComponentDocument current = owner.Read();
        owner.Commit(owner.Revision, current with { Economy = current.Economy with { Gil = current.Economy.Gil + 1 } });
        Assert.Same(status, guest.ReadStatus(storyCharacter, assets, catalog, (_, text) => text, "en"));

        CrossoverGuestStatus localized = Assert.IsType<CrossoverGuestStatus>(guest.ReadStatus(storyCharacter, assets, catalog, (key, text) => key == "battle.status.poison" ? "Gift" : text, "de"));
        Assert.Equal("Gift", Assert.Single(localized.Conditions));
        owner.Commit(owner.Revision, owner.Read() with { BattleLoadouts = null });
        CrossoverGuestStatus unequipped = Assert.IsType<CrossoverGuestStatus>(guest.ReadStatus(storyCharacter, assets, catalog, (key, text) => key == "battle.status.poison" ? "Gift" : text, "de"));
        Assert.NotSame(localized, unequipped);
        Assert.Equal(catalog.WeaponName(0), unequipped.Weapon);
        vitals.Records[0] = vitals.Records[0] with { Experience = NativeStatDefinitions.ExperienceForLevel(vitals.MaximumCharacterLevel, vitals.Definitions.Characters[0]) };
        owner.Commit(owner.Revision, owner.Read() with { Characters = GameplaySaveCharacters.Capture(vitals) });
        CrossoverGuestStatus capped = Assert.IsType<CrossoverGuestStatus>(guest.ReadStatus(storyCharacter, assets, catalog, (key, text) => key == "battle.status.poison" ? "Gift" : text, "de"));
        Assert.NotSame(unequipped, capped);
        Assert.Equal(catalog.WeaponName(0), capped.Weapon);
        Assert.Null(capped.RemainingExperience);
        CrossoverGuestFieldVitals rebound = new(owner, [new(6, 0)], assets.ReadNewGameCharacterVitals);
        Assert.Null(rebound.ReadStatus(storyCharacter, assets, catalog, (_, text) => text, "en"));
        Assert.NotNull(rebound.ReadStatus(6, assets, catalog, (_, text) => text, "en"));
    }
}
