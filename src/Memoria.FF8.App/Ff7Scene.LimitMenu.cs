using System.Globalization;
using Memoria.FF7.Formats;
using Memoria.FF7.Resources;
using Memoria.FF7.Runtime;
using Memoria.FF8.GameUi;
using Memoria.FF8.Ui;

namespace Memoria.FF8;

internal sealed partial class Ff7Scene
{
    private int pendingNativeLimitLevel;
    private IReadOnlyList<KernelSection>? nativeMenuLimitKernel;

    private void RegisterNativeLimitMenu(MenuController menu)
    {
        menu.Register(new()
        {
            Id = "ff7-limit-set",
            Title = "Set Limit Level",
            TitleText = controller => controller.SystemText("ff7.limit.set.title", "Set Limit Level"),
            Help = "Choose a level with a learned Limit.",
            HelpText = controller => controller.SystemText("ff7.limit.set.help", "Choose a level with a learned Limit."),
            BuildContent = BuildNativeLimits,
            Entries = controller => ReadNativeLimitLevels(controller, set: true)
        });
        menu.Register(new()
        {
            Id = "ff7-limit-check",
            Title = "Check Limits",
            TitleText = controller => controller.SystemText("ff7.limit.check.title", "Check Limits"),
            Help = "Review learned Limits at each level.",
            HelpText = controller => controller.SystemText("ff7.limit.check.help", "Review learned Limits at each level."),
            BuildContent = BuildNativeLimits,
            Entries = controller => ReadNativeLimitLevels(controller, set: false)
        });
        menu.Register(new()
        {
            Id = "ff7-limit-confirm",
            Title = "Change Limit Level",
            TitleText = controller => controller.SystemText("ff7.limit.change.title", "Change Limit Level"),
            Help = "Setting a Limit level resets the gauge to 0.",
            HelpText = controller => controller.SystemText("ff7.limit.change.help", "Setting a Limit level resets the gauge to 0."),
            BuildContent = BuildNativeLimits,
            Entries = controller =>
            [
                new("no", controller.SystemText("ff7.limit.no", "No"), ConfirmNativeLimitLevelHelp(controller), Action: new("menu-back")),
                new("yes", controller.SystemText("ff7.limit.yes", "Yes"), ConfirmNativeLimitLevelHelp(controller), Action: new("ff7-limit-apply"))
            ]
        });
    }

    private void BuildNativeLimits(MenuController menu, UiPanel panel)
    {
        MenuCharacter member = NativeMenuMember(menu, selectedNativeMenuCharacter);
        IReadOnlyList<MenuEntry> levels = menu.ScreenId is "ff7-limit-set" or "ff7-limit-check" ? menu.Entries : ReadNativeLimitLevels(menu, set: false);
        string? highlighted = menu.ScreenId == "ff7-limit-confirm" ? $"level-{pendingNativeLimitLevel}" : menu.SelectedEntry?.Id;
        panel.Children.Add(menu.BuildFf7Limits(member, levels, highlighted));
    }

    private string ConfirmNativeLimitLevelHelp(MenuController menu) => menu.FormatSystemText("ff7.limit.confirm", "Set Limit level {0} and reset the gauge to 0?", pendingNativeLimitLevel);

    internal static IReadOnlyList<MenuEntry> ReadNativeLimit(MenuController menu, Ff7CharacterState character)
    {
        byte[] record = character.NativeRecord;
        return
        [
            new("set", menu.SystemText("ff7.limit.set", "Set"), menu.FormatSystemText("ff7.limit.current.help", "Current level {0}   Gauge {1}%. Choose the active level.", record[14], record[15] * 100 / 255), "ff7-limit-set"),
            new("check", menu.SystemText("ff7.limit.check", "Check"), menu.SystemText("ff7.limit.check.help", "Review learned Limits at each level."), "ff7-limit-check")
        ];
    }

    private IReadOnlyList<MenuEntry> ReadNativeLimitLevels(MenuController menu, bool set)
    {
        Ff7CharacterState character = Session!.Progress.Characters.Single(candidate => candidate.Id == selectedNativeMenuCharacter);
        nativeMenuLimitKernel ??= KernelArchive.Read(File.ReadAllBytes(installation.GetRequired(Ff7ResourceRole.Kernel).Path));
        IReadOnlyList<string> names = installation.KernelText.LimitAbilityNames;

        List<MenuEntry> entries = new(4);
        for (int level = 1; level <= 4; level++)
        {
            bool learned = Ff7NativeBattleLimits.ReadLearnedMask(character, level) != 0;
            IReadOnlyList<byte> limits = Ff7NativeBattleLimits.ReadLearnedIds(character, nativeMenuLimitKernel, level);
            string label = menu.FormatSystemText("ff7.limit.level", "Level {0}", level);
            if (level == character.NativeRecord[14])
            {
                label += "   " + menu.SystemText("ff7.limit.active", "Current");
            }
            string help = limits.Count == 0 ? menu.SystemText("ff7.limit.none", "No learned Limits.") : string.Join(", ", limits.Select(id => names[id]));
            string value = level.ToString(CultureInfo.InvariantCulture);
            entries.Add(new($"level-{value}", label, help, Action: set ? new("ff7-limit-select-level", Value: value) : null, Enabled: !set || learned));
        }
        return entries;
    }

    private bool ApplyNativeLimitMenuAction(MenuAction action)
    {
        if (action.Kind == "ff7-limit-select-level")
        {
            pendingNativeLimitLevel = int.Parse(action.Value, CultureInfo.InvariantCulture);
            playerMenu!.Push("ff7-limit-confirm");
            return true;
        }
        if (action.Kind == "ff7-limit-apply")
        {
            if (Session!.TrySetMenuLimitLevel(selectedNativeMenuCharacter, pendingNativeLimitLevel))
            {
                playerMenu!.InvalidateLiveData();
                playerMenu.BackCore(playSound: false);
                playerMenu.BackCore(playSound: false);
            }
            return true;
        }
        return false;
    }
}
