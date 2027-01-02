namespace Memoria.FF8.Runtime;

public sealed record NativeBattleHeroFrame(NativeBattleEffectMemory Memory, NativeBattleOriginalEffectState Effect, NativeCrtRandomState Random, NativeBattleHeroState State)
{
    public NativeBattleHeroProfile Profile => NativeBattleHeroProfile.ForEffect(State.Effect);
}

public abstract record NativeBattleHeroOperation
{
    [System.Text.Json.Serialization.JsonIgnore]
    public NativeBattlePilotVisualIdentity? PilotIdentity { get; init; }
}
public sealed record NativeBattleHeroSound(uint Sound, int Channel, int Pan) : NativeBattleHeroOperation;
public sealed record NativeBattleHeroContact(BattleContactOccurrence Index) : NativeBattleHeroOperation;
public sealed record NativeBattleHeroAct(NativeBattleGfAnimationSource Source, NativeBattleGfAnimationNode Node, NativeBattleHeroDrawContext Context) : NativeBattleHeroOperation;
public sealed record NativeBattleHeroFanBegin(int TemporaryBytes) : NativeBattleHeroOperation;
public sealed record NativeBattleHeroFan(NativeBattleVector Angles, NativeBattleModuleAnchor Anchor, int Radius, int Fade, int Depth, uint MeshAddress, int Index) : NativeBattleHeroOperation
{
    public bool RetainBasis { get; init; }
}
public sealed record NativeBattleHeroFanEnd(int TemporaryBytes) : NativeBattleHeroOperation;

public sealed record NativeBattleHeroDrawContext(NativeBattleVector Anchor, short? AnchorWord6, int ScaleX, int ScaleY, int ScaleZ, bool? ScaleEnabled, int Depth, int ScratchArenaOffset);

/// <summary>An explicitly verified imported CRT stack profile for the observed main thread.</summary>
public sealed record NativeBattleHeroCrtStackContract(string Profile, string ExecutionCaptureOwner, int ThreadId)
{
    public const string Win32X86Profile = "win32-x86-10.0.26100.9444-main-crt";
    public const string Win32X86UpdatedProfile = "win32-x86-10.0.26100.9711-main-crt";

    public void Validate(NativeBattleExecutionStack execution)
    {
        execution.Validate();
        if ((Profile != Win32X86Profile && Profile != Win32X86UpdatedProfile) || ExecutionCaptureOwner != execution.CaptureSha256 || ThreadId != execution.CapturedThreadId)
        {
            throw new NotSupportedException("The Hero CRT stack requires its explicitly verified imported-code profile and actual main-thread capture owner.");
        }
    }
}

public sealed record NativeBattleHeroStackInput(NativeBattleExecutionStack? Execution, long Callback, NativeBattleStackBytes? CurrentWord, NativeBattleHeroCrtStackContract? Crt)
{
    public Func<bool, NativeBattleStackBytes?>? ResolveCurrentWord { get; init; }

    private NativeBattleHeroProfile? ManagedProfile { get; init; }

    internal static NativeBattleHeroStackInput ForManagedFrame(long callback, NativeBattleStackBytes frame, NativeBattleHeroProfile profile)
    {
        return new(null, callback, frame, null) { ManagedProfile = profile };
    }

    public bool RequireScale(bool initializedChild)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(Callback);
        NativeBattleStackBytes? selected;
        if (Execution is null && Crt is null && ManagedProfile is { } profile && CurrentWord is { } frame)
        {
            // The main ACT length is pushed at C-88. The 48 managed random draws do not call the imported CRT.
            selected = initializedChild ? frame.StoreUInt32(NativeBattlePreRootStackObserver.HeroScaleWordOffset, NativeBattleHeroProfile.MainWorkspaceLength, profile.MainLengthPush, "Hero main ACT length") : frame;
        }
        else
        {
            NativeBattleExecutionStack execution = Execution ?? throw new NotSupportedException("The Hero visible draw requires its current common frame or captured execution stack.");
            execution.Validate();
            if (initializedChild && Crt is not null)
            {
                Crt.Validate(execution);
                // The ACT length argument and the imported CRT's saved frame pointer are both nonnull.
                return true;
            }
            selected = ResolveCurrentWord is { } resolve ? resolve(initializedChild) : CurrentWord;
        }
        NativeBattleStackBytes word = selected ?? throw new NotSupportedException("The Hero draw requires its current physical C-88 operand at the reached creation phase.");
        if (word.FrameOwner != $"common47CF60:{Callback}")
        {
            throw new InvalidDataException("The Hero C-88 operand belongs to another host frame.");
        }
        return word.IsNonzero(NativeBattlePreRootStackObserver.HeroScaleWordOffset);
    }
}

public sealed record NativeBattleHeroInputs(NativeBattleActionPacketsState Packets, Func<BattleModelOwner, NativeBattleGraphicsModel> ReadModel, Func<BattleModelOwner, NativeBattleModuleAnchor> ReadAnchor571400, NativeBattleHeroStackInput Stack, Func<NativeBattleHeroFrame, NativeBattleHeroOperation, NativeBattleHeroFrame> Execute)
{
    public Func<NativeBattleHeroFrame, BattleModelOwner, NativeBattleHeroFrame>? ObserveAnchor571400 { get; init; }
    [System.Text.Json.Serialization.JsonIgnore]
    public bool CapturePresentation { get; init; }
}
