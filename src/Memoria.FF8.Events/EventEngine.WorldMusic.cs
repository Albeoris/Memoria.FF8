using Albeoris.Games.FF8.Jsm;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.Events;

public enum NativeWorldMusicSelectionOrigin
{
    ExecutedStore,
    ExecutedClear,
    RetainedPhysicalByte,
    ProcessInitialization
}
public sealed record NativeWorldMusicSelectionMigration(int Version, string Rule, string SourceSnapshotSha256);
public sealed record NativeWorldMusicSelection(int? FieldId, int? ObjectId, int? ScriptId, int? Operation, long? Frame, int? RawOperand, byte Music, NativeWorldMusicSelectionOrigin Origin = NativeWorldMusicSelectionOrigin.ExecutedStore, NativeWorldMusicSelectionMigration? Migration = null)
{
    public const string MigrationRule = "ff8-en-retained-exact-byte268-migration-v1";

    public static NativeWorldMusicSelection InitialValue() => new(null, null, null, null, null, null, 0, NativeWorldMusicSelectionOrigin.ProcessInitialization);

    public static NativeWorldMusicSelection FromRetainedPhysicalByte(byte music, string sourceSnapshotSha256)
    {
        NativeWorldMusicSelection selection = new(null, null, null, null, null, null, music, NativeWorldMusicSelectionOrigin.RetainedPhysicalByte, new(1, MigrationRule, sourceSnapshotSha256));
        selection.Validate();
        return selection;
    }

