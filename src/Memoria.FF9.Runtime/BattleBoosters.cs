using System.Buffers.Binary;

namespace Memoria.FF9.Runtime;

public sealed partial class PartyConfiguration
{
    private bool resetSpeed;

    public bool BattleAssistance { get; internal set; }
    public bool Attack9999 { get; set; }
    public bool NoRandomEncounters { get; set; }

    internal void ResetBoosters()
    {
        BattleAssistance = false;
        Attack9999 = false;
        NoRandomEncounters = false;
        resetSpeed = true;
    }

    public bool TakeSpeedReset()
    {
        bool pending = resetSpeed;
        resetSpeed = false;
        return pending;
    }
}

public sealed partial class FieldState
{
    public bool PreEnding { get; set; }
}

public sealed partial class Ff9Session
{
    /// <summary>Returns the effective setting, including restrictions on the active encounter.</summary>
    public bool SetBattleAssistance(bool enabled)
    {
        if (Battle is { CanChangeAssistance: false })
        {
            return Configuration.BattleAssistance;
        }
        Configuration.BattleAssistance = enabled && !State.PreEnding && State.Ending == null && Battle?.ForbidsAssistance != true;
        if (Configuration.BattleAssistance)
        {
            Battle?.FillAssistedParty();
        }
        return Configuration.BattleAssistance;
    }

    internal void CheckPreEndingAnimation(int actorId, int clip)
    {
        if (State.Map == 2934 && actorId == 2 && clip == 12429)
        {
            State.PreEnding = true;
            Configuration.ResetBoosters();
        }
    }

    internal void ApplyEncounterBooster()
    {
        if (!Configuration.NoRandomEncounters)
        {
            return;
        }
        // These maps also drive encounters from event variables before the next script tick.
        byte[] variables = Machine.MapVariables;
        switch (State.Map)
        {
            case 301:
                variables[29] &= 0x3f;
                break;
            case 302:
                variables[25] &= 0x3f;
                break;
            case 303:
            case 304:
                variables[25] &= 0x1f;
                break;
            case 2921:
                BinaryPrimitives.WriteUInt16LittleEndian(variables.AsSpan(40), 10);
                break;
        }
    }
}

public sealed partial class Ff9Battle
{
    internal bool ForbidsAssistance => Resources.Id is 302 or 155 or 160 or 163 or 4 or 73 or 299;
    internal bool CanChangeAssistance => _escapeFade == 32;

    private bool Assisted(BattleUnit unit) => Configuration.BattleAssistance && unit.IsPlayer;

    internal void FillAssistedParty()
    {
        foreach (BattleUnit unit in Units)
        {
            if (unit.Active && unit.Alive && Assisted(unit))
            {
                unit.Atb = unit.MaxAtb;
                RestoreAssistedVitals(unit);
                if (unit.Has(BattleCondition.Trance))
                {
                    unit.Trance = byte.MaxValue;
                }
            }
        }
    }

    private void RestoreAssistedPartyVitals()
    {
        if (!Configuration.BattleAssistance)
        {
            return;
        }
        foreach (BattleUnit unit in Units)
        {
            if (unit.Active && unit.Alive)
            {
                RestoreAssistedVitals(unit);
            }
        }
    }

    private void RestoreAssistedVitals(BattleUnit unit)
    {
        if (Assisted(unit) && unit.Hp > 0)
        {
            unit.Hp = unit.MaxHp;
            unit.Mp = unit.MaxMp;
            unit.UpdateHealth();
        }
    }

    internal void StartAssistedTrance()
    {
        if (!Configuration.BattleAssistance || _currentCommand != null || Performance != null)
        {
            return;
        }
        foreach (BattleUnit unit in Units)
        {
            if (unit.Active && unit.IsPlayer && unit.GaugeEnabled && BattleTrance.CanEnter((BattleCondition)unit.Status))
            {
                ChangeTrance(unit, true);
            }
        }
    }

    internal int FinalHpDamage(BattleUnit actor, int command, int amount, bool damageAtZero = false)
    {
        // A zero damage roll is still a hit. Status and MP-only calculations also return zero.
        bool hit = amount > 0 || amount == 0 && damageAtZero;
        return Configuration.Attack9999 && actor.IsPlayer && command is not (>= 41 and <= 44) && hit ? NativeDamageLimit : amount;
    }

    internal void ApplyHpDamage(BattleUnit target, int amount, bool direct = false)
    {
        // Ordinary nonlethal damage keeps its displayed figure. A fatal hit still knocks out the player.
        if (direct || amount <= 0 || amount >= target.Hp || !Assisted(target))
        {
            target.Hp = Math.Clamp(target.Hp - amount, 0, target.MaxHp);
        }
    }

    internal void ApplyMpDamage(BattleUnit target, int amount)
    {
        if (amount <= 0 || !Assisted(target))
        {
            target.Mp = Math.Clamp(target.Mp - amount, 0, target.MaxMp);
        }
    }
}
