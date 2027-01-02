using Memoria.FF9.Events;
using Memoria.FF9.Formats;
using Memoria.FF9.Resources;

namespace Memoria.FF9.Runtime;

public enum BattleStartType : byte
{
    BackAttack,
    Preemptive,
    Normal
}

/// <summary>Logical battle clock, command queue and event interpreter for one installed formation.</summary>
public sealed partial class Ff9Battle : IEventHost, IBattleEventHost
{
    private const int ScriptPhase = 1;
    private const int ActivePhase = 4;
    private const int DefeatPhase = 7;
    private const int ClosePhase = 8;
    private const int NormalAtbRate = 10;

    public string CharacterName(PartyMember member) => _guests.GetValueOrDefault(member.Slot)?.Name ?? _progress.CharacterName(Resources.Assets, member);

    private readonly GameProgress _progress;
    private readonly PartyCatalog _catalog;
    private readonly EventProgram _program;
    private readonly GameplayRandom _random;
    private readonly BattleUnit?[] _slots = new BattleUnit?[8];
    private readonly Queue<Command> _commands = [];
    private readonly List<BattleAction> _actions = [];
    private EventMachine _machine;
    private int _previousButtons;
    private int _previousX;
    private bool _inResult;
    private int? _pendingResult;
    private DialogWait? _messageOwner;
    private Command? _currentCommand;
    private bool _initialized;
    private bool _awaitingSummon;
    private int _messageDuration;

    internal readonly record struct Command(BattleActionKind Kind, int Slot, int TargetMask, int Ability, int CommandId = 0, bool ShortSummon = false)
    {
        // Guest battles have no live snapshot contract. The source order belongs only to this turn.
        [System.Text.Json.Serialization.JsonIgnore]
        public BattleGuestCommand? GuestOrder { get; init; }
        public byte CurseElement { get; init; }
        public bool MeteorMiss { get; init; }
        public bool Reaction => CommandId is 49 or 50 or 51 or 52;
        public bool ReturnMagic => CommandId == 50;
        public bool PlayerOrder => Kind is BattleActionKind.Attack or BattleActionKind.Defend or BattleActionKind.Item or BattleActionKind.Spell or BattleActionKind.Steal or BattleActionKind.Throw or BattleActionKind.Jump or BattleActionKind.Spear;
        public bool RequiresActiveTime => CommandId < 48 && (PlayerOrder || Kind == BattleActionKind.EnemyCommand);
        public bool UsesAbility => Kind is not (BattleActionKind.Item or BattleActionKind.Defend or BattleActionKind.Trance or BattleActionKind.ScriptSequence);
    }

    internal bool RetainEffectGraphics { get; }
    internal PartyConfiguration Configuration { get; set; } = new();
    internal bool RandomEncounter { get; init; }

    public Ff9Battle(BattleResources resources, GameProgress progress, PartyCatalog catalog, byte[] globals, int? seed = null, int pattern = -1, bool retainEffectGraphics = true, IBattleGuestProvider? guests = null)
        : this(resources, progress, catalog, globals, seed, pattern, null, retainEffectGraphics, guests)
    {
    }