    public void Validate()
    {
        if (Origin == NativeWorldMusicSelectionOrigin.ProcessInitialization)
        {
            if (FieldId is not null || ObjectId is not null || ScriptId is not null || Operation is not null || Frame is not null || RawOperand is not null || Migration is not null || Music != 0)
            {
                throw new InvalidDataException("Initial world music selection must retain the zero initial value without invented writer history.");
            }
        }
        else if (Origin == NativeWorldMusicSelectionOrigin.RetainedPhysicalByte)
        {
            if (FieldId is not null || ObjectId is not null || ScriptId is not null || Operation is not null || Frame is not null || RawOperand is not null || Migration is not { Version: 1, Rule: MigrationRule, SourceSnapshotSha256: { Length: 64 } hash } || !hash.All(Uri.IsHexDigit))
            {
                throw new InvalidDataException("Retained world music requires its explicit exact-byte migration and no invented writer history.");
            }
        }
        else if (Origin is not (NativeWorldMusicSelectionOrigin.ExecutedStore or NativeWorldMusicSelectionOrigin.ExecutedClear) || FieldId is null or < 72 || ObjectId is null or < 0 || ScriptId is null or < 0 || Operation is null or < 0 || Frame is null or < 0 || Migration is not null || Origin == NativeWorldMusicSelectionOrigin.ExecutedStore && (RawOperand is not int raw || Music != unchecked((byte)raw)) || Origin == NativeWorldMusicSelectionOrigin.ExecutedClear && (RawOperand is not null || Music != 0))
        {
            throw new InvalidDataException("World music selection lost its actual BYTE268 store or CLEAR producer.");
        }
    }
}
public enum NativeWorldMusicOperation
{
    Keep,
    Stop,
    Play
}
public sealed record NativeWorldMusicLoad(int Version, int SourceFieldId, long SourceFrame, WorldTransition Packet, byte RequestedMusic, byte PriorMusic, byte PriorBank, byte Bank, NativeWorldMusicOperation Operation, byte? Music, NativeWorldMusicResource? Resource, int? InitialVolume, int TargetVolume, int DurationMilliseconds)
{
    public byte LoaderMode { get; init; }
    public byte? BattleReturnBank { get; init; }
    public byte? BattleEntityType { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public bool ChocoboDismount { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public NativeMusicPlaybackDecision? Playback { get; init; }
    //543340 selects46B890(buffer,13) for file5; other files use46B510.
    [System.Text.Json.Serialization.JsonIgnore]
    public int StartPoint => Resource?.File?.Index == 5 ? 13 : 0;
}

public sealed partial class EventEngine
{
    private string? UnsupportedWorldMusicSelection(Fiber fiber, JsmOperation operation)
    {
        int width = NativeMemoryWidth(operation.Opcode);
        if (operation.Opcode is not (Jsm.Opcode.POPM_B or Jsm.Opcode.POPM_W or Jsm.Opcode.POPM_L) || operation.Parameter > 268 || (long)operation.Parameter + width <= 268)
        {
            return null;
        }
        return width == 1 && operation.Parameter == 268 && fiber.Stack.Count > 0 && fiber.Stack.PeekValue().IsExact ? null : "World music selection requires its exact native BYTE268 writer; overlapping or uncertain stores are unsupported.";
    }

    private bool TryWriteWorldMusicSelection(Fiber fiber, JsmOperation operation, out int[] args)
    {
        args = [];
        if (operation.Opcode != Jsm.Opcode.POPM_B || operation.Parameter != 268)
        {
            return false;
        }
        args = Pop(fiber, 1);
        byte music = unchecked((byte)args[0]);
        Scene.WorldMusicSelection = new NativeWorldMusicSelection(FieldId, fiber.ObjectId, fiber.Script.Id, fiber.Position - 1, Frame, args[0], music);
        return true;
    }

    private static int? ResolveWorldMusicEntity(WorldTransition packet, bool battleReturn, byte? battleEntityType)
    {
        if (!battleReturn)
        {
            return unchecked((sbyte)packet.Mode);
        }
        return battleEntityType is byte entity && NativeWorldEntityTypes.IsSupportedFoot(entity) ? entity : null;
    }

    public Action PrepareWorldMusic(WorldTransition packet, Func<byte, NativeWorldMusicResource> resolveResource, Func<int, NativeWorldMusicResource>? resolveFileResource = null, NativeBattleMusicProcessState? battleReturn = null, byte? battleEntityType = null)
    {
        ArgumentNullException.ThrowIfNull(packet);
        ArgumentNullException.ThrowIfNull(resolveResource);
        NativeWorldMusicSelection selection = Scene.WorldMusicSelection ?? throw new NotSupportedException("World music needs its executed BYTE268 selection; the snapshot is missing required native state");
        selection.Validate();
        NativeMusicProcessState process = Scene.MusicProcess ?? throw new NotSupportedException("World music requires the current native music process.");
        if (UnsupportedNativeMusicAliases(EventMemory) is string aliases)
        {
            throw new NotSupportedException(aliases);
        }
        //5420C0/542370 consume the retained channel music and bank, independently
        //of field MUSICLOAD's pending1D9CDE0/B213/B214. World loading neither
        //requires nor clears that pending owner, even when it replaces the bank.
        bool mode2 = battleReturn is not null;
        bool originalWorldLoad = services is GameSession { State: { Scene: SceneKind.WorldMap, OriginalSave: not null } state } && state.WorldArrival == packet && process is { Bootstrap.Rule: NativeMusicBootstrap.OriginalSaveRule, SelectionAuthority: null };
        bool validSourceScene = mode2 ? services.CurrentScene == SceneKind.WorldMap : services.CurrentScene == SceneKind.Field || originalWorldLoad;
        if (!validSourceScene || mode2 && (battleReturn!.ReturnBank is null or > 1 || !System.Text.Json.JsonElement.DeepEquals(System.Text.Json.JsonSerializer.SerializeToElement(battleReturn.Buffers), System.Text.Json.JsonSerializer.SerializeToElement(process))) || NativeRuntimeProfile is not { IsVerified: true } || process.Bank201 is not byte bank || bank > 1 || Scene.MusicChannel108?.MusicId is not byte prior || EventMemory.Cells.Any(pair => pair.Key <= 268 && (long)pair.Key + pair.Value.Width > 268))
        {
            throw new NotSupportedException("World music requires authenticated native bank, channel and unaliased BYTE268 authority.");
        }
        NativeWorldMusicOperation kind = NativeWorldMusicOperation.Keep;
        NativeWorldMusicResource? resource = null;
        byte? music = prior;
        byte nextBank = bank;
        int entity = ResolveWorldMusicEntity(packet, mode2, battleEntityType) ?? throw new NotSupportedException("World battle music requires its actual normal-foot entity byte.");
        void PrepareFile(int currentMusic)
        {
            int index = PendingWorldMusicSelection(entity, selection.Music, unchecked((byte)currentMusic));
            if (index < 0 || resolveFileResource is null)
            {
                throw new NotSupportedException($"World music selection{selection.Music}/entity{entity} requires its original native file resource loader.");
            }
            resource = resolveFileResource(index);
            resource.Validate();
            if (resource.File?.Index != index || resource.MusicId != NativeWorldMusicResource.FileMusic(index))
            {
                throw new InvalidDataException("Completed world music file differs from the native selector.");
            }
            music = resource.MusicId;
            kind = NativeWorldMusicOperation.Play;
            nextBank ^= 1;
        }
        if (!mode2 && selection.Music == unchecked((sbyte)prior) && PendingWorldMusicSelection(entity, selection.Music, prior) >= 0)
        {
            PrepareFile(prior);
        }
        if (mode2 || selection.Music != unchecked((sbyte)prior))
        {
            bool ordinary = unchecked((uint)entity) < 10 || entity == 48;
            if (selection.Music == 24 || selection.Music == 41 && entity is not (49 or 50) || ordinary && selection.Music is 81 or 89)
            {
                music = selection.Music == 24 ? (byte)24 : (byte)41;
                resource = resolveResource(music.Value);
                resource.Validate();
                if (resource.MusicId != music)
                {
                    throw new InvalidDataException("World music resource differs from its native loader selection.");
                }
                kind = NativeWorldMusicOperation.Play;
                nextBank = mode2 ? battleReturn!.ReturnBank!.Value : (byte)(nextBank ^ 1);
            }
            else if (selection.Music == 0)
            {
                kind = NativeWorldMusicOperation.Stop;
                music = null;
            }
            else
            {
                //5420C0 first stops an unmatched primary and writes BYTE199=FF.
                //53F310 then waits for543340's actual file reads before entry completes.
                PrepareFile(255);
            }
        }
        bool immediateCross = mode2 && resource is { File: null, MusicId: 41 };
        var request = new NativeWorldMusicLoad(1, FieldId, Frame, packet, selection.Music, prior, bank, nextBank, kind, music, resource, kind == NativeWorldMusicOperation.Play ? resource?.File is null ? immediateCross ? 127 : 0 : null : 127, 127, kind == NativeWorldMusicOperation.Play && !immediateCross ? 60 : 0) { LoaderMode = mode2 ? (byte)2 : (byte)0, BattleReturnBank = mode2 ? battleReturn!.ReturnBank : null, BattleEntityType = mode2 ? battleEntityType : null };
        NativeMusicChannelState primary = Scene.MusicChannel108;
        NativeGlobalSoundProcess sound = RequireMusicSoundProcess();
        NativeMusicPlaybackState playback = sound.MusicPlayback ?? NativeMusicPlaybackState.Unknown();
        NativeMusicProcessState loaded = process;
        int? playGain = null;
        if (kind == NativeWorldMusicOperation.Play)
        {
            NativeMusicBufferProducer producer = resource!.File is null ? NativeMusicBufferProducer.WorldWmset5306E0 : NativeMusicBufferProducer.WorldFile543340;
            byte encoded = unchecked((byte)(resource.MusicId + 1));
            loaded = process.LoadBuffer(nextBank, new NativeMusicBufferIdentity(encoded, producer));
            if (resource.File is null && !immediateCross)
            {
                // 53F310's preloaded WMSET route explicitly writes0 before stop/plain play.
                playback = playback.SetGain46BB40(0, 0);
            }
            // 543340 stops0 at file load start; its later46B890/46B510 reads the retained gain.
            playGain = immediateCross ? 127 : playback.ReadGain(0);
            playback = playback.Stop46C060(0).PlayEncoded46B530(0, encoded, playGain.Value, ReadMusicCurrentField);
            if (!immediateCross)
            {
                playback = playback.FadeGain46BBC0(0, 60, 127);
            }
        }
        else if (kind == NativeWorldMusicOperation.Stop)
        {
            playback = playback.Stop46B800(0);
        }
        else
        {
            playback = playback.FadeGain46BBC0(0, 30, 127);
        }
        NativeGlobalSoundProcess nextSound = sound with { MusicPlayback = playback };
        request = request with { Playback = new NativeMusicPlaybackDecision(0, playback.CurrentMusicId0, kind == NativeWorldMusicOperation.Play && playback.CurrentMusicId0 != 0, kind is NativeWorldMusicOperation.Play or NativeWorldMusicOperation.Stop, false, playGain, kind == NativeWorldMusicOperation.Stop || immediateCross ? null : 127) };
        return () =>
        {
            if (services is not GameSession session || session.State.Scene != SceneKind.WorldMap || session.State.WorldArrival != packet || !ReferenceEquals(Scene.MusicProcess, process) || Scene.MusicChannel108 != primary || Scene.WorldMusicSelection != selection || !ReferenceEquals(services.GlobalSoundProcess, sound))
            {
                throw new InvalidOperationException("Prepared world music no longer matches its current native owner.");
            }
            services.SetGlobalSoundProcess(nextSound);
            Scene.MusicProcess = loaded with { Bank201 = nextBank, SelectionAuthority = NativeMusicSelectionAuthority.World };
            if (kind == NativeWorldMusicOperation.Play)
            {
                Scene.MusicChannel108 = new NativeMusicChannelState(0, music);
                Scene.LoadedMusic = music!.Value;
                Scene.MusicPlaying = true;
            }
            else if (kind == NativeWorldMusicOperation.Stop)
            {
                Scene.MusicChannel108 = primary with { MusicId = 255 };
                Scene.MusicPlaying = false;
            }
            Scene.WorldMusicLoad = request;
            AudioCommandExecuted?.Invoke(request);
        };
    }

    private static int PendingWorldMusicSelection(int entity, byte requested, byte prior)
    {
        // Native5447A0 runs when5420C0 did not retain a new preloaded buffer.
        if (requested == 0)
        {
            return -1;
        }
        if (entity == 49)
        {
            return 2;
        }
        if (requested == 35)
        {
            return prior == 35 ? -1 : 3;
        }
        if (requested == 59)
        {
            return prior == 59 ? -1 : 4;
        }
        if (unchecked((uint)entity) >= 10 && entity is not (48 or 128 or 132) && (entity < 32 || entity > 40) && (entity < 16 || entity > 22))
        {
            return entity == 50 && prior != 89 ? 5 : -1;
        }
        return prior == 41 ? -1 : 0;
    }

    private void ValidateWorldMusicCheckpoint(Checkpoint saved)
    {
        if (saved.Scene.WorldMusicSelection is NativeWorldMusicSelection selection)
        {
            selection.Validate();
            if (saved.EventMemory.Cells.Any(pair => pair.Key <= 268 && (long)pair.Key + pair.Value.Width > 268))
            {
                throw new InvalidDataException("Saved world music selection lost its executed BYTE268 writer.");
            }
            if (selection.Origin is NativeWorldMusicSelectionOrigin.ExecutedStore or NativeWorldMusicSelectionOrigin.ExecutedClear)
            {
                Jsm.Opcode opcode = selection.Origin == NativeWorldMusicSelectionOrigin.ExecutedClear ? Jsm.Opcode.CLEAR : Jsm.Opcode.POPM_B;
                ValidateMusicRequestSite(saved, selection.FieldId!.Value, selection.ObjectId!.Value, selection.ScriptId!.Value, selection.Operation!.Value, selection.Frame!.Value, opcode);
                if (opcode == Jsm.Opcode.POPM_B && selection.FieldId == saved.FieldId && program!.Operations[selection.Operation.Value].Parameter != 268)
                {
                    throw new InvalidDataException("Saved world music selection points to a different memory operand.");
                }
            }
        }
        ValidateWorldMusicLoad(saved.Scene);
    }

    private static void ValidateWorldMusicLoad(SceneEventState scene)
    {
        if (scene.WorldMusicLoad is not NativeWorldMusicLoad load)
        {
            return;
        }
        load.Resource?.Validate();
        load.Playback?.Validate();
        if (load.Playback is { Channel: not 0 })
        {
            throw new InvalidDataException("World music decision must use physical channel0.");
        }
        if (load.ChocoboDismount)
        {
            int index = PendingWorldMusicSelection(128, load.RequestedMusic, load.PriorMusic);
            bool validPlayback = load.Playback switch
            {
                { PlayRequested: true, StopRequested: true, ConcertRequested: false, PlayGain: 0, FinalGain: 127 } played => played.MusicId == load.Music,
                { PlayRequested: false, StopRequested: true, ConcertRequested: false, PlayGain: null, FinalGain: null, MusicId: 0 } => true,
                { PlayRequested: false, StopRequested: false, ConcertRequested: false, PlayGain: null, FinalGain: 0 } => true,
                _ => false
            };
            byte expectedDismountBank = load.Playback?.StopRequested == true ? load.Bank : load.PriorBank;
            if (load.Version != 1 || load.LoaderMode != 0 || load.BattleReturnBank is not null || load.BattleEntityType is not null || load.SourceFieldId < 72 || load.SourceFrame < 24 || load.PriorBank > 1 || load.Bank != (load.PriorBank ^ 1) || scene.MusicProcess?.SelectionAuthority == NativeMusicSelectionAuthority.World && expectedDismountBank != scene.MusicProcess.Bank201 || load.Operation != NativeWorldMusicOperation.Play || index < 0 || load.Resource?.File?.Index != index || load.Music != load.Resource?.MusicId || load.InitialVolume != 0 || load.TargetVolume != 127 || load.DurationMilliseconds != 60 || !validPlayback)
            {
                throw new InvalidDataException("Saved Chocobo dismount music lost its original selector, bank or playback phase.");
            }
            return;
        }
        bool play = load.Operation == NativeWorldMusicOperation.Play;
        bool mode2 = load.LoaderMode == 2;
        int entity = ResolveWorldMusicEntity(load.Packet, mode2, load.BattleEntityType) ?? throw new InvalidDataException("World battle music lost its actual normal-foot entity byte.");
        bool ordinary = unchecked((uint)entity) < 10 || entity == 48;
        byte? expectedMusic = load.RequestedMusic == 24 ? (byte)24 : load.RequestedMusic == 41 && entity is not (49 or 50) || ordinary && load.RequestedMusic is 81 or 89 ? (byte)41 : null;
        bool file = load.Resource?.File is { };
        if (file)
        {
            int current = !mode2 && load.RequestedMusic == unchecked((sbyte)load.PriorMusic) ? load.PriorMusic : 255;
            int index = PendingWorldMusicSelection(entity, load.RequestedMusic, unchecked((byte)current));
            if (index < 0 || load.Resource!.File!.Index != index || expectedMusic is not null && load.RequestedMusic != unchecked((sbyte)load.PriorMusic))
            {
                throw new InvalidDataException("Saved world music file differs from the original asynchronous selector.");
            }
            expectedMusic = NativeWorldMusicResource.FileMusic(index);
        }
        bool immediateCross = mode2 && load.Resource is { File: null, MusicId: 41 };
        int expectedBank = play ? mode2 && !file ? (int?)load.BattleReturnBank ?? -1 : load.PriorBank ^ 1 : load.PriorBank;
        if (load.Version != 1 || load.LoaderMode is not (0 or 2) || mode2 != (load.BattleReturnBank is not null) || load.BattleReturnBank > 1 || load.SourceFieldId < 72 || load.SourceFrame < 0 || !Enum.IsDefined(load.Operation) || load.PriorBank > 1 || load.Bank != expectedBank || scene.MusicProcess?.SelectionAuthority == NativeMusicSelectionAuthority.World && load.Bank != scene.MusicProcess.Bank201 || play != (load.Resource is not null) || play && (load.Music != load.Resource!.MusicId || load.Music != expectedMusic || (file ? load.InitialVolume is not null : load.InitialVolume != (immediateCross ? 127 : 0)) || load.DurationMilliseconds != (immediateCross ? 0 : 60)) || !play && (load.InitialVolume != 127 || load.DurationMilliseconds != 0) || load.Operation == NativeWorldMusicOperation.Keep && (mode2 || load.RequestedMusic != unchecked((sbyte)load.PriorMusic) || load.Music != load.PriorMusic || PendingWorldMusicSelection(entity, load.RequestedMusic, load.PriorMusic) >= 0) || load.Operation == NativeWorldMusicOperation.Stop && load.RequestedMusic != 0 || load.TargetVolume != 127 || (load.Operation == NativeWorldMusicOperation.Stop) != (load.Music is null))
        {
            throw new InvalidDataException("Saved world music load lost its native bank/resource/gain authority.");
        }
    }
}
