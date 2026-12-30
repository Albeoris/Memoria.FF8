using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Memoria.FF9.Formats;
using Memoria.FF9.Resources;

[assembly: InternalsVisibleTo("Memoria.FF8.App.Tests")]

namespace Memoria.FF9.Runtime;

internal readonly record struct Ff9BattleImageSource(int UntilOffset, Ff9BattleEffectMemory Memory);

internal sealed record Ff9BattleGroundCapture(int Frame, int X, int Y, int Width, int Height, int CameraX, int CameraY, int CameraZ);

internal sealed record Ff9BattleEffectFrame(byte[] Packets, int[] Depths, Ff9BattleEffectMemory Memory, float[] Camera, (int Slot, Ff9BattleEffectPose Pose)[] Poses, bool StatusTextureInUse, int BackgroundIntensity, BattleSoundCue[] Sounds, ControllerVibration Vibration, Ff9BattleGroundCapture? Ground, bool WritesArea, bool SamplesScreen, int InitialPage, int NativeFrame, int? Snapshot, IReadOnlyList<Ff9BattleImageSource>? ImageSources);

/// <summary>Adapter for the installed PC effect ABI. The module owns a single global effect machine.</summary>
internal sealed partial class Ff9BattleEffectNative
{
    private static readonly object ModuleLock = new();
    private readonly Ff9Resources resources;
    private readonly Dictionary<int, Actor> actors;
    private readonly Ff9Battle battle;
    private readonly BattleAction? action;
    private readonly BattleEffectCue cue;
    private readonly int reflectors;
    private readonly List<Ff9BattleEffectFrame> frames = [];
    private Ff9BattleEffectMemory memory = new();
    private bool shared;
    private Exception? callbackFailure;
    private int commandFlag;
    private int cameraNumber;
    private int light = 128;
    private Ff9BattleGroundCapture? ground;
    private int currentPage;
    private int? snapshot;

    public List<(int Frame, int TargetMask)> Impacts { get; } = [];
    public List<(int Frame, int TargetMask)> Figures { get; } = [];
    public List<int> SignalFrames { get; } = [];
    public List<BattleStatusReset> StatusResets { get; } = [];
    public List<BattleMeshChange> MeshChanges { get; } = [];
    public List<int> TitleFrames { get; } = [];
    public int StartFrame { get; private set; }
    public int? TranceChangeFrame { get; private set; }
    public Vector3 Target { get; }
    public int TargetSlot { get; }
    public bool Overlay { get; private set; }
    public bool AutoPotion { get; init; }
    public bool FixedCamera { get; init; }

    private Ff9BattleEffectNative(Ff9Resources resources, Ff9Battle battle, Ff9BattleEffectRig? rig = null)
    {
        this.resources = resources;
        this.battle = battle;
        FixedCamera = battle.Configuration.Settings.FixedCamera;
        int players = battle.Units.Count(unit => unit.IsPlayer);
        BattlePattern formation = battle.Resources.Scene.Patterns[battle.PatternIndex];
        rig ??= new Ff9BattleEffectRig(resources);
        actors = battle.Units.ToDictionary(unit => unit.Mask, unit => new Actor(rig, unit, players, formation, battle.Frame, battle.OpeningFrame));
        foreach (Actor actor in actors.Values)
        {
            if (actor.Unit.MasterSlot != actor.Unit.Slot)
            {
                actor.ShareModel(actors[1 << actor.Unit.MasterSlot]);
            }
            if (battle.VisualAttachment(actor.Unit) is { } mount)
            {
                actor.Attach(actors[1 << mount.Parent], mount);
            }
        }
    }

    public Ff9BattleEffectNative(Ff9Resources resources, Ff9BattleEffectRig rig, Ff9Battle battle, BattleAction action, BattleEffectCue cue, int reflectors = 0) : this(resources, battle, rig)
    {
        this.action = action;
        this.cue = cue;
        this.reflectors = reflectors;
        Actor first = actors.Values.First(actor => (actor.Unit.Mask & action.TargetMask) != 0);
        Target = first.Joint(first.Unit.TargetBone);
        TargetSlot = first.Unit.Slot;
    }

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate int Callback(int code, int a, int b, int c, int d, nint address);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate void Initialize(Callback callback);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate void Configure(byte[] initialization);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate void Play(int id, byte[]? data, int length, byte[] request);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate byte Update(ref int frame);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate int Send(int command, int a = 0, int b = 0, int c = 0);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate nint Camera(int debug);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate void LateUpdate();

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate byte BeginRender();

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate nint NextPacket(ref int depth);

