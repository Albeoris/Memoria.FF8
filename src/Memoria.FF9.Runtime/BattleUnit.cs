using Memoria.FF9.Formats;
using Memoria.FF9.Resources;

namespace Memoria.FF9.Runtime;

[Flags]
public enum BattleCondition : uint
{
    Petrify = 1,
    Venom = 1 << 1,
    Virus = 1 << 2,
    Silence = 1 << 3,
    Blind = 1 << 4,
    Trouble = 1 << 5,
    Zombie = 1 << 6,
    EasyKill = 1 << 7,
    Death = 1 << 8,
    LowHp = 1 << 9,
    Confuse = 1 << 10,
    Berserk = 1 << 11,
    Stop = 1 << 12,
    AutoLife = 1 << 13,
    Trance = 1 << 14,
    Defend = 1 << 15,
    Poison = 1 << 16,
    Sleep = 1 << 17,
    Regen = 1 << 18,
    Haste = 1 << 19,
    Slow = 1 << 20,
    Float = 1 << 21,
    Shell = 1 << 22,
    Protect = 1 << 23,
    Heat = 1 << 24,
    Freeze = 1 << 25,
    Vanish = 1 << 26,
    Doom = 1 << 27,
    Mini = 1 << 28,
    Reflect = 1 << 29,
    Jump = 1 << 30,
    GradualPetrify = 1u << 31
}

[Flags]
public enum BattleImpactSymbol
{
    None = 0,
    Miss = 1,
    Guard = 2,
    Death = 4
}

[method: System.Text.Json.Serialization.JsonConstructor]
public readonly record struct BattleImpact(int Frame, int? Damage, bool Critical, int Motion)
{
    public BattleImpactSymbol Symbols { get; init; } = Damage.HasValue ? BattleImpactSymbol.None : BattleImpactSymbol.Miss;
    public int? MpDamage { get; init; }
    public bool DirectHp { get; init; }
    public bool ShowZeroHp { get; init; }
    public bool HasHitMotion { get; init; } = Damage > 0;
}

public sealed partial class BattleUnit
{
    private readonly uint clearOnDeath;
    private readonly uint innatePermanent;
    private readonly uint innateImmunity;
    private bool statusesReset;

    internal BattleUnit(int slot, int position, PartyMember member, PartyCatalog catalog, bool backAttack, bool gauge, BattleGuest? guest = null)
    {
        Slot = slot;
        MasterSlot = slot;
        Position = position;
        Member = member;
        Guest = guest;
        (innatePermanent, innateImmunity) = SupportStatuses();
        innatePermanent |= (uint)(guest?.Permanent ?? 0);
        clearOnDeath = catalog.Statuses[8].Clear;
        Row = backAttack ? member.Row ^ 1 : member.Row;
        Heading = backAttack ? 0 : 180;
        Level = member.Level;
        MaxHp = member.MaxHp;
        MaxMp = member.MaxMp;
        Hp = member.Hp;
        EnteredAlive = Hp > 0;
        Mp = member.Mp;
        Status = (uint)member.Status | PermanentStatuses;
        if (Supports(SupportAbility.AutoLife))
        {
            Status |= (uint)BattleCondition.AutoLife;
        }
        GaugeEnabled = gauge;
        Trance = gauge ? member.Trance : 0;
        Elements = guest?.Elements ?? new BattleElementDefense(0, 0, 0, 0);
        foreach (int item in member.Equipment.Where(item => guest == null && item != byte.MaxValue))
        {
            ItemBonus bonus = catalog.Bonuses[catalog.Items[item].Bonus];
            Elements = new BattleElementDefense((byte)(Elements.Immune | bonus.Elements.Immune), (byte)(Elements.Absorb | bonus.Elements.Absorb), (byte)(Elements.Half | bonus.Elements.Half), (byte)(Elements.Weak | bonus.Elements.Weak));
            ElementBoost |= bonus.ElementBoost;
        }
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
        if (guest != null)
        {
            Weapon = Weapon with { Category = guest.LongRange ? 0 : 1, Program = 1, Power = member.Attack, Element = guest.WeaponElements, AddedStatus = 0, Rate = 0 };
        }
        UpdateHealth();
        StartsPaused = MotionPaused;
    }

