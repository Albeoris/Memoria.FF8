using Memoria.FF8.Resources.Localization;
using Memoria.FF8.Runtime;

namespace Memoria.FF8;

internal static class GuardianRosterText
{
    public const string KnockedOut = "This Guardian Force is knocked out.";
    public const string SummonActive = "A summon is already active.";
    public const string Charging = "A Guardian Force is already being summoned.";
    public const string Spent = "This Guardian Force has already been summoned in this battle.";
    public const string NoEffect = "This Guardian Force has no available effect.";
    public const string MissingCompatibility = "Summoning requires this character's saved Guardian Force compatibility.";
    public const string NotReady = "This Guardian Force has no completed charge.";
    public const string PhoenixTarget = "Phoenix requires its original enemy group selection.";
    public const string PhoenixRequiresGuardian = "Phoenix Pinion requires at least one acquired Guardian Force.";
    public const string PhoenixFlags = "Phoenix Pinion requires the complete saved FFVIII battle flags.";

    public static string Name(GuardianDefinition definition, Func<string, string, string> translate)
    {
        string name = definition.Name!;
        if (definition.Unlock == GuardianUnlock.Always || name != definition.Unlock.ToString())
        {
            return name;
        }
        return translate("guardian.roster.unlock." + name.ToLowerInvariant(), name);
    }

    public static string Rejection(string reason, Func<string, string, string>? localize)
    {
        string? key = reason switch
        {
            KnockedOut => "guardian.roster.blocked.ko",
            Charging or SummonActive => "guardian.roster.blocked.charging",
            Spent => "guardian.roster.blocked.spent",
            NoEffect => "guardian.roster.blocked.effect",
            MissingCompatibility => "guardian.roster.blocked.compatibility",
            NotReady => "guardian.roster.blocked.unready",
            PhoenixTarget => "guardian.roster.blocked.pinion.target",
            PhoenixRequiresGuardian => "guardian.roster.blocked.pinion.acquired",
            PhoenixFlags => "guardian.roster.blocked.pinion.flags",
            _ => null
        };
        return key is null ? reason : SystemTextCatalog.Translate(localize, key, reason);
    }
}
