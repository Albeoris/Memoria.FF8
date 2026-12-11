using Memoria.FF8.GameUi;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.App.Tests;

public sealed class BattleMagicSectionNavigationTests
{
    [Trait("Category", "GameplayRegression")]
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void RecoveryPreviewAndSubmissionShareManualCommandReadinessDuringAutomaticCallback(bool callbackBeforeMenu)
    {
        BattleActionDefinition[] actions = [Spell(1, BattleActionEffect.Damage, false), Spell(2, BattleActionEffect.Heal, true) with { Power = 40 }];
        BattleHudController seed = Create(actions, injured: true);
        BattleSession smart = seed.Session;
        BattleSession manual = new(smart.ReadDefinition(), BattleAtbMode.TurnBased);
        BattleHudController shortcut = Hud(smart);
        BattleHudController ordinary = Hud(manual);
        if (!callbackBeforeMenu)
        {
            shortcut.Choose(0);
            ordinary.Choose(0);
        }
        QueueCallback(smart);
        QueueCallback(manual);
        Assert.False(smart.Combatants.Single(actor => actor.Id == "caster").IsReady);
        Assert.True(smart.CanChoosePlayerCommand("caster"));
        string before = System.Text.Json.JsonSerializer.Serialize(smart.Capture());
        BattleMagicRecoveryChoice recovery = Assert.IsType<BattleMagicRecoveryChoice>(smart.PreviewMagicRecovery("caster"));
        Assert.Equal(2, recovery.ActionId);
        Assert.Equal("injured", recovery.TargetId);
        Assert.Equal(before, System.Text.Json.JsonSerializer.Serialize(smart.Capture()));
        if (callbackBeforeMenu)
        {
            shortcut.Choose(0);
            ordinary.Choose(0);
        }
        shortcut.Navigate(MenuInput.Alternate);
        Assert.Equal(2, shortcut.SelectedAction?.Id);
        shortcut.Navigate(MenuInput.Alternate);
        Assert.True(shortcut.SelectingTarget);
        Assert.Equal("injured", shortcut.SelectedTarget?.Id);
        shortcut.SelectTarget("injured", true);
        ordinary.ChangeMagicSection(1);
        ordinary.Choose(0);
        ordinary.SelectTarget("injured", true);
        Assert.Equal(System.Text.Json.JsonSerializer.Serialize(manual.QueuedActions), System.Text.Json.JsonSerializer.Serialize(smart.QueuedActions));
        Assert.Equal(2, smart.QueuedActions.Count);
        Assert.NotNull(smart.QueuedActions[0].ExpandedAiCallback);
        Assert.Equal(2, smart.QueuedActions[1].ActionId);
        Assert.False(smart.CanChoosePlayerCommand("caster"));
        Assert.Null(smart.PreviewMagicRecovery("caster"));
        Assert.Equal(manual.GetAvailableMagicCasts("caster", 2), smart.GetAvailableMagicCasts("caster", 2));

        static BattleHudController Hud(BattleSession battle)
        {
            return new(battle, battle.QueueAttack, () => { }, () => { }, execute: battle.QueueAction, readPresentationUi: BattleHudTestPresentation.Visible);
        }

        static void QueueCallback(BattleSession battle)
        {
            BattleCombatant caster = battle.Combatants.Single(actor => actor.Id == "caster");
            typeof(BattleSession).GetMethod("QueueExpandedAiCallback", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.Invoke(battle, [caster, 2, null]);
        }
    }

    [Theory]
    [InlineData(1)]
    [InlineData(5)]
    [InlineData(12)]
    [InlineData(25)]
    public void HorizontalArrowsMoveWithinColumnsAndSwitchSectionsOnlyAtTheirEdges(int count)
    {
        BattleHudController hud = CreateColumnSections(count);
        BattleDrawLayout layout = BattleDrawLayout.Calculate(count);
        for (int column = 0; column < layout.Columns; column++)
        {
            for (int row = 0; row < layout.ColumnRows(column); row++)
            {
                int index = layout.GetIndex(column, row);
                hud.HoverMagicChoice(index);
                hud.Navigate(MenuInput.Left);
                if (column == 0)
                {
                    Assert.Equal("Multi-target attack", hud.MagicSectionCaption);
                    hud.Navigate(MenuInput.PageRight);
                }
                else
                {
                    Assert.Equal("Single-target attack", hud.MagicSectionCaption);
                    Assert.Equal(layout.GetIndex(column - 1, Math.Min(row, layout.ColumnRows(column - 1) - 1)), hud.ChoiceIndex);
                }
                hud.HoverMagicChoice(index);
                hud.Navigate(MenuInput.Right);
                if (column == layout.Columns - 1)
                {
                    Assert.Equal("Recovery", hud.MagicSectionCaption);
                    hud.Navigate(MenuInput.PageLeft);
                }
                else
                {
                    Assert.Equal("Single-target attack", hud.MagicSectionCaption);
                    Assert.Equal(layout.GetIndex(column + 1, Math.Min(row, layout.ColumnRows(column + 1) - 1)), hud.ChoiceIndex);
                }
            }
        }
    }

    [Theory]
    [InlineData(5)]
    [InlineData(12)]
    [InlineData(25)]
    public void CharacterSwitchButtonsChangeSectionsFromEveryCell(int count)
    {
        BattleHudController hud = CreateColumnSections(count);
        for (int index = 0; index < count; index++)
        {
            hud.HoverMagicChoice(index);
            hud.Navigate(MenuInput.PageLeft);
            Assert.Equal("Multi-target attack", hud.MagicSectionCaption);
            hud.Navigate(MenuInput.PageRight);
            hud.HoverMagicChoice(index);
            hud.Navigate(MenuInput.PageRight);
            Assert.Equal("Recovery", hud.MagicSectionCaption);
            Assert.Equal(0, hud.ChoiceIndex);
            Assert.Equal(1, hud.MagicCastCount);
            hud.Navigate(MenuInput.PageRight);
            Assert.Equal("Recovery", hud.MagicSectionCaption);
            hud.Navigate(MenuInput.PageLeft);
        }
    }

    [Fact]
    public void VerticalArrowsWrapWithinTheCurrentColumn()
    {
        BattleHudController hud = CreateColumnSections(5);
        hud.HoverMagicChoice(3);
        hud.Navigate(MenuInput.Up);
        Assert.Equal(4, hud.ChoiceIndex);
        hud.Navigate(MenuInput.Down);
        Assert.Equal(3, hud.ChoiceIndex);
        Assert.Equal("Single-target attack", hud.MagicSectionCaption);
    }

    private static BattleHudController CreateColumnSections(int count)
    {
        BattleHudController hud = Create([
            Spell(1, BattleActionEffect.Damage, false) with { AllTargets = true },
            .. Enumerable.Range(2, count).Select(id => Spell(id, BattleActionEffect.Damage, false)),
            Spell(count + 2, BattleActionEffect.Heal, true)
        ]);
        hud.Choose(0);
        hud.Navigate(MenuInput.PageRight);
        return hud;
    }

    [Theory]
    [InlineData(8, 4, 1, 0x50, 0, "Single-target attack")]
    [InlineData(2, 20, 10, 0x62, 0, "Multi-target attack")]
    [InlineData(3, 0, 1, 0x50, 0x172, "Debuffs")]
    [InlineData(3, 0, 1, 0x10, 0x40560D, "Recovery")]
    public void NativeSpecialDamageAndStatusRemovalUseTheirActionContracts(byte type, byte power, byte hits, byte targets, uint statuses, string caption)
    {
        BattleActionEffect effect = type == 2 ? BattleActionEffect.Damage : type == 3 ? BattleActionEffect.RemoveStatus : BattleActionEffect.Native;
        BattleNativeAction native = new(2, 1, 1, 1)
        {
            MagicId = 1,
            AttackType = type,
            Power = power,
            HitCount = hits,
            TargetFlags = targets,
            AttackFlags = 0,
            DamagePresentation = 0,
            Element = 0,
            ElementPercent = 0,
            StatusAttack = 255,
            Statuses0 = 0,
            Statuses1 = statuses,
            Hit = 255,
            Critical = 0,
            PowerModifier = 0,
            LevelModifier = 0,
            RawRecord = [],
            SupplementalRecord = []
        };
        BattleHudController hud = Create([Spell(1, effect, (targets & 0x40) == 0) with { NativeAction = native }]);
        hud.Choose(0);
        Assert.Equal(caption, hud.MagicSectionCaption);
    }

    [Fact]
    public void SectionsFollowRequestedOrderAndKeepAllSpellsReachable()
    {
        BattleActionDefinition[] actions =
        [
            Spell(6, BattleActionEffect.Scan, false),
            Spell(5, BattleActionEffect.Status, false),
            Spell(4, BattleActionEffect.Heal, true),
            Spell(3, BattleActionEffect.Status, true),
            Spell(2, BattleActionEffect.Damage, false),
            Spell(1, BattleActionEffect.Damage, false) with { AllTargets = true },
            Spell(7, BattleActionEffect.Damage, false)
        ];
        BattleHudController hud = Create(actions);
        hud.Choose(0);
        string[] captions = ["Multi-target attack", "Single-target attack", "Buffs", "Recovery", "Debuffs", "Other"];
        for (int section = 0; section < captions.Length; section++)
        {
            Assert.Equal(captions[section], hud.MagicSectionCaption);
            Assert.Equal(section > 0, hud.MagicPreviousSectionAvailable);
            Assert.Equal(section < captions.Length - 1, hud.MagicNextSectionAvailable);
            Assert.Equal(section + 1, hud.SelectedAction!.Id);
            if (section == 1)
            {
                hud.Navigate(MenuInput.Down);
                Assert.Equal(7, hud.SelectedAction!.Id);
                hud.Navigate(MenuInput.Down);
                Assert.Equal(2, hud.SelectedAction!.Id);
            }
            hud.Navigate(MenuInput.Right);
        }
        Assert.Equal("Other", hud.MagicSectionCaption);
        Assert.False(hud.SelectingTarget);
    }

    [Fact]
    public void RecoveryShortcutMovesThenConfirmsWithoutQueuingAndChoosesLargestDeficit()
    {
        BattleHudController hud = Create([Spell(1, BattleActionEffect.Damage, false), Spell(2, BattleActionEffect.Heal, true) with { Power = 40 }, Spell(3, BattleActionEffect.Heal, true) with { Power = 100 }], injured: true);
        hud.Choose(0);
        hud.Navigate(MenuInput.Alternate);
        Assert.True(hud.ShowingMagicList);
        Assert.Equal("Recovery", hud.MagicSectionCaption);
        Assert.Equal(2, hud.SelectedAction!.Id);
        hud.Navigate(MenuInput.Alternate);
        Assert.True(hud.SelectingTarget);
        Assert.Equal("injured", hud.SelectedTarget!.Id);
        Assert.Equal(1, hud.MagicCastCount);
        Assert.Empty(hud.Session.QueuedActions);
        hud.Navigate(MenuInput.Cancel);
        Assert.True(hud.ShowingMagicList);
        Assert.Equal(2, hud.SelectedAction!.Id);
    }

    [Theory]
    [InlineData(0x20000u, 2, 0)]
    [InlineData(0x40000u, 3, 0)]
    [InlineData(0x20000u, 2, 1)]
    [InlineData(0x40000u, 3, 1)]
    [InlineData(0x40000u, 3, 2)]
    public void RecoveryShortcutPreservesRepeatedCastsUntilTargetsAreSelected(uint status, int count, int finishAfter)
    {
        List<BattleInput> inputs = [];
        BattleHudController hud = Create([Spell(1, BattleActionEffect.Damage, false), Spell(2, BattleActionEffect.Heal, true)], injured: true, execute: inputs.Add, status: status);
        hud.Choose(0);
        hud.Navigate(MenuInput.Alternate);
        Assert.True(hud.ShowingMagicList);
        Assert.Equal(2, hud.SelectedAction!.Id);
        hud.Navigate(MenuInput.Alternate);
        Assert.True(hud.SelectingTarget);
        Assert.Equal("injured", hud.SelectedTarget!.Id);
        Assert.Equal(count, hud.MagicCastCount);
        Assert.False(hud.CanConfirmMagicTargets);
        hud.Navigate(MenuInput.Alternate);
        Assert.True(hud.SelectingTarget);
        Assert.Empty(inputs);
        int selectedCount = finishAfter == 0 ? count : finishAfter;
        string[] targets = Enumerable.Range(0, selectedCount).Select(index => index % 2 == 0 ? "injured" : "caster").ToArray();
        foreach (string target in targets)
        {
            Assert.Empty(inputs);
            hud.SelectTarget(target, true);
        }
        if (finishAfter > 0)
        {
            Assert.Empty(inputs);
            Assert.True(hud.CanConfirmMagicTargets);
            hud.Navigate(MenuInput.Alternate);
        }
        BattleInput submitted = Assert.Single(inputs);
        Assert.Equal(2, submitted.ActionId);
        Assert.Equal(targets, submitted.MagicTargets.ToArray());
        Assert.False(hud.SelectingTarget);
    }

    [Theory]
    [InlineData(0x20000u)]
    [InlineData(0x40000u)]
    public void RecoveryShortcutPreservesAnExplicitSingleCast(uint status)
    {
        List<BattleInput> inputs = [];
        BattleHudController hud = Create([Spell(1, BattleActionEffect.Damage, false), Spell(2, BattleActionEffect.Heal, true)], injured: true, execute: inputs.Add, status: status);
        hud.Choose(0);
        hud.Navigate(MenuInput.PageDown);
        hud.Navigate(MenuInput.PageDown);
        Assert.Equal(1, hud.MagicCastCount);
        hud.Navigate(MenuInput.Alternate);
        hud.Navigate(MenuInput.Alternate);
        Assert.Equal(1, hud.MagicCastCount);
        hud.SelectTarget("injured", true);
        Assert.Empty(Assert.Single(inputs).MagicTargets);
        Assert.False(hud.SelectingTarget);
    }

    [Fact]
    public void ShortcutWithoutUsefulRecoveryLeavesSelectionAndSectionUntouched()
    {
        BattleHudController hud = Create([Spell(1, BattleActionEffect.Damage, false), Spell(2, BattleActionEffect.Heal, true)]);
        hud.Choose(0);
        hud.Navigate(MenuInput.Alternate);
        Assert.Equal(1, hud.SelectedAction!.Id);
        Assert.True(hud.ShowingMagicList);
        Assert.Empty(hud.Session.QueuedActions);
    }

    [Fact]
    public void CursorMemoryRestoresAcceptedSpellAcrossSectionBoundaries()
    {
        List<BattleInput> inputs = [];
        BattleHudController hud = Create([Spell(1, BattleActionEffect.Damage, false), Spell(2, BattleActionEffect.Heal, true)], injured: true, execute: inputs.Add);
        hud.CursorMemory = true;
        hud.Choose(0);
        hud.Navigate(MenuInput.Right);
        hud.Choose(0);
        hud.SelectTarget("injured", true);
        Assert.Single(inputs);
        hud.Choose(0);
        Assert.True(hud.ShowingMagicList);
        Assert.Equal("Recovery", hud.MagicSectionCaption);
        Assert.Equal(2, hud.SelectedAction!.Id);
    }

    private static BattleActionDefinition Spell(int id, BattleActionEffect effect, bool allies)
    {
        return new(BattleAbility.Magic, id, $"Spell {id}", effect, 20, allies);
    }

    private static BattleHudController Create(BattleActionDefinition[] actions, bool injured = false, Action<BattleInput>? execute = null, uint status = 0)
    {
        BattleSession session = new(new BattleDefinition
        {
            Combatants =
            [
                new() { Id = "caster", Name = "Caster", IsPlayer = true, InitialAtb = BattleSession.AtbMaximum, MaximumHp = 1000, CurrentHp = 1000, NativeStatus1 = status, Magic = 20, Abilities = [BattleAbility.Magic], MagicStocks = actions.Select(action => new BattleStock(action.Id, 10)).ToArray() },
                new() { Id = "injured", Name = "Ally", IsPlayer = true, MaximumHp = 1000, CurrentHp = injured ? 400 : 1000 },
                new() { Id = "enemy", Name = "Enemy" }
            ],
            ActionDefinitions = actions.Select(action => action.NativeAction is not null ? action : action with
            {
                NativeAction = new(2, (ushort)action.Id, 1, action.Id) { AttackType = (byte)(action.Effect == BattleActionEffect.Heal ? 3 : action.Effect == BattleActionEffect.Scan ? 12 : 2), Power = (byte)(action.Effect is BattleActionEffect.Status or BattleActionEffect.Scan ? 0 : action.Power), MagicId = (ushort)action.Id, DamagePresentation = 0, ElementPercent = null, Hit = null, Critical = null, LevelModifier = null, PowerModifier = null, HitCount = 1, TargetFlags = (byte)((action.Allies ? 0 : 0x40) | (action.AllTargets ? 0 : 0x10)), AttackFlags = 1, Element = 0, StatusAttack = 0, Statuses0 = 0, Statuses1 = 0, RawRecord = [], SupplementalRecord = [] }
            }).ToArray()
        }, BattleAtbMode.TurnBased);
        return new(session, (_, _) => { }, () => { }, () => { }, execute: execute, readPresentationUi: BattleHudTestPresentation.Visible);
    }
}
