using Memoria.FF7.Formats;
using Memoria.FF7.Runtime;
using Memoria.FF8.GameUi;
using Memoria.FF8.Runtime;
using Memoria.FF8.Ui;
using Microsoft.Xna.Framework;

namespace Memoria.FF8;

internal sealed partial class Ff7Scene
{
    private (ushort Elements, uint Statuses) BattleResistanceProfile(Ff7BattleSession battle, int owner, Ff7BattleCommandOption option, BattleSmartAttackPreview? smartPreview = null)
    {
        if (option.UnsupportedReason is not null || option.CapabilityPending || (option.ValidTargets & 0x3F0) == 0)
        {
            return default;
        }

        if (mixedCombat?.GuestAt(owner) is not { } guest)
        {
            return battle.ReadCommandResistanceProfile(owner, option);
        }
        int? drawSpell = option.Command == Ff7BattleCommand.Magic && CrossoverGuestHostActions.IsDrawCast(option.Argument) ? CrossoverGuestHostActions.DrawMagic(option.Argument)
            : smartPreview is { Ability: BattleAbility.Draw } ? smartPreview.ActionId : null;
        return drawSpell is int spell && !guest.KnowsDrawMagic(checked((byte)spell)) ? default : guest.ReadResistanceProfile(option, smartPreview);
    }

    private Dictionary<int, Ff7TargetScan> ReadKnownScanTargets(Ff7BattleSession battle, IEnumerable<Ff7BattleActorState> targets)
    {
        Dictionary<int, Ff7TargetScan> scans = [];
        foreach (Ff7BattleActorState target in targets)
        {
            int slot = target.Actor.Slot;
            if (slot >= 4 && Session?.IsEnemyScanned(target.Identity) == true)
            {
                scans.Add(slot, battle.ReadTargetScan(slot, ""));
            }
        }
        return scans;
    }

    internal static BattleResistanceBadge[] Ff7ResistanceBadges((ushort Elements, uint Statuses) profile, Ff7TargetScan? scan, Func<string, string, string>? localize = null, IFf7TextLocalizer? localizer = null)
    {
        List<BattleResistanceBadge> badges = [];
        for (int index = 0; index < 9; index++)
        {
            if ((profile.Elements & (1 << index)) != 0)
            {
                TargetScanResistance row = Ff7ScanElement(index, scan?.ElementResistances[index] ?? 0, localize, localizer);
                badges.Add(ResistanceBadge(row, status: false));
            }
        }
        uint remaining = profile.Statuses;
        for (int index = 0; index < TargetScanScreen.Statuses.Length; index++)
        {
            int id = (int)TargetScanScreen.Statuses[index];
            uint mask = id < 16 ? Ff7GuestBattleStatuses.ToHostStatuses((ushort)(1 << id), 0) : Ff7GuestBattleStatuses.ToHostStatuses(0, 1u << (id - 16));
            if ((remaining & mask) != 0)
            {
                TargetScanResistance row = TargetScanScreen.Status(index, StatusResistance(mask), localize);
                badges.Add(ResistanceBadge(row with { Name = StatusName(mask, row.Name, localizer) }, status: true));
                remaining &= ~mask;
            }
        }
        foreach (var (mask, badge) in BattleStatuses)
        {
            if ((remaining & mask) != 0)
            {
                badges.Add(ResistanceBadge(new(StatusName(mask, badge.Name, localizer), null, StatusResistance(mask)), status: true));
            }
        }
        return badges.ToArray();

        int StatusResistance(uint mask) => (scan?.StatusImmunities & mask).GetValueOrDefault() != 0 ? 100 : 0;

        BattleResistanceBadge ResistanceBadge(TargetScanResistance row, bool status) => scan is null
            ? new(row.Icon, row.Name, "??", BattleResistanceTone.Normal)
            : new(row.Icon, row.Name, TargetScanScreen.Percent(row.Percent), BattleResistanceColors.Tone(row.Percent, status));
    }