    private Ff9Battle(BattleResources resources, GameProgress progress, PartyCatalog catalog, byte[] globals, int? seed, int pattern, Snapshot? saved, bool retainEffectGraphics, IBattleGuestProvider? guests = null)
    {
        RetainEffectGraphics = retainEffectGraphics;
        Resources = resources;
        Rig = new Ff9BattleEffectRig(resources.Assets);
        _progress = progress;
        _catalog = catalog;
        _guestProvider = guests;
        _program = EventProgram.Parse(resources.Script);
        _random = progress.Random;
        if (seed is int initial)
        {
            _random.State = (uint)initial;
        }

        _machine = new EventMachine(_program, this, globals, this);
        BattleSceneFlags flags = resources.Scene.Flags;
        Phase = flags.HasFlag(BattleSceneFlags.SpecialStart) ? ScriptPhase : ActivePhase;
        _awaitingSummon = globals[193] != 0;
        if (saved == null)
        {
            // A scripted sub-map overrides the weighted draw after consuming it.
            int rolled = ChoosePattern(resources.Scene.Patterns);
            PatternIndex = pattern == -1 ? rolled : (uint)pattern < resources.Scene.Patterns.Count ? pattern : 0;
            StartType = ChooseStartType(flags);
        }
        else
        {
            if ((uint)saved.Pattern >= resources.Scene.Patterns.Count || !Enum.IsDefined(saved.Start))
            {
                throw new InvalidDataException("Invalid saved battle formation.");
            }
            PatternIndex = saved.Pattern;
            StartType = saved.Start;
        }
        bool ambush = StartType == BattleStartType.BackAttack;
        bool preemptive = StartType == BattleStartType.Preemptive;

        BattlePattern formation = resources.Scene.Patterns[PatternIndex];
        _abilities = BindGuestAbilities(guests, formation);
        Rewards.AbilityPoints = checked((int)formation.AbilityPoints);

        if (progress.Party.Slots.Length != 4)
        {
            throw new InvalidDataException("A battle party must declare four slots.");
        }

        // A sparse field roster is packed into contiguous battle IDs.
        // The script's line number retains the original party position.
        int nextSlot = 0;
        for (int i = 0; i < 4; i++)
        {
            int member = progress.Party.Slots[i];
            if (member == -1)
            {
                continue;
            }

            if ((uint)member >= progress.Party.Members.Length)
            {
                throw new InvalidDataException($"Missing party member {member}.");
            }

            PartyMember story = progress.Party.Members[member];
            BattleGuest? guest = _guests.GetValueOrDefault(member);
            PartyMember player = guest?.Enter(story) ?? story;
            bool gauge = guest == null && BattleTrance.Enabled(player, globals);
            _slots[nextSlot] = new BattleUnit(nextSlot, i, player, catalog, ambush, gauge, guest);
            nextSlot++;
        }

        if (nextSlot == 0)
        {
            throw new InvalidDataException("Battle requires at least one party member.");
        }

        for (int i = 0; i < formation.Spawns.Count; i++)
        {
            BattleSpawn spawn = formation.Spawns[i];
            _slots[i + 4] = new BattleUnit(i + 4, spawn, resources.Scene.Monsters[spawn.MonsterIndex], catalog, preemptive);
        }

        Units = Array.AsReadOnly(_slots.OfType<BattleUnit>().ToArray());
        Actions = _actions.AsReadOnly();
        foreach (BattleUnit unit in Units)
        {
            unit.LifeChanged += OnLifeChanged;
        }
        if (saved != null)
        {
            RestoreState(saved);
            return;
        }

        // The enemy formation consumes its initial gauge rolls before the party.
        foreach (BattleUnit unit in Units.OrderBy(unit => unit.IsPlayer))
        {
            StartStatusTimers(unit, unit.Status);
            if (unit.MaxAtb <= 0)
            {
                throw new InvalidDataException($"Invalid ATB capacity in slot {unit.Slot}.");
            }

            if (unit.IsPlayer && (ambush || preemptive))
            {
                unit.Atb = ambush ? 0 : unit.MaxAtb - 1;
            }
            else
            {
                unit.Atb = _random.Word() % unit.MaxAtb;
                if (!unit.IsPlayer && preemptive && !ambush)
                {
                    unit.Atb = 0;
                }
            }
        }
    }

    private BattleStartType ChooseStartType(BattleSceneFlags flags)
    {
        bool ambush = flags.HasFlag(BattleSceneFlags.BackAttack);
        bool preemptive = false;
        if (Phase == ActivePhase)
        {
            // A back attack consumes the first roll and skips the pre-emptive check.
            int chance = PartyHas(SupportAbility.Alert) ? 0 : ambush ? byte.MaxValue : 24;
            ambush = _random.Byte() < chance;
            preemptive = !ambush && _random.Byte() < (PartyHas(SupportAbility.Initiative) ? 85 : 16);
        }
        return ambush ? BattleStartType.BackAttack : preemptive ? BattleStartType.Preemptive : BattleStartType.Normal;
    }