    // Independent battle actions can overlap. Collect one complete stream at a time,
    // leaving no DLL handles or native pointers in the frame history.
    public IReadOnlyList<Ff9BattleEffectFrame> Capture(Ff9BattleEffectSequence? sequence, int index, Func<bool>? selectOpeningCamera = null)
    {
        if (!OperatingSystem.IsWindows())
        {
            throw new PlatformNotSupportedException("The selected battle effects module requires Windows.");
        }

        if ((uint)cue.Id >= resources.BattleEffectStyles.Length)
        {
            throw new InvalidDataException($"Invalid battle effect index {cue.Id}.");
        }

        byte[]? data = resources.ReadBattleEffect(cue.Id);
        if (data != null)
        {
            // The PC module copies whole sectors into a fixed staging area before reading the directory.
            if (data.Length > 0x20F000)
            {
                throw new InvalidDataException("The selected effect exceeds the native overlay buffer.");
            }
            // Validate sector boundaries and the control stream before passing the archive to the module.
            _ = BattleEffectArchive.Read(data);
        }
        Overlay = data != null;
        if (Overlay && sequence is { HasOptionalOpeningCamera: true, OpeningCamera: null })
        {
            sequence.OpeningCamera = selectOpeningCamera?.Invoke();
        }
        return RunModule<IReadOnlyList<Ff9BattleEffectFrame>>(module =>
        {
            if (data == null && !memory.IsResident(cue.Id))
            {
                throw new FileNotFoundException($"Battle effect {cue.Id} needs an overlay that is absent from the selected installation.");
            }
            Update advance = Bind<Update>(module, "SFX_Update");
            Send send = Bind<Send>(module, "SFX_SendIntData");
            Camera camera = Bind<Camera>(module, "SFX_UpdateCamera");
            LateUpdate finish = Bind<LateUpdate>(module, "SFX_LateUpdate");
            BeginRender begin = Bind<BeginRender>(module, "SFX_BeginRender");
            NextPacket next = Bind<NextPacket>(module, "SFX_GetPrim");
            StartBattleCamera(module);
            if (sequence != null)
            {
                int request = sequence.Timing(index).Request;
                if (Overlay && request > 0)
                {
                    float[] view = new float[13];
                    for (int tick = 0; tick < request; tick++)
                    {
                        ApplySequenceCamera(module, send, sequence, tick);
                        ReadCamera(camera, view);
                    }
                }
                cameraNumber = sequence.CameraAt(request, out _);
            }
            Bind<Play>(module, "SFX_Play")(cue.Id, data, data?.Length ?? 0, MakeRequest(action ?? throw new InvalidOperationException()));

            int counter = 0;
            byte[] buffer = new byte[1024];
            List<int> depths = [];
            BattleEffectStyle style = resources.BattleEffectStyles[cue.Id];
            while (frames.Count < 4096)
            {
                if (sequence != null)
                {
                    int tick = sequence.Timing(index).Request + frames.Count;
                    ApplySequenceCamera(module, send, sequence, tick);
                }
                int running = advance(ref counter);
                CheckCallback();
                if (running == 0)
                {
                    return frames;
                }

                // The native frame index is independent of request and loading ticks.
                if (action?.Kind == BattleActionKind.Trance && counter == 75 && TranceChangeFrame == null)
                {
                    TranceChangeFrame = frames.Count;
                    Actor actor = actors[1 << action.Slot];
                    actor.TranceModel = actor.Unit.Has(BattleCondition.Trance);
                }
                if (StartFrame == 0 && send(8) != 0)
                {
                    sequence?.Ready(index, frames.Count + 1);
                    if (sequence == null || sequence.Timing(index).Start <= frames.Count + 1)
                    {
                        StartFrame = frames.Count + 1;
                        send(9);
                    }
                }

                float[] matrix = ReadCamera(camera);
                finish();
                CheckCallback();
                bool writesArea = false;
                bool samplesScreen = false;
                int initialPage = currentPage;
                List<Ff9BattleImageSource>? images = null;
                depths.Clear();
                byte[] packets = begin() != 0 ? ReadDraws(next, ref buffer, depths, style, out writesArea, out samplesScreen, out images) : [];
                var poses = actors.Values.Where(actor => actor.Modified).Select(actor => (actor.Unit.Slot, actor.Pose())).ToArray();
                ControllerVibration vibration = vibrationClip != null ? vibrationPlayback!.Advance(vibrationClip) : default;
                frames.Add(new Ff9BattleEffectFrame(packets, depths.ToArray(), memory, matrix, poses, send(12) != 0, light, TakeSounds(), vibration, ground, writesArea, samplesScreen, initialPage, counter, snapshot, images));
                foreach (Actor actor in actors.Values)
                {
                    actor.Advance();
                }
                shared = battle.RetainEffectGraphics;
            }

            throw new InvalidDataException($"Battle effect {cue.Id} did not terminate.", new TimeoutException($"Exceeded {frames.Count} native frames."));
        });
    }

