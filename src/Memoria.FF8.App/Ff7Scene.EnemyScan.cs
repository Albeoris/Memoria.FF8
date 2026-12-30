using Memoria.FF7.Formats;
using Memoria.FF7.Runtime;
using Memoria.FF8.GameUi;
using Memoria.FF8.Rendering;
using Memoria.FF8.Resources.Localization;
using Memoria.FF8.Runtime;
using Memoria.FF8.Ui;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Vector3 = System.Numerics.Vector3;

namespace Memoria.FF8;

internal sealed partial class Ff7Scene
{
    private Ff7TargetScan? displayedEnemyScan;
    private Ff7TargetScan? dismissedEnemyScan;
    private Ff7TargetScanModel? enemyScanModel;
    private double enemyScanYaw;
    private double enemyScanPitch;
    private double enemyScanIdleDelay;
    private GpuTriangleRenderer? enemyScanRenderer;
    private bool StandaloneSenseScan => displayedEnemyScan is { } scan && !reviewingGuestScanTarget && !ReferenceEquals(mixedCombat?.GuestScan?.Target, scan);
    private Func<string, string, string>? localizeSystemText;
    private Func<string?>? systemTextLanguage;
    private Func<string, string, string>? localizeGuestSystemText;
    private Func<string?>? guestSystemTextLanguage;

    internal void ConfigureSystemTextLocalization(Func<string, string, string> localize, Func<string?>? language = null)
    {
        localizeSystemText = (key, original) => SystemTextCatalog.TranslateCatalogKey(localize, key, original, language?.Invoke());
        systemTextLanguage = language;
    }

    internal void ConfigureFf7SystemTextLocalization(Func<string, string, string> localizeOrigin, Func<string?> originLanguage)
    {
        localizeGuestSystemText = localizeOrigin;
        guestSystemTextLanguage = originLanguage;
        if (installation.Localizer is Mods.Localization.Ff7Localization translation)
        {
            ConfigureSystemTextLocalization((key, original) => translation.Find(key) ?? original, () => translation.Language);
            return;
        }
        ConfigureSystemTextLocalization((key, original) =>
        {
            string? language = originLanguage();
            return language is not null && language.Equals(installation.Language, StringComparison.OrdinalIgnoreCase) ? localizeOrigin(key, original) : original;
        }, () => installation.Language);
    }

    private bool UpdateEnemyScan(Ff7BattleSession battle, double seconds, bool mouseClicked = false)
    {
        Ff7TargetScan? latest = battle.LastSense;
        foreach (Ff7TargetScan contact in battle.LastSenseContacts)
        {
            Session?.RecordTargetScan(contact);
        }
        CrossoverGuestScanWindow? guest = mixedCombat?.GuestScan;
        bool currentGuest = guest is not null && ReferenceEquals(displayedEnemyScan, guest.Target);
        if (autoPlay is { Running: true, Paused: false })
        {
            ResetGuestScanCommand();
            dismissedEnemyScan = latest;
            mixedCombat?.SetGuestScanPhase(CrossoverGuestScanPhase.Dismissed);
            displayedEnemyScan = null;
            enemyScanModel = null;
            return false;
        }
        if (displayedEnemyScan is null)
        {
            Ff7TargetScan? native = ReferenceEquals(latest, dismissedEnemyScan) ? null : latest;
            if (guest is { Phase: not CrossoverGuestScanPhase.Dismissed } && (native is null || guest.Target.Tick >= native.Tick))
            {
                ShowEnemyScan(battle, guest.Target, guest.Yaw, guest.Pitch, guest.IdleDelay);
                mixedCombat!.SetGuestScanPhase(CrossoverGuestScanPhase.Opened);
                return true;
            }
            if (native is not null)
            {
                ShowEnemyScan(battle, native, 0, 0, 0);
                return true;
            }
        }
        if (displayedEnemyScan is null)
        {
            return false;
        }
        if (semanticInput.Confirm || semanticInput.Cancel || reviewingGuestScanTarget && (mouseClicked || semanticInput.MenuHorizontal > 0))
        {
            if (reviewingGuestScanTarget)
            {
                ReturnFromGuestScanPage(BattleScanPage.Review);
            }
            else if (currentGuest)
            {
                mixedCombat!.SetGuestScanPhase(CrossoverGuestScanPhase.Dismissed);
            }
            else
            {
                dismissedEnemyScan = displayedEnemyScan;
            }
            displayedEnemyScan = null;
            enemyScanModel = null;
            sharedInput.SuppressHeldUiInput();
            return true;
        }
        ushort buttons = sharedInput.HeldFieldButtons;
        int horizontal = ((buttons & 0x2000) != 0 ? 1 : 0) - ((buttons & 0x8000) != 0 ? 1 : 0);
        int vertical = ((buttons & 0x4000) != 0 ? 1 : 0) - ((buttons & 0x1000) != 0 ? 1 : 0);
        double radiansPerUnit = Math.Min(seconds, 0.25) * BattlePresentationTiming.CallbacksPerSecond * Math.Tau / NativeBattleScanViewer.RotationRevolution;
        if (horizontal != 0 || vertical != 0)
        {
            enemyScanYaw = (enemyScanYaw + horizontal * NativeBattleScanViewer.DigitalRotationStep * radiansPerUnit) % Math.Tau;
            enemyScanPitch = (enemyScanPitch + vertical * NativeBattleScanViewer.DigitalRotationStep * radiansPerUnit) % Math.Tau;
            enemyScanIdleDelay = NativeBattleScanViewer.ManualRotationTimeout / BattlePresentationTiming.CallbacksPerSecond;
        }
        else if (enemyScanIdleDelay > 0)
        {
            enemyScanIdleDelay -= seconds;
        }
        else
        {
            enemyScanYaw = (enemyScanYaw + NativeBattleScanViewer.AutoRotationStep * radiansPerUnit) % Math.Tau;
        }
        if (currentGuest)
        {
            mixedCombat!.UpdateGuestScanView(enemyScanYaw, enemyScanPitch, Math.Max(0, enemyScanIdleDelay));
        }
        return true;
    }