    private bool PartyHas(SupportAbility ability)
    {
        return _progress.Party.Slots.Any(slot => (uint)slot < _progress.Party.Members.Length && (_guests.GetValueOrDefault(slot)?.Stats ?? _progress.Party.Members[slot]).HasSupport(ability));
    }

    public BattleResources Resources { get; }
    public int PatternIndex { get; }
    public BattleStartType StartType { get; }
    public BattleRewards Rewards { get; private set; } = new();
    public int Camera { get; private set; }
    internal Ff9BattleEffectRig Rig { get; }
    internal BattlePerformance? Performance { get; private set; }
    public BattleCommandTiming? CurrentTiming => Performance?.Timing;
    public bool SequencePlaying => CurrentTiming?.Kind == BattleActionKind.ScriptSequence || _commands.Any(command => command.Kind == BattleActionKind.ScriptSequence);
    public string? BattleMessage { get; private set; }
    public int? ScannedSlot { get; private set; }
    public Dictionary<int, int> MessageValues { get; } = [];
    public IReadOnlyList<BattleUnit> Units { get; }

    internal BattleAttachment? VisualAttachment(BattleUnit unit)
    {
        BattleAttachment? profile = Resources.Attachment is { } initial && initial.Child == unit.Slot ? initial : null;
        if (unit.AttachedTo is not int owner)
        {
            return profile;
        }
        return new BattleAttachment(owner, unit.Slot, unit.AttachmentBone, profile?.Offset ?? 0);
    }
    public IReadOnlyList<BattleAction> Actions { get; }
    public int RainStrength => Math.Clamp(_progress.RainStrength, 0, 31);
    public int ActiveMask => Units.Where(unit => unit.Active).Sum(unit => unit.Mask);
    public BattleActionKind SelectedAction { get; private set; } = BattleActionKind.Attack;
    public int Frame { get; private set; }
    public int Phase { get; private set; }
    public int Result { get; private set; }
    public bool VictoryPose { get; private set; }
    public bool Finished { get; private set; }
    public int? ReadySlot => _readyOrder.Count == 0 ? null : _readyOrder[0];
    public int SelectedTarget { get; private set; } = -1;
    public string? Message { get; private set; }
    public ScreenFade? Fade { get; private set; }
    public int? NextMap { get; private set; }