    private static T Bind<T>(nint module, string name) where T : Delegate
    {
        return Marshal.GetDelegateForFunctionPointer<T>(NativeLibrary.GetExport(module, name));
    }

    private T RunModule<T>(Func<nint, T> run)
    {
        lock (ModuleLock)
        {
            nint module = NativeLibrary.Load(resources.BattleEffectPluginPath);
            Callback callback = Handle;
            try
            {
                Bind<Initialize>(module, "SFX_InitSystem")(callback);
                CheckCallback();
                T result = run(module);
                CheckCallback();
                return result;
            }
            finally
            {
                try
                {
                    Ff9BattleEffectModule.Unload(module);
                }
                finally
                {
                    GC.KeepAlive(callback);
                }
            }
        }
    }

    private void CheckCallback()
    {
        if (callbackFailure != null)
        {
            throw new InvalidDataException($"Effect {cue.Id} callback failed.", callbackFailure);
        }
    }

    private byte[] ReadDraws(NextPacket next, ref byte[] buffer, List<int> depths, BattleEffectStyle style, out bool writesArea, out bool samplesScreen, out List<Ff9BattleImageSource>? images)
    {
        const int limit = 4 * 1024 * 1024;
        writesArea = false;
        samplesScreen = false;
        int depth = 0;
        images = null;
        bool readsMemory = false;
        int bytes = 0;
        int retained = 0;
        Ff9BattleEffectBuffer source = default;
        nint address;
        while ((address = next(ref depth)) != 0)
        {
            source.Read(address, 4);
            int length = BattleDrawPacket.ByteCount(Marshal.ReadByte(address, 3));
            source.Read(address, length);
            bytes += length;
            if (bytes > limit)
            {
                throw new InvalidDataException($"Oversized primitive stream in battle effect {cue.Id}.");
            }

            // Always consume the same commands and apply transfers. A headless
            // host reuses one packet slot instead of retaining the vertex stream.
            if (retained + length > buffer.Length)
            {
                Array.Resize(ref buffer, buffer.Length * 2);
            }
            Marshal.Copy(address, buffer, retained, length);
            BattleDrawPacket packet = new(buffer.AsSpan(retained, length));
            if (!style.AcceptsPacket(packet.Code))
            {
                continue;
            }
            if (packet.Code == 0xE7)
            {
                // Both commands split the player's mesh lists. A display move
                // records offsets only. A VRAM move runs after the earlier
                // draws and must leave their texture words available.
                var (sourceX, sourceY, width, height, x, y) = packet.ImageMove;
                if (sourceX >= 320 || sourceY >= 240)
                {
                    if (readsMemory)
                    {
                        (images ??= []).Add(new Ff9BattleImageSource(retained, memory));
                        shared = true;
                        readsMemory = false;
                    }
                    WritableMemory().Move(sourceX, sourceY, width, height, x, y);
                }
            }
            if (!battle.RetainEffectGraphics)
            {
                continue;
            }

            retained += length;
            if (packet.Code < 0xE0)
            {
                depths.Add(depth);
            }
            if (packet.Code == 0xE1)
            {
                currentPage = packet.Page(currentPage);
            }
            else if (packet.Code == 0xE4)
            {
                writesArea = true;
            }
            else if (packet.Code < 0xE0 && packet.Textured)
            {
                int page = packet.Page(currentPage);
                bool display = BattleDrawPacket.IsDisplay(page) || style.Screen is { } binding && binding.Key == EffectPageKey.FromPacket(page, packet.Palette);
                samplesScreen |= display && style.Transfer != EffectImageTransfer.Capture;
                readsMemory |= !display;
            }
        }
        return buffer.AsSpan(0, retained).ToArray();
    }

    private Ff9BattleEffectMemory WritableMemory()
    {
        if (shared)
        {
            memory = memory.Copy();
            shared = false;
        }
        return memory;
    }

