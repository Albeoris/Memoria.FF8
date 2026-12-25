using Memoria.FF7.Runtime;
using Memoria.FF8.Runtime;

namespace Memoria.FF8;

internal sealed partial class CrossoverGuestHostActions : IFf7BattleGuestOrdinaryCommands
{
    public bool UsesWeaponAttack(ushort ability) => ability == CrossoverGuestAbilityCatalog.Key(28, 0);

    public bool PreservesOriginDefend(ushort ability) => (ability >> 8) == 254;

    public int ProjectTargetLevel(int currentLevel, byte power, int maximumLevel) => NativeBattleOrdinaryCommandRules.ProjectLevel(currentLevel, power, maximumLevel);

    public string? ReadOrdinaryInvocationFailure(ushort ability) => ability >> 8 == 38 ? MiniMogUnavailableReason() : null;

    private string? MiniMogUnavailableReason()
    {
        if (encounter.PocketStation is not { } pocket || encounter.CurrentGil is not { } gil)
        {
            return "MiniMog requires the saved PocketStation and Gil wallets.";
        }
        if (!NativeBattleMiniMogRules.IsAvailable(pocket, encounter.Preferences.ChocoboWorldMode, encounter.ChocoboRewards))
        {
            return assets.ReadNativeGlobalBattleMessages()[72];
        }
        uint balance = encounter.Working.DreamEnabled ? gil.PastGil : gil.Gil;
        return balance < MiniMogGilCost() ? assets.ReadNativeGlobalBattleMessages()[53] : null;
    }

    private uint MiniMogGilCost()
    {
        IEnumerable<int> levels = host.Actors.Where(actor => actor.Actor.Slot < 3 && (actor.Actor.Conditions & 8) != 0)
            .Select(actor => encounter.GuestAt(actor.Actor.Slot)?.kit.Level ?? actor.Actor.Level ?? throw new InvalidDataException("MiniMog requires each occupied party member's level."));
        return NativeBattleMiniMogRules.GilCost(levels);
    }

    private void SpendMiniMogGil()
    {
        string? reason = MiniMogUnavailableReason();
        if (reason is not null || encounter.CurrentGil is not { } gil)
        {
            throw new InvalidOperationException(reason ?? "MiniMog has no source wallet.");
        }
        uint cost = MiniMogGilCost();
        encounter.CurrentGil = encounter.Working.DreamEnabled ? gil with { PastGil = gil.PastGil - cost } : gil with { Gil = gil.Gil - cost };
    }

    public void ApplyOrdinaryContact(ushort ability, int targetSlot)
    {
        if (ability >> 8 != 38 || encounter.GuestAt(targetSlot) is not { } recipient || (host.GetOriginSavedStatuses(targetSlot) & 1) != 0)
        {
            return;
        }
        NativePocketStationState pocket = encounter.PocketStation ?? throw new InvalidDataException("MiniMog lost its source PocketStation state.");
        NativeCharacterVitals vitals = encounter.Working;
        CrossoverGuestGuardianProgress progress = encounter.GuardianProgress;
        foreach (int id in vitals.Records[recipient.kit.RecordRow].Junction.GuardianForceAssignments.Where(vitals.IsGuardianAvailable))
        {
            ushort before = progress.GuardianHp(vitals, id);
            ushort maximum = vitals.Definitions.GuardianForceMaximum(id, vitals.GuardianForces[id]);
            ushort hp = NativeBattleMiniMogRules.RecoverGuardian(before, maximum, pocket.Level);
            if (hp != before)
            {
                progress = progress.WithGuardianHp(vitals, id, hp);
            }
        }
        encounter.GuardianProgress = progress;
    }

    public string? ReadOrdinaryCompletionMessage(ushort ability) => ability >> 8 == 38 ? assets.ReadNativeGlobalBattleMessages()[54] : null;

    public Ff7BattleGuestCompletionCost CompletionCost(ushort ability, int currentHp, int maximumHp)
    {
        return (ability >> 8) switch
        {
            28 => new(NativeBattleOrdinaryCommandRules.DarksideCost(maximumHp)),
            31 => new(currentHp, Eject: true),
            _ => default
        };
    }
}
