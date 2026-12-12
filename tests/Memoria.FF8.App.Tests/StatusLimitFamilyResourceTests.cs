using System.Text.Json;
using Memoria.FF8.Assets;
using Memoria.FF8.GameUi;
using Memoria.FF8.Runtime;
using Memoria.FF8.Ui;

namespace Memoria.FF8.App.Tests;

public sealed class StatusLimitFamilyResourceTests
{
    public static IEnumerable<object[]> Families => StatusLimitFamilyTests.Families;

    [Theory]
    [MemberData(nameof(Families))]
    public void EquipmentApplySaveReopenAndStatusUseTheSameAssignedFamilyAsBattle(BattleLimitFamily family, string route)
    {
        string game = TestResources.GameDirectory;
        Assert.SkipUnless(Directory.Exists(game), "Installed native menu resources are required.");
        using GameAssets assets = new(game);
        using BattleAssets battleAssets = new(game);
        LiveMenuCatalog catalog = LiveMenuCatalog.ReadInstalled(assets);
        int receiver = BattleLimitFamilyRules.SourceCharacter(family) == 0 ? 3 : 0;
        GameSession session = new(new GameState
        {
            Scene = SceneKind.Field,
            FieldId = 74,
            CharacterVitals = assets.ReadNewGameCharacterVitals().WithMemberFlags(receiver, true).Rest(),
            LimitProgress = assets.ReadNewGameLimitProgress() with { BlueMagicFlags = ushort.MaxValue, DuelFlags = ushort.MaxValue, AngeloFlags = byte.MaxValue, PetPalsFlags = byte.MaxValue, SpecialMagicFlags = 0x3F, Options978 = 0 },
            ShotAvailability = assets.ReadNewGameShotAvailability() with { Flags770 = byte.MaxValue },
            SavedBattleFlags = new(NativeInputConfiguration.OriginalInitHash, 0x20),
            Economy = assets.ReadNewGameEconomy()
        });
        MenuController menu = new(() => LiveMenuData.Build(session.State, catalog: catalog));
        BattleLoadoutDefaults[] defaults = [new(receiver, session.CharacterVitals!.GetBattleWeapon(receiver), BattleLimitFamilyRules.NativeFamilies(receiver))];
        BattleLoadoutEditorWeapon[] weapons = battleAssets.WeaponDefinitions.Select(weapon => new BattleLoadoutEditorWeapon(weapon.Id, weapon.Name, weapon.CharacterId, battleAssets.ReadWeaponProfile(weapon.Id).Capabilities, weapon.Tier)).ToArray();
        menu.ConnectBattleLoadoutEditor(() => new(session.CreateBattleLoadoutDraft(defaults), [new(receiver, "Renamed receiver")], weapons), draft => session.ApplyBattleLoadoutDraft(draft), () => session.BattleLoadoutMutationUnavailableReason);
        string receiverId = $"character-{receiver}";
        menu.Open("status");
        menu.Execute(new("select-character", receiverId));
        OpenEditor();
        foreach (BattleLimitFamily original in defaults[0].LimitFamilies)
        {
            Select("limit-" + original);
        }
        Select("limit-" + family);
        menu.Navigate(MenuInput.Cancel);
        Assert.Equal(new[] { family }, session.State.BattleLoadouts!.Get(receiver)!.LimitFamilies);
        AssertStatus([family]);
        session = new(JsonSerializer.Deserialize<GameState>(JsonSerializer.Serialize(session.State))!);
        AssertStatus([family]);
        BattleLimitFamily second = family == BattleLimitFamily.Duel ? BattleLimitFamily.BlueMagic : BattleLimitFamily.Duel;
        OpenEditor();
        Select("limit-" + second);
        menu.Navigate(MenuInput.Cancel);
        AssertStatus([family, second]);
        OpenEditor();
        Select("limit-" + family);
        menu.Navigate(MenuInput.Cancel);
        AssertStatus([second]);
        OpenEditor();
        Select("limit-" + family);
        menu.Navigate(MenuInput.Cancel);
        AssertStatus([family, second]);

        void OpenEditor()
        {
            menu.Open("debug-battle");
            Select("weapons-limits");
            Assert.Equal("debug-loadouts", menu.ScreenId);
        }

        void Select(string id)
        {
            menu.SelectEntry(menu.ScreenId, id);
            menu.Navigate(MenuInput.Confirm);
        }

        void AssertStatus(BattleLimitFamily[] expected)
        {
            string before = JsonSerializer.Serialize(session.State);
            menu.Open("status-limit");
            menu.Execute(new("select-character", receiverId));
            MenuCharacter character = Assert.IsType<MenuCharacter>(menu.Character);
            BattleResolvedLoadout resolved = battleAssets.ResolveBattleLoadout(receiver, session.CharacterVitals!.GetBattleWeapon(receiver), session.State.BattleLoadouts);
            Assert.Equal(expected.Order(), resolved.Families.Select(entry => entry.Family).Order());
            Assert.All(resolved.Families.Where(entry => entry.Family != BattleLimitFamily.AngelWing), entry => Assert.Equal(entry.Family, BattleLimitFamilyRules.FromNativeCommand(entry.Definition.Command)));
            Assert.Equal(expected.Order(), character.LimitSources.Select(source => source.LimitFamily!.Value).Order());
            BattleSession battle = new(new()
            {
                Combatants = [new() { Id = "receiver", Name = "Receiver", IsPlayer = true, ModelId = receiver, CurrentHp = 1, MaximumHp = 100, NativeLimit = resolved.Families[0].Definition, NativeLimitFamilies = resolved.Families, WeaponProfile = resolved.WeaponProfile }, new() { Id = "enemy", Name = "Enemy", CurrentHp = 100, MaximumHp = 100 }],
                NativeCommandNames = battleAssets.ReadNativeCommandNames(),
                LimitProgress = session.LimitProgress,
                NativeSavedBattleFlags = 0x20,
                NativeSavedBattleFlagsKnownMask = byte.MaxValue
            }, BattleAtbMode.TurnBased);
            Assert.Equal(expected.Order(), battle.GetNativeLimitFamilies("receiver").Select(choice => choice.Family).Order());
            foreach (BattleLimitFamily current in expected)
            {
                string expectedRoute = current == family ? route : Assert.Single(StatusLimitFamilyTests.Families, row => (BattleLimitFamily)row[0] == current)[1].ToString()!;
                Assert.Contains(menu.Entries, entry => entry.Destination == expectedRoute);
                menu.SelectEntry("status-limit", expectedRoute);
                menu.Navigate(MenuInput.Confirm);
                Assert.Equal(expectedRoute, menu.ScreenId);
                MenuCharacter source = character.LimitSources.Single(source => source.LimitFamily == current);
                if (current == BattleLimitFamily.AngelWing)
                {
                    Assert.Empty(menu.Entries);
                }
                else
                {
                    Assert.NotEmpty(menu.Entries);
                    Assert.All(source.LimitMoves.Where(move => move.Learned == true), move => Assert.Contains(menu.Entries, entry => entry.Id == move.Id && entry.Help == move.Description));
                    if (current is BattleLimitFamily.FireCross or BattleLimitFamily.IceStrike or BattleLimitFamily.Desperado or BattleLimitFamily.BloodPain or BattleLimitFamily.MassiveAnchor)
                    {
                        BattleNativeAction action = Assert.Single(battleAssets.NativeActions, native => native.KernelSection == 18 && native.Command == source.NativeLimitCommand && native.ActionId == NativeBattleLimitRules.GuestActionId(BattleLimitFamilyRules.SourceCharacter(current)));
                        Assert.Equal(action.Name, Assert.Single(menu.Entries).Label);
                        Assert.False(string.IsNullOrWhiteSpace(menu.SelectedEntry?.Help));
                    }
                }
                BattleUiTests.TestCanvas canvas = new();
                menu.BuildView().Draw(canvas, menu.CreateTheme());
                Assert.Contains(MenuCatalog.StatusPageTitle(menu), canvas.Texts);
                menu.Navigate(MenuInput.Cancel);
            }
            Assert.Equal(before, JsonSerializer.Serialize(session.State));
        }
    }
}
