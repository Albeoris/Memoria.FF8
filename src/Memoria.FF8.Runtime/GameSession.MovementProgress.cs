namespace Memoria.FF8.Runtime;

public sealed partial class GameSession
{
    public void SetNativeMovementOwners(NativeMovementProgressResult progress, NativeWorldControlState controls, NativeSeeDState? seeD = null, NativeEconomy? economy = null, NativeGlobalSoundProcess? globalSoundProcess = null, NativeSalaryPresentation? salaryPresentation = null, NativeEventRandomState? eventRandom = null)
    {
        State = PrepareNativeMovementOwners(progress, controls, seeD, economy, globalSoundProcess, salaryPresentation, eventRandom, reuseOwned: false);
    }

    void IEventServices.CommitNativeFieldCallbackOwners(NativeMovementProgressResult progress, NativeWorldControlState controls, bool salaryPaid, NativeSeeDState? seeD, NativeEconomy? economy, NativeGlobalSoundProcess? globalSoundProcess, NativeSalaryPresentation? salaryPresentation, NativeEventRandomState? eventRandom)
    {
        GameState candidate = PrepareNativeMovementOwners(progress, controls, seeD, economy, globalSoundProcess, salaryPresentation, eventRandom, reuseOwned: true);
        State = salaryPaid ? StageOriginalSalaryPayment(candidate) : candidate;
    }

    private GameState PrepareNativeMovementOwners(NativeMovementProgressResult progress, NativeWorldControlState controls, NativeSeeDState? seeD, NativeEconomy? economy, NativeGlobalSoundProcess? globalSoundProcess, NativeSalaryPresentation? salaryPresentation, NativeEventRandomState? eventRandom, bool reuseOwned)
    {
        progress.Limits?.Validate();
        if (progress.Limits is not null && progress.Vitals is not null && progress.Limits.InitOutSha256 != progress.Vitals.InitOutSha256)
        {
            throw new InvalidDataException("Native movement learning and characters have different initialization provenance.");
        }
        NativeCharacterVitals? changedVitals = reuseOwned && ReferenceEquals(progress.Vitals, State.CharacterVitals) ? null : progress.Vitals;
        NativeEconomy? changedEconomy = reuseOwned && ReferenceEquals(economy, State.Economy) ? null : economy;
        GameState candidate = PrepareNativeEventOwners(controls, seeD: seeD, characterVitals: changedVitals, economy: changedEconomy, globalSoundProcess: globalSoundProcess, salaryPresentation: salaryPresentation, eventRandom: eventRandom, eventMemory: progress.Memory);
        return candidate with { LimitProgress = progress.Limits ?? State.LimitProgress };
    }
}