    public void Tick(FieldInput input = default)
    {
        if (Finished)
        {
            return;
        }

        // A direct simulation step (including a headless resume) leaves the camera.
        entryStage = EntryStage.None;
        HudHidden = input.BattleMenu && (input.Buttons & Ff9Session.SpecialButton) != 0 && !(_aiming && CanGroup) && Interaction == null && ActiveSeries == null && Dialog == null;
        UpdateVoiceStatuses();
        if (TickGuestInteraction(input))
        {
            return;
        }
        TickStances();
        _progress.TickTimer(Ff9Session.FieldTicksPerBattleTick);
        if (_messageDuration > 0)
        {
            _messageDuration = Math.Max(0, _messageDuration - Ff9Session.FieldTicksPerBattleTick);
            if (_messageDuration == 0)
            {
                NextInspectionPage();
            }
        }

        if (ActiveSeries == null)
        {
            CheckEscape(input.Buttons);
            int pressed = input.Buttons & ~_previousButtons;
            if (Dialog is { } dialog)
            {
                TickDialog(dialog, pressed);
            }
            else if (!HudHidden && input.BattleMenu && Phase == ActivePhase && (pressed & AutoAttackButton) != 0)
            {
                AutoAttack = !AutoAttack;
                ResetSelection();
            }
            else if (AutoAttack)
            {
                if (!_escapeHeld && ReadySlot is int ready && Units.FirstOrDefault(IsEnemyTarget) is { } target)
                {
                    SelectedTarget = target.Slot;
                    CommitTarget(Unit(ready), _catalog.Commands[1].Ability, 1);
                }
            }
            else if (!HudHidden && ReadySlot is int slot)
            {
                if (input.BattleMenu)
                {
                    pressed |= input.MenuDirections & 0xf0;
                }
                SelectCommand(Unit(slot), pressed, Math.Sign(input.X), Math.Sign(input.Z), input.Buttons, input.BattleMenu);
            }
        }

        _previousButtons = input.Buttons;
        _previousX = Math.Sign(input.X);

        if (!WaitingForInput)
        {
            AdvanceGuestCharge();
        }
        TickCommand();
        if (_interaction != null)
        {
            return;
        }
        TickSequence();
        TickCamera();

        if (Phase == ActivePhase && !Units.Any(unit => unit.IsPlayer && (unit.CanFight || unit.Active && !unit.Alive && unit.Has(BattleCondition.AutoLife))) && !LastPhoenixActive)
        {
            Phase = DefeatPhase;
        }

        _machine.Tick();
        foreach (BattleUnit unit in Units)
        {
            if (!unit.Active || unit.Hidden)
            {
                continue;
            }
            if (!unit.MotionPaused)
            {
                unit.AnimationFrame++;
            }
            if (!unit.Has(BattleCondition.Petrify))
            {
                unit.TextureFrame++;
            }
        }
        TickKnockouts();
        if (!_initialized)
        {
            // Publish the loaded formation only after its actor initializers
            // have run. The root script can now inspect the actor masks.
            int initialized = 0;
            foreach (EventObject actor in _machine.Objects)
            {
                if (actor.BattleSlot >= 4 && actor.Tag != 0)
                {
                    initialized |= actor.ActorMask;
                }
            }

            _initialized = (initialized & ActiveMask & 240) == (ActiveMask & 240);
            Frame++;
            return;
        }

        if (Phase == EscapePhase)
        {
            TickEscape();
        }
        else if (Performance == null && !_inResult && _pendingResult is int result)
        {
            StartResult(result);
        }
        else if (Performance == null && Phase == DefeatPhase && !Units.Any(unit => unit.IsPlayer && unit.Active && Falling(unit)) && !TryLastPhoenix())
        {
            StartResult(Resources.Scene.Flags.HasFlag(BattleSceneFlags.NoGameOver) ? 3 : 6);
        }
        else if (Phase == ActivePhase)
        {
            if (Performance == null)
            {
                CheckDefeatedEnemies();
            }
            if (Phase == ActivePhase)
            {
                StartAssistedTrance();
                AdvanceGauges(input.BattleMenu);
            }
        }

        Frame++;
        Performance?.ObserveScreen(this);
    }

    private void TickSequence()
    {
        // A single effect can signal more than once. The event script owns
        // clearing this bit between waits, independently of renderer updates.
        if (Performance?.EventSignals.Contains(Frame) == true)
        {
            _machine.Globals[199] |= 16;
        }
    }

    private void CheckDefeatedEnemies()
    {
        // A script can remove a living opponent without defeating it. Only
        // actors still in the battle list participate in the victory check.
        bool defeated = (ActiveMask & 0xF0) != 0;
        foreach (BattleUnit enemy in Units.Where(unit => !unit.IsPlayer && unit.Active))
        {
            if (enemy.CanFight || Falling(enemy) || _machine.Objects.Any(actor => actor.BattleSlot == enemy.Slot && actor.Level <= 2) ||
                _commands.Any(command => command.Slot == enemy.Slot && command.Kind == BattleActionKind.Death))
            {
                defeated = false;
                continue;
            }

            if (!enemy.Alive)
            {
                RegisterBonus(enemy);
            }
        }

        if (defeated)
        {
            StartResult(1);
        }
    }

    private void RegisterBonus(BattleUnit enemy)
    {
        if (!enemy.BonusRegistered && enemy.Monster != null)
        {
            Rewards.Register(enemy.Monster, _random);
            enemy.BonusRegistered = true;
        }
    }

