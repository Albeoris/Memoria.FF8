using System.Numerics;
using System.Text.Json.Serialization;
using Memoria.FF9.Formats;
using Memoria.FF9.Resources;

namespace Memoria.FF9.Runtime;

public readonly record struct FieldInput(int Buttons, int X = 0, int Z = 0)
{
    public bool BattleMenu { get; init; }
    public int MenuDirections { get; init; }
}

public readonly record struct FieldSound(int Command, int Id, int Parameter, int Value, int Balance)
{
    internal static FieldSound MenuEffect(int id) => new(0xd000, id, 0x800000, 128, 127);
}
public readonly record struct ModelEffect(int Operation, int A, int B, int C);
public readonly record struct ScreenFade(int Mode, int Frames, int Delay, int Red, int Green, int Blue)
{
    public int? StartFrame { get; init; }
    public Vector3 Origin { get; init; }
    public Vector3 OtherFilter { get; init; }

    public ScreenFade Begin(int frame, ScreenFade? previous)
    {
        if (previous is not { } last)
        {
            return this with { StartFrame = frame };
        }

        // Additive and subtractive filters keep independent channel values.
        bool sameFilter = ((Mode ^ last.Mode) & 2) == 0;
        Vector3 color = last.Sample(frame);
        return this with
        {
            StartFrame = frame,
            Origin = sameFilter ? color : last.OtherFilter,
            OtherFilter = sameFilter ? last.OtherFilter : color
        };
    }

    internal ScreenFade OnFieldChange(int frame)
    {
        // Both filter colors outlive the field. Rebase the active transition so
        // the next scene's frame zero picks up at the same interpolation step.
        if (StartFrame is not int start || Frames <= 0)
        {
            return this;
        }
        int elapsed = (int)Math.Clamp((long)frame - start, 0, Frames);
        return this with { StartFrame = -elapsed };
    }

    public Vector3 Sample(int frame)
    {
        Vector3 destination = new(Red, Green, Blue);
        if (Frames <= 0 || StartFrame == null)
        {
            return destination;
        }

        float progress = Math.Clamp((frame - StartFrame.Value) / (float)Frames, 0, 1);
        return Vector3.Lerp(Origin, destination, progress);
    }
}

public readonly record struct OverlayAttachment(int Index, int X, int Y, int SurroundMode, int Red, int Green, int Blue);

public readonly record struct TexturePlayback(int StartFrame, bool Loop);

public sealed partial class FieldActor
{
    public const int ColorActive = 1024;
    internal const int ColorPending = 2048;

    public int Pitch { get; set; }
    public int Roll { get; set; }
    public int Attributes { get; set; }
    public int SavedVisibility { get; set; }
    public bool AutoTurn { get; set; }
    public Dictionary<int, TexturePlayback> TextureAnimations { get; set; } = [];
    public int? ParentId { get; set; }
    public int? AnimationLeader { get; set; }
    public int ParentBone { get; set; }
    public Vector3 ParentOffset { get; set; }
    public bool WalkApproaching { get; set; }
    public bool WalkDirectionLocked { get; set; }
    public int WalkPitch { get; set; }
    public int WalkRemainder { get; set; }
    public int WalkTurnSpeed { get; set; } = 16;
    public Vector3 JumpFrom { get; set; }
    public Vector3 JumpTo { get; set; }
    public int JumpDuration { get; set; }
    public int JumpTick { get; set; }
    public bool Pathing { get; set; } = true;
    public int TurnSpeed { get; set; } = 16;
    public int TurnRemaining { get; set; }
    public int TurnTarget { get; set; }
    public int TurnDelta { get; set; }
    public int TurnDuration { get; set; }
    public int Speed { get; set; } = 30;
    public float LastDistance { get; set; } = float.MaxValue;
    public FieldAnimationState Animation { get; set; } = new();
    public Vector2[] Region { get; set; } = [];
    public int Index { get; set; }
    public HashSet<int> HiddenMeshes { get; set; } = [];
    public int Jump { get; set; }
    public int JumpStart { get; set; }
    public int JumpEnd { get; set; }

    [JsonIgnore]
    public Vector3 Scale { get; set; } = new(64);

    // Saved actors store the event's second byte in Z and its third in Y.
    [JsonInclude, JsonPropertyName("Scale")]
    private Vector3 StoredScale
    {
        get => new(Scale.X, Scale.Z, Scale.Y);
        set => Scale = new(value.X, value.Z, value.Y);
    }

