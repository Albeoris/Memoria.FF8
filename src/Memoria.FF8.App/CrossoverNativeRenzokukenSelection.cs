using System.Text.Json.Serialization;
using Memoria.FF8.Assets;
using Memoria.FF7.Runtime;
using Memoria.FF8.Runtime;

namespace Memoria.FF8;

internal sealed record CrossoverNativeRenzokukenPlan(ushort Variant, byte? Finisher)
{
    public static Ff7BattleGuestPhysicalHit ProjectContact(CrossoverFf8BattleKit kit, short timing)
    {
        byte power = kit.ReadLimitFamily(BattleLimitFamily.Renzokuken)?.RenzokukenPower ?? kit.RenzokukenPower;
        if (timing is not (0 or 1 or >= 20 and <= 32) || power == 0)
        {
            throw new InvalidDataException("The guest Renzokuken contact requires its original trigger timing and character power.");
        }
        // 485160 command251 takes character byte33. The host profile uses the same 20-to-8 conversion as Gunblade.
        return ProjectPhysicalStrike(kit, power, timing / 20 + 2, false);
    }

    internal static Ff7BattleGuestPhysicalHit ProjectPhysicalStrike(CrossoverFf8BattleKit kit, byte nativePower, int multiplier, bool critical)
    {
        byte power = CrossoverGunbladeHostAttack.ProjectPhysicalPower(nativePower, multiplier);
        Ff7BattleDamageAction attack = new(0x11, power, 255, ForceCritical: critical, UsePhysicalStats: true) { SuppressCritical = true, AlwaysHits = true };
        return new(CrossoverGunbladeHostAttack.ProjectPhysicalSource(kit), attack, 0);
    }
}

internal sealed record CrossoverNativeRenzokukenSelection([property: JsonRequired] NativeBattleRandomState Random, long? ReadyTick = null, byte Crisis = 0)
{
    public static IReadOnlyList<ushort> ReadDefaultTargetSelectors(BattleAssets assets)
    {
        // Host enemies use the selector bank shared by ordinary FFVIII enemies.
        return assets.ReadNativeRenzokukenMagicIds(0);
    }

    public static CrossoverNativeRenzokukenSelection Begin(long requestId, int formationId)
    {
        // The FFVII encounter has no FFVIII entry seed. Profile 1 derives one from the immutable host occurrence.
        return new(NativeBattleRandomState.Initialize(unchecked((byte)(requestId ^ formationId))));
    }

    public CrossoverNativeRenzokukenSelection ObserveReady(long tick, Ff7BattleAiActor source, int deadParty, bool disabled, CrossoverFf8BattleKit kit, ushort? savedStatuses = null, uint? battleStatuses = null)
    {
        if (ReadyTick == tick)
        {
            return this;
        }
        if (tick < 0 || ReadyTick > tick)
        {
            throw new InvalidDataException("The guest Limit readiness must follow its native command and host clock.");
        }
        byte crisis = CrossoverGuestAbilityCatalog.SelectLimitLevel(kit, source, deadParty, disabled, Random, out NativeBattleRandomState random, savedStatuses, battleStatuses);
        return new(random, tick, crisis);
    }

    public CrossoverNativeRenzokukenSelection Select(byte finisherFlags, IReadOnlyList<ushort> targetMagicIds, out CrossoverNativeRenzokukenPlan plan)
    {
        if (ReadyTick is null || Crisis is < 1 or > 4 || targetMagicIds.Count != 7)
        {
            throw new InvalidOperationException("The guest Renzokuken needs a retained original Crisis selection.");
        }
        NativeBattleRandomState random = Random.Draw(out byte variant).Draw(out byte finisherRoll);
        byte? finisher = null;
        if (NativeBattleRenzokukenRules.HasFinisher(Crisis, finisherRoll) && finisherFlags != 0)
        {
            random = random.Draw(out byte learnedRoll);
            finisher = NativeBattleRenzokukenRules.Finisher(finisherFlags, learnedRoll);
        }
        plan = new(targetMagicIds[Crisis + (variant & 1) + 1], finisher);
        return new(random);
    }

    public void Validate(long hostTick)
    {
        if (Random is null || ReadyTick is < 0 || ReadyTick > hostTick || Crisis > 4 || ReadyTick is null && Crisis != 0)
        {
            throw new InvalidDataException("The saved guest Limit selection contradicts the host clock.");
        }
        Random.Validate();
    }
}