    internal BattleUnit(int slot, BattleSpawn spawn, BattleMonster monster, PartyCatalog catalog, bool preemptive)
    {
        Slot = slot;
        MasterSlot = spawn.Multiple ? 4 : slot;
        clearOnDeath = catalog.Statuses[8].Clear;
        Position = slot;
        Heading = ((spawn.Rotation + (preemptive ? 180 : 0)) & 4095) % 360;
        Monster = monster;
        stealItems = monster.StealItems.ToArray();
        Row = 2;
        Level = monster.Level;
        MaxHp = Hp = monster.MaxHp;
        MaxMp = Mp = monster.MaxMp;
        innatePermanent = monster.PermanentStatuses;
        Status = monster.InitialStatuses | PermanentStatuses;
        Elements = monster.Elements;
        innateImmunity = monster.ImmuneStatuses;
        Dexterity = monster.Dexterity;
        Strength = monster.Strength;
        Magic = monster.Magic;
        Spirit = monster.Spirit;
        Defense = monster.Defense;
        Evasion = monster.Evasion;
        MagicDefense = monster.MagicDefense;
        MagicEvasion = monster.MagicEvasion;
        Targetable = spawn.Targetable;
        HiddenMeshes = ScriptMeshes = monster.Meshes[0];
        TargetBone = monster.CameraBones[3];
        UpdateHealth();
        StartsPaused = MotionPaused;
    }

    public int Slot { get; }
    public int MasterSlot { get; }
    public int Position { get; }
    public int Heading { get; internal set; }
    internal void FaceOpponent() => Heading = IsPlayer ? 180 : 0;
    public int Mask => 1 << Slot;
    public PartyMember? Member { get; }
    public BattleGuest? Guest { get; private set; }
    public int? AutomaticAbility { get; internal set; }
    internal BattleCondition? GuestExitStatus { get; private set; }
    public BattleMonster? Monster { get; }
    public ItemWeapon? Weapon { get; private set; }
    public bool IsPlayer => Member != null;
    public bool Active { get; internal set; } = true;
    public int Row { get; internal set; }
    public int Level { get; }
    public int MaxHp { get; internal set; }
    public int MaxMp { get; internal set; }
    public int Hp { get; internal set; }
    public int Mp { get; internal set; }
    public uint Status
    {
        get;
        internal set
        {
            if (((field ^ value) & (uint)BattleCondition.Mini) != 0)
            {
                SetScale((value & (uint)BattleCondition.Mini) != 0 ? 2048 : 4096);
            }
            field = value;
        }
    }

    public bool GaugeEnabled { get; private set; }
    public int Trance { get; internal set; }
    public bool TranceModel { get; internal set; }
    public BattleElementDefense Elements { get; internal set; }
    public int ElementBoost { get; }
    internal BattleCondition AutomaticImmunity { get; set; }
    public uint ImmuneStatuses => (statusesReset ? 0 : innateImmunity | (uint)(Guest?.Immune ?? 0)) | (uint)AutomaticImmunity;
    public uint PermanentStatuses => statusesReset ? 0 : innatePermanent;
    internal int[] StatusTime { get; private set; } = new int[32];
    internal int[] PulseTime { get; private set; } = new int[32];
    public int Dexterity { get; private set; }
    public int Strength { get; internal set; }
    public int Magic { get; internal set; }
    public int Spirit { get; private set; }
    public int Defense { get; internal set; }
    public int Evasion { get; internal set; }
    public int MagicDefense { get; internal set; }
    public int MagicEvasion { get; internal set; }
    public int MaxAtb => (60 - Dexterity) * 160;
    public int Atb { get; internal set; }
    public bool Targetable { get; internal set; }
    public BattleImpact? LastImpact { get; internal set; }

    internal bool MotionPaused => Has(BattleCondition.Petrify | BattleCondition.Venom | BattleCondition.Stop | BattleCondition.Freeze);
    internal bool StartsPaused { get; set; }
    internal int AnimationFrame { get; set; }
    internal int TextureFrame { get; set; }
    internal int VanishedMeshes => Has(BattleCondition.Vanish) ? Monster?.Meshes[1] ?? ushort.MaxValue : 0;

    public bool Hidden { get; internal set; }
    public bool ShadowVisible { get; internal set; } = true;
    public int? SequenceFade { get; internal set; }
    public int Scale { get; internal set; } = 4096;
    internal int ShadowScale { get; private set; } = 4096;

    internal void SetScale(int scale)
    {
        Scale = scale;
        ShadowScale = scale;
    }

