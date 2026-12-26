using System.Numerics;
using Memoria.FF9.Formats;
using Memoria.FF9.Resources;

namespace Memoria.FF9.Runtime;

public readonly record struct FieldInput(int Buttons, int X = 0, int Z = 0);
public readonly record struct FieldSound(int Command, int Id, int Parameter, int Value, int Balance);
public readonly record struct ModelEffect(int Operation, int A, int B, int C);
public readonly record struct ScreenFade(int Mode, int Frames, int Delay, int Red, int Green, int Blue);
public readonly record struct CameraScroll(int StartFrame, int X, int Y, int Duration, int Interpolation, bool Follow);
public readonly record struct OverlayAttachment(int Index, int X, int Y, int SurroundMode, int Red, int Green, int Blue);

public sealed class FieldActor
{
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
    public Vector3 Scale { get; set; } = new(64);
    public bool ShadowDisabled { get; set; }
    public Vector2 ShadowScale { get; set; }
    public Vector2 ShadowOffset { get; set; }
    public int Model { get; set; } = -1;
    public int EyeHeight { get; set; }
    public Vector3 Position { get; set; }
    public int Triangle { get; set; } = -1;
    public int Floor { get; set; } = -1;
    public int Direction { get; set; }
    public int Flags { get; set; }
    public int Size { get; set; }
    public int CollisionRadius { get; set; }
    public int TalkRadius { get; set; }
    public int Idle { get; set; }
    public int Walk { get; set; }
    public int Run { get; set; }
    public int Sleep { get; set; }
    public int TurnLeft { get; set; }
    public int TurnRight { get; set; }
    public int FocusFlags { get; set; }
    public int FocusId { get; set; }
    public int FocusTarget { get; set; }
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
    public bool Ended => Frame == Timing.FrameCount;
}

public sealed class FieldState
{
    public int? Naming { get; set; }
    public CameraScroll? Scroll { get; set; }
    public bool CameraActive { get; set; } = true;
    public bool CameraLocked { get; set; }
    public int AimHeight { get; set; } = 324;
    public Dictionary<int, bool> ActiveTriangles { get; set; } = [];
    public Dictionary<int, ModelEffect> Sprites { get; set; } = [];
    public int Bubble { get; set; }
    public Dictionary<int, DialogState> Dialogs { get; set; } = [];
    public List<DialogWait> DialogWaits { get; set; } = [];
    public Dictionary<int, int[]> OverlayColors { get; set; } = [];
    public Dictionary<int, bool> OverlayVisibility { get; set; } = [];
    public Dictionary<int, int> MessageValues { get; set; } = [];
    public int Map { get; set; }
    public int Frame { get; set; }
    public int Camera { get; set; }
    public Dictionary<int, FieldActor> Actors { get; set; } = new() { [0] = new() };
    public bool UserControl { get; set; }
    public bool MenuEnabled { get; set; }
    public bool DashEnabled { get; set; } = true;
    public bool SleepDisabled { get; set; }
    public int HereIcon { get; set; }
    public int Twist { get; set; }
    public int AnalogTwist { get; set; }
    public byte AttributeMask { get; set; } = 255;
    public int ScreenX { get; set; }
    public int ScreenY { get; set; }
    public int CollisionAngle { get; set; }
    public int Signal { get; set; }
    public int Choice { get; set; }
    public int LastButtons { get; set; }
    public MovieState? Movie { get; set; }
    public ScreenFade? Fade { get; set; }
    public Dictionary<int, OverlayAttachment> Attachments { get; set; } = [];
}

public sealed class GameProgress
{
    public GameplayRandom Random { get; set; } = new();
    public Dictionary<int, string> Names { get; set; } = [];
    public PartyState Party { get; set; } = new();
    public long Ticks { get; set; }
    public int Gil { get; set; }
    public int Steps { get; set; }
    public int ExitX { get; set; }
    public int ExitZ { get; set; }
    public Dictionary<int, int> Inventory { get; set; } = [];
}