    private void RestoreOpenedGuestEnemyScan(Ff7BattleSession battle, CrossoverGuestScanWindow? scan)
    {
        if (scan is { Phase: CrossoverGuestScanPhase.Opened })
        {
            ShowEnemyScan(battle, scan.Target, scan.Yaw, scan.Pitch, scan.IdleDelay);
        }
    }

    private void ShowEnemyScan(Ff7BattleSession battle, Ff7TargetScan scan, double yaw, double pitch, double idleDelay)
    {
        Ff7BattleActorState actor = battle.Actors.Single(actor => actor.Actor.Slot == scan.Slot);
        enemyScanModel = new(BattleRenderer(battle).CaptureActorGeometry(BattleActorVisual(battle, actor) with { Position = Vector3.Zero, FacingRadians = 0 }));
        displayedEnemyScan = scan;
        enemyScanYaw = yaw;
        enemyScanPitch = pitch;
        enemyScanIdleDelay = idleDelay;
        sharedInput.SuppressHeldUiInput();
    }

    private void RenderEnemyScanModel()
    {
        if (enemyScanModel is { IsVisible: true } model)
        {
            model.Render(enemyScanRenderer ??= new(device), (float)enemyScanYaw, (float)enemyScanPitch);
        }
    }

    private bool DrawEnemyScan(SpriteBatch batch, IUiCanvas canvas, UiTheme theme, BattleHudLayout layout, float textScale)
    {
        if (displayedEnemyScan is not { } scan)
        {
            return false;
        }

        if (StandaloneSenseScan)
        {
            canvas.Fill(layout.Bounds, new(0, 0, 0));
        }
        DrawScanResult(canvas, theme, layout, textScale, scan, ScanPresentation, DrawModel);
        return true;

        void DrawModel(UiRect bounds)
        {
            if (enemyScanRenderer is not null && enemyScanModel is { IsVisible: true })
            {
                batch.Draw(enemyScanRenderer.Target, new Rectangle((int)bounds.X, (int)bounds.Y, (int)bounds.Width, (int)bounds.Height), Color.White);
            }
        }
    }

    // A configured FFVIII directory is optional until a host actually opens its resources.
    internal Ff7ScanPresentation ScanPresentation => new(localizeSystemText, installation.Localizer, sharedOriginGameplayResources is not null || OriginGameplayResources is not null);

    internal static void DrawScanResult(IUiCanvas canvas, UiTheme theme, BattleHudLayout layout, float textScale, Ff7TargetScan scan, Ff7ScanPresentation presentation, Action<UiRect>? drawModel = null)
    {
        var elements = new List<TargetScanResistance>(9);
        int[] hostOrder = [0, 1, 2, 3, 4, 7, 6, 8, 5];
        foreach (int index in hostOrder)
        {
            elements.Add(presentation.Element(index, scan.ElementResistances[index]));
        }

        List<TargetScanResistance> statuses = [];
        for (int index = 0; index < TargetScanScreen.Statuses.Length; index++)
        {
            uint mask = ScanStatusMask(index);
            if (mask != 0)
            {
                statuses.Add(presentation.Status(index, mask, scan.StatusImmunities));
            }
        }

        TargetScanData data = new(scan.Title, scan.Name, scan.Description, scan.Level, scan.Hp, scan.MaximumHp, scan.Strength, scan.Vitality, scan.Speed, scan.Magic, scan.Spirit, scan.Evasion, elements, statuses);
        TargetScanScreen.Draw(canvas, theme, layout, textScale, data, presentation.Localize, drawModel);
    }

    private static uint ScanStatusMask(int index)
    {
        int id = (int)TargetScanScreen.Statuses[index];
        return id < 16 ? Ff7GuestBattleStatuses.ToHostStatuses((ushort)(1 << id), 0) : Ff7GuestBattleStatuses.ToHostStatuses(0, 1u << (id - 16));
    }

    internal readonly record struct Ff7ScanPresentation(Func<string, string, string>? Localize = null, IFf7TextLocalizer? Localizer = null, bool UseFf8Icons = false)
    {
        public TargetScanResistance Element(int hostIndex, int percent)
        {
            TargetScanResistance row = hostIndex switch
            {
                5 => new(SystemTextCatalog.Translate(Localize, "battle.scan.gravity", "Gravity"), null, percent),
                7 => TargetScanScreen.Element(5, percent, Localize),
                8 => TargetScanScreen.Element(7, percent, Localize),
                _ => TargetScanScreen.Element(hostIndex, percent, Localize)
            };
            return Present(row, Localizer?.Find(Ff7TextKeys.Executable("element", hostIndex)) ?? row.Name);
        }

        public TargetScanResistance Status(int index, uint mask, uint immunities)
        {
            TargetScanResistance row = TargetScanScreen.Status(index, (immunities & mask) != 0 ? 100 : 0, Localize);
            return Present(row, StatusName(mask, row.Name, Localizer));
        }

        private TargetScanResistance Present(TargetScanResistance row, string name)
        {
            return row with { Name = name, Icon = UseFf8Icons ? row.Icon : null };
        }
    }
}