    public int StandAnimation { get; internal set; }
    public Dictionary<int, TexturePlayback> TextureAnimations { get; } = new() { [2] = new TexturePlayback(0, true) };
    public int? AttachedTo { get; internal set; }
    public int AttachmentBone { get; internal set; }
    public byte TargetBone { get; internal set; }
    internal bool BonusRegistered { get; set; }

    // Effects can show or hide a model without writing the mask read by
    // the event interpreter. A subsequent script command edits both masks.
    public int HiddenMeshes { get; internal set; }
    internal int ScriptMeshes { get; private set; }

    internal void SetScriptMeshes(int mask, bool hide)
    {
        ScriptMeshes = hide ? ScriptMeshes | mask : ScriptMeshes & ~mask;
        HiddenMeshes = hide ? HiddenMeshes | mask : HiddenMeshes & ~mask;
    }

    internal bool EnteredAlive { get; private set; }
    public bool Expelled { get; internal set; }
    public BattleKnockoutPose? Knockout { get; internal set; }
    internal bool FellFromLowHp { get; private set; }
    public bool Alive => Hp > 0 && !Has(BattleCondition.Death);
    internal bool CanReact => Active && Alive && IsPlayer && !Has(BattleCondition.Petrify | BattleCondition.Venom | BattleCondition.Stop | BattleCondition.Freeze | BattleCondition.Jump);
    internal BattleUnit? CoveredAlly { get; set; }
    internal bool Covered { get; set; }
    public bool CanAct => Charging && !Has(BattleCondition.Venom | BattleCondition.Sleep | BattleCondition.Freeze);
    internal bool Charging => Active && Alive && !Has(BattleCondition.Petrify | BattleCondition.Stop | BattleCondition.Jump);
    internal bool CanFight => Active && Alive && !Has(BattleCondition.Petrify | BattleCondition.Venom | BattleCondition.Stop);
    internal bool CanEvade => !Has(BattleCondition.Petrify | BattleCondition.Venom | BattleCondition.Virus | BattleCondition.Blind | BattleCondition.Confuse | BattleCondition.Stop | BattleCondition.Sleep | BattleCondition.Freeze);
    internal bool Queued { get; set; }

    internal bool CanPlayHitMotion(BattleUnit source, int category = 0, uint weaponStatus = 0)
    {
        const BattleCondition immobile = BattleCondition.Petrify | BattleCondition.Venom | BattleCondition.Death | BattleCondition.Stop | BattleCondition.Freeze | BattleCondition.Jump;
        return this != source && CoveredAlly == null && (category & 64) == 0 && (weaponStatus & (uint)immobile) == 0 && !Has(immobile | BattleCondition.Defend);
    }

    internal void ShowImpact(int frame, int? damage, bool critical, int type, int? mpDamage = null, BattleImpactSymbol symbols = BattleImpactSymbol.None, bool directHp = false, bool showZeroHp = false, bool hitMotion = false)
    {
        int motion;
        if (IsPlayer)
        {
            motion = (type & 0x81) == 0x81 ? 3 : 2;
        }
        else
        {
            motion = Hp == 0 && (Monster!.Flags & 2) != 0 ? 3 : 2 + StandAnimation;
        }
        if (damage == null && (symbols & BattleImpactSymbol.Guard) == 0)
        {
            symbols |= BattleImpactSymbol.Miss;
        }
        if (IsPlayer && Alive && hitMotion)
        {
            Stance = new BattleStance(motion, 0, CommandIdle);
        }
        LastImpact = new BattleImpact(frame, damage, critical, motion) { MpDamage = mpDamage, Symbols = symbols, DirectHp = directHp, ShowZeroHp = showZeroHp, HasHitMotion = hitMotion };
    }

    internal void ResetStatuses()
    {
        statusesReset = true;
        Status = 0;
        Array.Clear(StatusTime);
        Array.Clear(PulseTime);
    }

    internal bool Has(BattleCondition condition) => (Status & (uint)condition) != 0;

    internal event Action<BattleUnit>? LifeChanged;

    internal static int ChangedElements(BattleElementDefense previous, BattleElementDefense current)
    {
        return (previous.Immune ^ current.Immune) | (previous.Absorb ^ current.Absorb) | (previous.Half ^ current.Half) | (previous.Weak ^ current.Weak);
    }

