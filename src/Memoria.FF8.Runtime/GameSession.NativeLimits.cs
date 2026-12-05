using System.Collections.Immutable;

namespace Memoria.FF8.Runtime;

public sealed partial class GameSession
{
    public NativeLimitProgress? LimitProgress => State.LimitProgress;

    public void SetLimitProgress(NativeLimitProgress progress)
    {
        progress.Validate();
        if (State.CharacterVitals is { } vitals && vitals.InitOutSha256 != progress.InitOutSha256)
        {
            throw new InvalidDataException("Native Limit progression and saved characters have different initialization provenance.");
        }
        State = State with { LimitProgress = progress with { TrainingCounters = progress.TrainingCounters.ToImmutableArray() } };
    }

    public void SetRenzokukenOption(NativeRenzokukenOption option, bool enabled)
    {
        NativeLimitProgress progress = LimitProgress ?? throw new NotSupportedException("Renzokuken options require saved Limit progression.");
        ushort options = progress.Options978 ?? throw new NotSupportedException("Renzokuken options require the saved native options word.");
        ushort updated = option switch
        {
            NativeRenzokukenOption.Auto => enabled ? (ushort)(options | NativeLimitProgress.RenzokukenAutoMask) : (ushort)(options & ~NativeLimitProgress.RenzokukenAutoMask),
            NativeRenzokukenOption.Indicator when (options & NativeLimitProgress.RenzokukenAutoMask) != 0 => throw new InvalidOperationException("Turn off Renzokuken Auto to change the indicator."),
            NativeRenzokukenOption.Indicator => enabled ? (ushort)(options & ~NativeLimitProgress.RenzokukenIndicatorHiddenMask) : (ushort)(options | NativeLimitProgress.RenzokukenIndicatorHiddenMask),
            _ => throw new ArgumentOutOfRangeException(nameof(option))
        };
        SetLimitProgress(progress with { Options978 = updated });
    }

    public void SelectAngeloLearning(int index)
    {
        if ((uint)index >= 8)
        {
            throw new ArgumentOutOfRangeException(nameof(index));
        }
        NativeLimitProgress progress = State.LimitProgress ?? throw new NotSupportedException("Angelo learning requires saved Limit progression.");
        byte available = progress.PetPalsFlags ?? throw new NotSupportedException("Angelo learning requires saved Pet Pals availability.");
        if (((available | progress.AngeloFlags) & (1 << index)) == 0)
        {
            throw new InvalidOperationException("Choose an available Angelo ability.");
        }
        State = State with { LimitProgress = progress with { TrainingSelection = (byte)index } };
    }

    public void InitializeNewGameLimitProgress(NativeLimitProgress progress)
    {
        if (State.LimitProgress is not null || State.Scene != SceneKind.Field || State.FieldId != 74 || State.EventState is not null || State.SavedWorld?.Origin.Kind != NativeSavedWorldOriginKind.NativeNewGame)
        {
            throw new NotSupportedException("Limit progression initialization requires the untouched authentic New Game template load.");
        }
        progress.Validate();
        State = State with { LimitProgress = progress };
    }
}