    public bool ShadowDisabled { get; set; }
    public bool ShadowScaleSpecified { get; set; }
    public int? ShadowDirection { get; set; }
    public int? ShadowIntensity { get; set; }
    public Vector2 ShadowScale { get; set; }
    public Vector2 ShadowOffset { get; set; }
    public int Model { get; set; } = -1;
    public int EyeHeight { get; set; }
    public Vector3 Position { get; set; }
    public Vector3? PreviousPosition { get; set; }
    public int Triangle { get; set; } = -1;
    public int Floor { get; set; } = -1;
    public int Direction { get; set; }
    public int Flags { get; set; }
    public int Size { get; set; }
    public int CollisionRadius { get; set; } = 16;
    public int TalkRadius { get; set; } = 16;
    public int Idle { get; set; }
    public int Walk { get; set; }
    public int Run { get; set; }
    public int Sleep { get; set; }
    public int TurnLeft { get; set; }
    public int TurnRight { get; set; }
    public int FocusFlags { get; set; }
    public int FocusId { get; set; }
    public int FocusTarget { get; set; }
    public Vector3? LookAt { get; set; }
    public bool WatchingSpeaker { get; set; }
    public bool ReturningGaze { get; set; }
    public int[] IdleSpeeds { get; set; } = [];
    public int[] Color { get; set; } = [];
    public Dictionary<int, ModelEffect> Effects { get; set; } = [];

    internal void Place(Vector3 position, FieldLocation? location = null)
    {
        Position = position;
        Triangle = location?.TriangleIndex ?? -1;
        Floor = location?.FloorIndex ?? -1;
    }
}

public sealed class MovieState
{
    public int Id { get; set; }
    public int Depth { get; set; }
    public bool Playing { get; set; }
    public int Ticks { get; set; }
    public MovieTiming Timing { get; set; }

    public int Frame => (int)Math.Min(Timing.FrameCount, (long)Ticks * Timing.RateNumerator / (Ff9Session.FieldTicksPerSecond * (long)Timing.RateDenominator));
    public int TotalTicks => checked((int)(((long)Timing.FrameCount * Ff9Session.FieldTicksPerSecond * Timing.RateDenominator + Timing.RateNumerator - 1) / Timing.RateNumerator));
    public bool Ended => Frame == Timing.FrameCount;

    internal bool AdvanceFieldClock()
    {
        // After the first decoded image the field runs at 15 Hz. Derive its phase
        // from the movie position so a seek needs no additional saved counter.
        const int scriptRate = 15;
        const int period = Ff9Session.FieldTicksPerSecond / scriptRate;
        long first = ((long)Ff9Session.FieldTicksPerSecond * Timing.RateDenominator + Timing.RateNumerator - 1) / Timing.RateNumerator;
        Ticks++;
        return Ticks <= first || (Ticks - first) % period == 0;
    }
}

public readonly record struct CameraBounds(int MinX, int MaxX, int MinY, int MaxY);

/// <summary>Field collision timing shared by player movement and input planning.</summary>
public readonly record struct PlayerContact(int Timer, bool Recent)
{
    private const int HoldDuration = 25;

    public PlayerContact Advance(bool pressing)
    {
        if (Timer < 0)
        {
            return new PlayerContact(Timer + 1, false);
        }
        if (!pressing && !Recent)
        {
            return default;
        }

        // Continuing to press against a character allows a brief crossing window.
        // The window applies only to actor collisions. Walkmesh walls remain solid.
        int next = Timer >= HoldDuration ? -HoldDuration : Timer + 1;
        return new PlayerContact(next, pressing);
    }
}

public readonly record struct FieldRain(int Strength, int Speed, int StartFrame, int? HoldFrame = null);

public sealed partial class FieldState
{
    private const int DefaultAimHeight = 324;