    internal int Handle(int code, int a, int b, int c, int d, nint address)
    {
        try
        {
            int operation = code >>> 24;
            switch (operation)
            {
                case 8:
                    // Auto-Potion uses a reaction slot and may interrupt an ordinary order.
                    return AutoPotion && actors.TryGetValue(code & 255, out Actor? drinker) && drinker.Unit.CommandIdle ? 1 : 0;
                case 18 when cue.Id == resources.Catalog.BattleModels.EffectActorRules.PauseOnDisappear:
                    if (actors.TryGetValue(code & 255, out Actor? paused))
                    {
                        paused.Handle(13, 1, 0, 0, 0, address);
                    }
                    return 0;
                case 20 when a == 1 && cue.Id == resources.Catalog.BattleModels.EffectActorRules.ProbeMissingTarget:
                    // The initial plugin roster can still contain a unit removed by an event.
                    actors.TryGetValue(code & 255, out Actor? candidate);
                    if (candidate?.Unit.Active != true && ((uint)(c << 16 | b) & resources.Catalog.BattleModels.EffectActorRules.MissingTargetStatus) != 0)
                    {
                        return 1;
                    }
                    return candidate?.Handle(operation, a, b, c, d, address) ?? 0;
                case 20 when a is 2 or 3:
                    if (actors.TryGetValue(code & 255, out Actor? affected))
                    {
                        BattleStatusReset reset = new(frames.Count, affected.Unit.Slot, a == 3);
                        affected.ResetStatuses(reset);
                        StatusResets.Add(reset);
                    }
                    return 0;
                case 23:
                    Impacts.Add((frames.Count, code & 255));
                    return 0;
                case 24:
                    Figures.Add((frames.Count, code & 255));
                    return 0;
                case 25 when a is 0 or 2:
                    if (actors.TryGetValue(code & 255, out Actor? model))
                    {
                        int mask = a == 0 ? ushort.MaxValue : 0;
                        model.SetMeshes(mask);
                        MeshChanges.Add(new BattleMeshChange(frames.Count, model.Unit.Slot, mask));
                    }
                    return 0;
                case 29:
                    sounds.Add(new BattleSoundCue(BattleSoundSource.General, cue.Id, 1110));
                    return 0;
                case 30:
                case 31:
                    if (actors.TryGetValue(code & 255, out Actor? owner) && owner.Unit.Member is { } member)
                    {
                        BattleSoundSource source = operation == 30 ? BattleSoundSource.Attack : BattleSoundSource.Hit;
                        sounds.Add(new BattleSoundCue(source, cue.Id, member.SerialId));
                    }
                    return 0;
                case 32:
                    SoundCommand(a, b, c);
                    return 0;
                case 100:
                    WritableMemory().Transfer(a, b, c, d, address, store: false);
                    return 0;
                case 101:
                    // Resident effects also fetch executable effect commands from image memory.
                    memory.Transfer(a, b, c, d, address, store: true);
                    return 0;
                case 102:
                    switch (resources.BattleEffectStyles[cue.Id].Transfer)
                    {
                        case EffectImageTransfer.Move:
                            WritableMemory().Move(a, b, address);
                            break;
                        case EffectImageTransfer.Capture:
                            snapshot = frames.Count;
                            break;
                        case EffectImageTransfer.Ignore:
                            break;
                    }
                    return 0;
                case 110:
                    cameraTransition = true;
                    return 0;
                case 111:
                    return FixedCamera ? 1 : 0;
                case 112:
                    // The battle clock owns script state. Rendering must never mutate the event VM.
                    SignalFrames.Add(frames.Count);
                    return 0;
                case 113:
                    TitleFrames.Add(frames.Count);
                    return 0;
                case 114:
                    commandFlag = a == 0 ? 0 : 1;
                    return 0;
                case 115:
                    return commandFlag;
                case 117:
                    return light;
                case 118:
                    light = unchecked((byte)a);
                    return 0;
                case 119:
                    SetVibration(a, address);
                    return 0;
                case 120:
                    int[] capture = new int[7];
                    Ff9BattleEffectBuffer.Require(address, capture.Length * sizeof(int));
                    Marshal.Copy(address, capture, 0, capture.Length);
                    ground = new Ff9BattleGroundCapture(frames.Count, capture[0], capture[1], capture[2], capture[3], capture[4], capture[5], capture[6]);
                    return 0;
                case 121:
                    // The bonus roster is indexed by party position, not the compact combat slot.
                    int members = 0;
                    foreach (Actor participant in actors.Values)
                    {
                        if (participant.Unit is { IsPlayer: true, Expelled: false } player)
                        {
                            members |= 1 << player.Position;
                        }
                    }
                    return members;
                case 122:
                    return (int)battle.StartType;
                case 123:
                    return actors.Values.Count(actor => actor.Unit.IsPlayer && actor.Unit.Active && actor.Unit.Alive && !actor.Unit.Has(BattleCondition.Jump));
                case 124:
                    return cameraNumber;
                case 125:
                    soundRate = a;
                    return 0;
                default:
                    return actors.TryGetValue(code & 255, out Actor? actor) ? actor.Handle(operation, a, b, c, d, address) : operation == 9 ? 1 : 0;
            }
        }
        catch (Exception error)
        {
            // Keep failures on the managed side of the ABI boundary.
            callbackFailure ??= error;
            return 0;
        }
    }
}