    internal void RefreshGuest(BattleGuest next)
    {
        BattleGuest current = Guest ?? throw new InvalidOperationException("Only a visitor can refresh a source loadout.");
        PartyMember previous = current.Stats;
        PartyMember fresh = next.Stats;
        if (fresh.MaxHp <= 0 || fresh.Dexterity is < 0 or >= 60 || fresh.Spirit <= 0)
        {
            throw new InvalidDataException("Invalid guest stats after resource payment.");
        }

        // Keep battle-local changes, including scripted stat overrides, and
        // scale a partially filled gauge without resetting a queued turn.
        int maximum = MaxAtb;
        Dexterity = previous.Dexterity = fresh.Dexterity;
        Atb = (int)((long)Atb * MaxAtb / maximum);
        Spirit = previous.Spirit = fresh.Spirit;
        Strength = Math.Max(0, Strength + fresh.Strength - previous.Strength);
        Magic = Math.Max(0, Magic + fresh.Magic - previous.Magic);
        Defense = Math.Max(0, Defense + fresh.Defense - previous.Defense);
        Evasion = Math.Max(0, Evasion + fresh.Evasion - previous.Evasion);
        MagicDefense = Math.Max(0, MagicDefense + fresh.MagicDefense - previous.MagicDefense);
        MagicEvasion = Math.Max(0, MagicEvasion + fresh.MagicEvasion - previous.MagicEvasion);
        if (MaxHp == previous.MaxHp)
        {
            MaxHp = fresh.MaxHp;
            Hp = Math.Min(Hp, MaxHp);
        }
        previous.MaxHp = fresh.MaxHp;
        previous.Strength = fresh.Strength;
        previous.Magic = fresh.Magic;
        previous.Defense = fresh.Defense;
        previous.Evasion = fresh.Evasion;
        previous.MagicDefense = fresh.MagicDefense;
        previous.MagicEvasion = fresh.MagicEvasion;
        previous.Attack = fresh.Attack;
        int changed = ChangedElements(current.Elements, Elements);
        byte Merge(byte active, byte projected) => (byte)((active & changed) | (projected & ~changed));
        Elements = new BattleElementDefense(Merge(Elements.Immune, next.Elements.Immune), Merge(Elements.Absorb, next.Elements.Absorb), Merge(Elements.Half, next.Elements.Half), Merge(Elements.Weak, next.Elements.Weak));
        Weapon = Weapon! with { Power = previous.Attack, Element = next.WeaponElements };
        Guest = next with { Stats = previous, Spells = current.Spells, Reproject = current.Reproject };
        UpdateHealth();
    }

    internal void UpdateHealth()
    {
        bool wasDead = Has(BattleCondition.Death);
        if (Hp == 0 && !wasDead)
        {
            FellFromLowHp = Has(BattleCondition.LowHp);
        }
        Status &= ~(uint)(BattleCondition.Death | BattleCondition.LowHp);
        if (Hp == 0)
        {
            Status = (Status & (~clearOnDeath | PermanentStatuses)) | (uint)BattleCondition.Death;
            Atb = 0;
        }
        else if (IsPlayer && Hp * 6 <= MaxHp)
        {
            Status |= (uint)BattleCondition.LowHp;
        }

        if (wasDead != Has(BattleCondition.Death))
        {
            LifeChanged?.Invoke(this);
        }
    }

    internal void PrepareVictory()
    {
        if (Guest != null)
        {
            GuestExitStatus = (BattleCondition)Status;
        }
        // Keep the persistent ailments, KO, critical HP, trance and any permanent effects.
        const uint temporary = 0xbfffbc00;
        Status &= ~temporary | PermanentStatuses;
        if (CanFight)
        {
            FaceOpponent();
        }
    }

    internal void Commit()
    {
        if (Member != null)
        {
            Member.Hp = Hp;
            Member.Mp = Mp;
            Member.Status = ExitStatus(Status, Expelled, Supports(SupportAbility.GuardianMog));
            Member.Trance = BattleTrance.Exit(Trance, Has(BattleCondition.Trance));
        }
    }

    internal static int ExitStatus(uint status, bool expelled, bool guardianMog) => !expelled && guardianMog ? 0 : (int)(status & 127);
}

public enum BattleActionKind
{
    Attack,
    Defend,
    EnemyCommand,
    ScriptSequence,
    Counter,
    Death,
    Trance,
    Item,
    Spell,
    Steal,
    Throw,
    Jump,
    Spear
}

public sealed record BattleAction(int Frame, BattleActionKind Kind, int Slot, int TargetMask, int Ability, int Program, int Damage, bool Miss, bool Critical);