    private void StartResult(int result)
    {
        VictoryPose = result == 1 && !Resources.Scene.Flags.HasFlag(BattleSceneFlags.NoVictoryPose);
        UpdateVoiceStatuses();
        if (VictoryPose)
        {
            Speak(BattleVoiceMoment.VictoryPose);
        }
        if (result is 1 or 2 or 3 or 4 or 6)
        {
            Speak(result switch
            {
                3 => BattleVoiceMoment.Defeated,
                4 => BattleVoiceMoment.Flee,
                6 => BattleVoiceMoment.GameOver,
                _ => BattleVoiceMoment.Victory
            });
        }
        Result = result == 2 ? 1 : result;
        Phase = ClosePhase;
        _pendingResult = null;
        CancelCommands();
        foreach (BattleUnit unit in Units)
        {
            if (unit.Has(BattleCondition.Jump))
            {
                Land(unit);
            }
            if (VictoryPose && unit.IsPlayer)
            {
                unit.PrepareVictory();
            }
            unit.Commit();
        }

        if (Resources.Scene.Flags.HasFlag(BattleSceneFlags.AfterEvent) && Result is not (4 or 6))
        {
            _inResult = true;
            _machine = new EventMachine(_program, this, _machine.Globals, this);
        }
        else
        {
            if (Result == 1)
            {
                Rewards.Pay(_progress, _catalog, Units, _machine.Globals);
            }

            FinishBattle();
        }
    }

    private void CancelCommands()
    {
        _charging = null;
        _commands.Clear();
        _readyOrder.Clear();
        ResetSelection();
        foreach (BattleUnit unit in Units)
        {
            unit.Queued = false;
            unit.Stance = null;
        }
    }

    private void AdvanceGauges(bool menu)
    {
        int? current = ReadySlot;
        if (!WaitingForInput)
        {
            ChargeUnits();
        }

        // An action already in progress may incapacitate the selected actor
        // even while the player is choosing a command's target.
        for (int index = _readyOrder.Count - 1; index >= 0; index--)
        {
            if (!ReadyForInput(Unit(_readyOrder[index])))
            {
                _readyOrder.RemoveAt(index);
            }
        }
        if (ReadySlot != current || ReadySlot == null)
        {
            ResetSelection();
        }
        if (ReadySlot is int slot)
        {
            if (menu && !AutoAttack)
            {
                RefreshMenu(Unit(slot));
            }
            UpdateTarget(0);
        }
    }

    private void ChargeUnits()
    {
        foreach (BattleUnit unit in Units)
        {
            int rate = StatusRate((BattleCondition)unit.Status);
            TickStatuses(unit, rate);

            if (!unit.Charging || unit.Queued)
            {
                continue;
            }

            unit.Atb = Math.Min(unit.Atb + rate * 4, unit.MaxAtb);
            if (unit.Atb < unit.MaxAtb || !unit.CanAct)
            {
                continue;
            }

            if (!unit.IsPlayer)
            {
                unit.Queued = _machine.RequestBattleAction(unit.Slot, BattleEvent.Turn);
            }
            else if (unit.Has(BattleCondition.Confuse | BattleCondition.Berserk))
            {
                QueueForcedAttack(unit);
            }
            else if (!_awaitingSummon && !_readyOrder.Contains(unit.Slot))
            {
                if (unit.AutomaticAbility is int ability)
                {
                    QueueAutomaticOrder(unit, ability);
                    continue;
                }
                unit.Guest?.Ready?.Invoke(GuestSelection(unit, 0), Frame);
                _readyOrder.Add(unit.Slot);
            }
        }
    }

    private static bool IsEnemyTarget(BattleUnit candidate)
    {
        // Visibility and targetability are independent script properties.
        return candidate.Active && !candidate.IsPlayer && candidate.Targetable && candidate.Alive;
    }

    private BattleUnit Unit(int slot)
    {
        if ((uint)slot >= _slots.Length || _slots[slot] is not BattleUnit unit)
        {
            throw new InvalidDataException($"Inactive battle slot {slot}.");
        }

        return unit;
    }

    private int ChoosePattern(IReadOnlyList<BattlePattern> patterns)
    {
        int roll = _random.Range(100);
        for (int i = 0; i < patterns.Count; i++)
        {
            roll -= patterns[i].Rate;
            if (roll < 0)
            {
                return i;
            }
        }

        throw new InvalidDataException("Battle formation rates do not cover the selected percentage.");
    }
}