    public FieldRain? Rain { get; set; }
    public PlayerContact Contact { get; set; }
    public FieldEncounterState Encounters { get; set; } = new();
    public int ActiveTimeEventIcon { get; set; }
    public Vector3 ClearColor { get; set; }
    public int SoundPan { get; set; }
    public int SoundVolume { get; set; }
    public int ChoiceMask { get; set; } = -1;
    public int InitialChoice { get; set; }
    public Dictionary<int, CameraBounds> Viewports { get; set; } = [];
    public Dictionary<int, OverlayWindow> ScrollWindows { get; set; } = [];
    public Dictionary<int, int> OverlayWindows { get; set; } = [];
    public Dictionary<int, OverlayMotion> OverlayMotions { get; set; } = [];
    public Dictionary<int, OverlayPosition> OverlayPositions { get; set; } = [];
    public VibrationPlayback? Vibration { get; set; }
    public bool MenuOpen => Menu != null || Shop != null || Naming.HasValue || SavePrompt || Selection != null || QuadMist != null;
    public bool ReturningFromBattle { get; set; }
    public OverlayAnimation[] Animations { get; set; } = [];
    public int? Naming { get; set; }
    public int? NamingCharacter { get; set; }
    public string? NameDraft { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool NamingGuest { get; set; }
    public bool SavePrompt { get; set; }
    public PartySelection? Selection { get; set; }
    public CameraScroll? Scroll { get; set; }
    public bool CameraActive { get; set; } = true;
    public bool CameraUnlocked { get; set; }
    public CameraPause? PausedCamera { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool CameraAtOrigin { get; set; }
    public int AimHeight { get; set; } = DefaultAimHeight;
    public Dictionary<int, bool> ActiveTriangles { get; set; } = [];
    public Dictionary<int, FieldIndices> TriangleNeighbors { get; set; } = [];
    public Dictionary<int, int> EdgeClones { get; set; } = [];
    public Dictionary<int, ModelEffect> Sprites { get; set; } = [];
    public int? Bubble { get; set; }
    public ShopMenu? Shop { get; set; }
    public PartyMenu? Menu { get; set; }
    public Dictionary<int, DialogState> Dialogs { get; set; } = [];
    public FieldSpeaker? Speaker { get; set; }
    public List<DialogWait> DialogWaits { get; set; } = [];
    public Dictionary<int, int[]> OverlayColors { get; set; } = [];
    public Dictionary<int, bool> OverlayVisibility { get; set; } = [];
    public Dictionary<int, int> MessageValues { get; set; } = [];
    public int Map { get; set; }
    public int? MapNameMessage { get; set; }
    public int Frame { get; set; }
    public int Camera { get; set; }
    public Dictionary<int, FieldActor> Actors { get; set; } = new() { [0] = new() };
    public bool UserControl { get; set; }
    public bool WalkingToExit { get; set; }
    public bool MenuEnabled { get; set; }
    public bool DashEnabled { get; set; } = true;
    public bool SleepDisabled { get; set; }
    public int HereIcon { get; set; }
    public int HereIconAnimations { get; set; } = 10;
    public int HereIconMessages { get; set; } = 10;
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public bool? ChocoboHuntHud { get; set; }
    public int Twist { get; set; }
    public int AnalogTwist { get; set; }
    public byte AttributeMask { get; set; } = 255;
    public int ScreenX { get; set; }
    public int ScreenY { get; set; }
    public int CollisionAngle { get; set; }
    public int Signal { get; set; }
    public int Choice { get; set; }
    public int LastButtons { get; set; }
    public int[] InputMasks { get; set; } = [0, 0];
    public bool MovementMasked => (InputMasks[0] & 0xf0) != 0;
    public MovieState? Movie { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool OpeningSkipRequested { get; set; }
    public EndingState? Ending { get; set; }
    public bool ScriptGameOver { get; set; }
    public ScreenFade? Fade { get; set; }
    public Dictionary<int, OverlayAttachment> Attachments { get; set; } = [];

    internal void ResetBackground(FieldBackground background)
    {
        Camera = 0;
        CameraActive = true;
        CameraUnlocked = false;
        CameraAtOrigin = true;
        AimHeight = DefaultAimHeight;
        PausedCamera = null;
        Scroll = null;
        Viewports.Clear();
        ScrollWindows.Clear();
        OverlayWindows.Clear();
        OverlayMotions.Clear();
        OverlayPositions.Clear();
        OverlayColors.Clear();
        OverlayVisibility.Clear();
        Attachments.Clear();
        Animations = background.Animations.Select(OverlayAnimation.Create).ToArray();
    }
}

public sealed partial class GameProgress
{
    public List<int> Cards { get; set; } = [];
    public int BattleOptions { get; set; }
    public int BattleFlags { get; set; }
    public int LastBattle { get; set; }
    public int LastFieldEncounter { get; set; }
    public int BattleResult { get; set; }
    public int RainStrength { get; set; }
    public int DiscIndex { get; set; }
    public GameplayRandom Random { get; set; } = new();
    public Dictionary<int, string> Names { get; set; } = [];
    public PartyState Party { get; set; } = new();
    public long Ticks { get; set; }
    public int Gil { get; set; }
    public int Steps { get; set; }
    public short FrogCount { get; set; }
    public int ExitX { get; set; }
    public int ExitZ { get; set; }
    public OrderedDictionary<int, int> Inventory { get; set; } = [];
}
