using Memoria.FF9.Formats;
using Memoria.FF9.Resources;

namespace Memoria.FF9.Runtime;

public sealed class BattleUnit
{
    internal const uint Death = 1u << 8;
    internal const uint LowHp = 1u << 9;
    internal const uint Defend = 1u << 15;

    internal BattleUnit(int slot, PartyMember member, PartyCatalog catalog)
    {
        Slot = slot;
        Member = member;
        Row = member.Row;
        Level = member.Level;
        MaxHp = member.MaxHp;
        MaxMp = member.MaxMp;
        Hp = member.Hp;
        Mp = member.Mp;
        Status = (uint)member.Status;
        Dexterity = member.Dexterity;
        Strength = member.Strength;
        Magic = member.Magic;
        Spirit = member.Spirit;
        Defense = member.Defense;
        Evasion = member.Evasion;
        MagicDefense = member.MagicDefense;
        MagicEvasion = member.MagicEvasion;
        Targetable = true;
        if (member.Equipment.Length == 0 || (uint)member.Equipment[0] >= catalog.Weapons.Length)
        {
            throw new NotSupportedException($"Missing weapon for party slot {slot}.");
        }

        Weapon = catalog.Weapons[member.Equipment[0]];
        UpdateHealth();
    }

    internal BattleUnit(int slot, BattleSpawn spawn, BattleMonster monster)
    {
        Slot = slot;
        Monster = monster;
        Row = 2;
        Level = monster.Level;
        MaxHp = Hp = monster.MaxHp;
        MaxMp = Mp = monster.MaxMp;
        Status = monster.InitialStatuses | monster.PermanentStatuses;
        Dexterity = monster.Dexterity;
        Strength = monster.Strength;
        Magic = monster.Magic;
        Spirit = monster.Spirit;
        Defense = monster.Defense;
        Evasion = monster.Evasion;
        MagicDefense = monster.MagicDefense;
        MagicEvasion = monster.MagicEvasion;
        Targetable = spawn.Targetable;
        HiddenMeshes = monster.Meshes[0];
        UpdateHealth();
    }

    public int Slot { get; }
    public int Mask => 1 << Slot;
    public PartyMember? Member { get; }
    public BattleMonster? Monster { get; }
    public ItemWeapon? Weapon { get; }
    public bool IsPlayer => Member != null;
    public int Row { get; }
    public int Level { get; }
    public int MaxHp { get; }
    public int MaxMp { get; }
    public int Hp { get; internal set; }
    public int Mp { get; internal set; }
    public uint Status { get; internal set; }
    public int Dexterity { get; }
    public int Strength { get; }
    public int Magic { get; }
    public int Spirit { get; }
    public int Defense { get; }
    public int Evasion { get; }
    public int MagicDefense { get; }
    public int MagicEvasion { get; }
    public int MaxAtb => (60 - Dexterity) * 160;
    public int Atb { get; internal set; }
    public bool Targetable { get; internal set; }
    public bool Hidden { get; internal set; }
    public bool ShadowVisible { get; internal set; } = true;
    public int HiddenMeshes { get; internal set; }
    public bool Alive => Hp > 0 && (Status & Death) == 0;
    public bool CanAct => Alive && Targetable && !Hidden && (Status & ((1u << 0) | (1u << 1) | (1u << 12) | (1u << 17))) == 0;
    internal bool Queued { get; set; }

    internal void UpdateHealth()
    {
        Status &= ~(Death | LowHp);
        if (Hp == 0)
        {
            Status |= Death;
            Atb = 0;
        }
        else if (IsPlayer && Hp * 6 <= MaxHp)
        {
            Status |= LowHp;
        }
    }

    internal void Commit()
    {
        if (Member != null)
        {
            Member.Hp = Hp;
            Member.Mp = Mp;
            Member.Status = (int)(Status & 127);
        }
    }
}

public enum BattleActionKind
{
    Attack,
    Defend,
    EnemyCommand,
    ScriptSequence
}

public sealed record BattleAction(int Frame, BattleActionKind Kind, int Slot, int TargetMask, int Ability, int Program, int Damage, bool Miss, bool Critical);