    internal static BattleResistanceTone Ff7MagicHintTone((ushort Elements, uint Statuses) profile, ushort targets, IReadOnlyDictionary<int, Ff7TargetScan> scans)
    {
        if (profile == default)
        {
            return BattleResistanceTone.Normal;
        }
        bool allResist = true;
        bool hasEnemy = false;
        for (int slot = 4; slot < Ff7NativeAtb.SlotCount; slot++)
        {
            if ((targets & (1 << slot)) == 0)
            {
                continue;
            }
            hasEnemy = true;
            if (!scans.TryGetValue(slot, out Ff7TargetScan? scan))
            {
                allResist = false;
                continue;
            }
            if ((profile.Statuses & ~scan.StatusImmunities) != 0)
            {
                return BattleResistanceTone.Favorable;
            }
            for (int index = 0; index < scan.ElementResistances.Length; index++)
            {
                if ((profile.Elements & (1 << index)) == 0)
                {
                    continue;
                }
                int percent = scan.ElementResistances[index];
                if (percent < 0)
                {
                    return BattleResistanceTone.Favorable;
                }
                allResist &= percent >= 100;
            }
        }
        return hasEnemy && allResist ? BattleResistanceTone.Warning : BattleResistanceTone.Normal;
    }

    private void DrawFf7MagicModelHints(IUiCanvas canvas, UiTheme theme, BattleHudLayout layout, float textScale, Rectangle sceneBounds, UiRect commandPanel, (ushort Elements, uint Statuses) profile, ushort targets, IReadOnlyDictionary<int, Ff7TargetScan> scans)
    {
        if (profile == default || battleRenderer is null || scans.Count == 0 || sceneBounds.Width == 0 || sceneBounds.Height == 0)
        {
            return;
        }
        UiRect viewport = new(sceneBounds.X, sceneBounds.Y, sceneBounds.Width, sceneBounds.Height);
        float widthScale = viewport.Width / triangles.Target.Width;
        float heightScale = viewport.Height / triangles.Target.Height;
        float scale = layout.Scale;
        float padding = 3 * scale;
        BattleHudPartyRow partyRow = BattleHudLayout.PartyRow(0, 3, textScale, theme is VectorUiTheme && PresentationPreferences.ShowBattleHpGauges);
        List<UiRect> placed = [commandPanel, layout.MessagePanel, layout.PartyRowBounds(partyRow with { Height = 3 * partyRow.Height })];
        foreach ((int slot, Ff7TargetScan scan) in scans)
        {
            if ((targets & (1 << slot)) == 0 || !battleRenderer.TryGetActorBounds(slot, out System.Numerics.Vector4 model))
            {
                continue;
            }
            UiRect projected = new(viewport.X + model.X * widthScale, viewport.Y + model.Y * heightScale, (model.Z - model.X) * widthScale, (model.W - model.Y) * heightScale);
            if (projected.Intersect(viewport).IsEmpty)
            {
                continue;
            }
            BattleResistanceBadge[] badges = Ff7ResistanceBadges(profile, scan, localizeSystemText, installation.Localizer);
            if (badges.Length == 0)
            {
                continue;
            }
            BattleResistanceGrid grid = BattleResistanceGrid.Measure(canvas, scale, textScale, badges).Fit(Math.Min(240, (viewport.Width - 2 * padding) / scale), (viewport.Height - 2 * padding) / scale);
            UiSize size = new(grid.Width * scale + 2 * padding, grid.Height * scale + 2 * padding);
            UiRect hint = BattleHudElement.PlaceModelHint(viewport, projected, size, 4 * scale, placed);
            placed.Add(hint);
            if (theme is VectorUiTheme)
            {
                canvas.Fill(hint, new(20, 22, 28, 210));
            }
            else
            {
                theme.Panel(canvas, hint);
            }
            BattleHudElement.DrawResistanceBadges(canvas, theme, scale, grid, badges, hint.Inset(padding));
        }
    }
}
