using Memoria.FF7.Runtime;
using Memoria.FF8.Runtime;

namespace Memoria.FF8;

internal sealed partial class CrossoverGuestHostActions : IFf7BattleGuestOrdinaryCommands
{
    public bool UsesWeaponAttack(ushort ability) => ability == CrossoverGuestAbilityCatalog.Key(28, 0) || ConsumesDarkness(ability);

    public bool ConsumesDarkness(ushort ability) => ability == CrossoverGuestAbilityCatalog.Key(EngineGuardianAbilities.SightUnseeingCommand, 0);

    private static bool IsTaunt(ushort ability) => ability == CrossoverGuestAbilityCatalog.Key(EngineGuardianAbilities.TauntCommand, 0);

    public bool HidesBehindAlly(int hitPoints, int maximumHp)
    {
        return hitPoints > 0 && BattleCombatant.IsBelowQuarterHitPointThreshold(hitPoints, maximumHp, encounter.InclusiveLowHitPointThreshold) &&
            encounter.Working.HasEquippedPassive(kit.RecordRow, EngineGuardianAbilities.Hide);
    }

    public bool PreservesOriginDefend(ushort ability) => (ability >> 8) == 254;

    public int ProjectTargetLevel(int currentLevel, byte power, int maximumLevel) => NativeBattleOrdinaryCommandRules.ProjectLevel(currentLevel, power, maximumLevel);

    public string? ReadOrdinaryInvocationFailure(ushort ability)
    {
        if (ConsumesDarkness(ability) && (host.Actors.Single(actor => actor.Actor.Slot == ActorSlot).Actor.Statuses & Ff7NativeBattleActionResolver.Darkness) == 0)
        {
            return "Sight Unseeing requires Blind.";
        }
        return ability >> 8 == 38 ? MiniMogUnavailableReason() : null;
    }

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

    private byte? MoogleDanceLevel(ushort ability)
    {
        if (ability >> 8 == 38)
        {
            return encounter.PocketStation?.Level ?? throw new InvalidDataException("MiniMog lost its source PocketStation state.");
        }
        if (!IsGuardianForceAbility(ability))
        {
            return null;
        }
        CrossoverGuestAbility choice = ReadOriginAbilities().Single(entry => entry.Key == ability);
        if (choice.NativeAction?.SummonEffect is not { Kind: GuardianEffectKind.MiniMog })
        {
            return null;
        }
        int level = choice.AbilityLevel ?? throw new InvalidDataException("A summoned Moogle Dance requires the active Guardian Force level.");
        return (byte)Math.Clamp(level, 1, 100);
    }

    public void ApplyOrdinaryContact(ushort ability, int targetSlot)
    {
        if (MoogleDanceLevel(ability) is not byte level || encounter.GuestAt(targetSlot) is not { } recipient || (host.GetOriginSavedStatuses(targetSlot) & 1) != 0)
        {
            return;
        }
        NativeCharacterVitals vitals = encounter.Working;
        CrossoverGuestGuardianProgress progress = encounter.GuardianProgress;
        foreach (int id in vitals.Records[recipient.kit.RecordRow].Junction.GuardianForceAssignments.Where(vitals.IsGuardianAvailable))
        {
            ushort before = progress.GuardianHp(vitals, id);
            ushort maximum = vitals.Definitions.GuardianForceMaximum(id, vitals.GuardianForces[id]);
            ushort hp = NativeBattleMiniMogRules.RecoverGuardian(before, maximum, level);
            if (hp != before)
            {
                progress = progress.WithGuardianHp(vitals, id, hp);
            }
        }
        encounter.GuardianProgress = progress;
    }

    public string? ReadOrdinaryCompletionMessage(ushort ability) => MoogleDanceLevel(ability).HasValue ? assets.ReadNativeGlobalBattleMessages()[54] : null;

    internal bool BloodMagicEquipped => encounter.Working.HasEquippedCommand(kit.RecordRow, EngineGuardianAbilities.BloodMagic);

    private bool UsesBloodMagic(ushort ability)
    {
        return BloodMagicEquipped && !angelWingCast && !IsDrawCast(ability) && kit.Spells.Any(spell => spell.ActionId == ability);
    }

    public Ff7BattleGuestCompletionCost CompletionCost(ushort ability, int currentHp, int maximumHp)
    {
        if (UsesBloodMagic(ability))
        {
            return new(BattleBloodMagic.Cost(maximumHp));
        }
        return (ability >> 8) switch
        {
            28 => new(NativeBattleOrdinaryCommandRules.DarksideCost(maximumHp)),
            31 => new(currentHp, Eject: true),
            _ => default
        };
    }
}
