using Memoria.FF7.Events;
using Memoria.FF7.Resources;

namespace Memoria.FF7.Runtime;

public sealed partial class Ff7Session
{
    private Ff7ChocoboCarryState? chocoboCarry;
    private Ff7ChocoboResources? chocoboResources;

    public Ff7ChocoboRuntime? ChocoboRace { get; private set; }
    public Ff7ChocoboPresentationResources? ActiveChocoboResources => chocoboResources?.Presentation;

    public void SetChocoboInput(ushort held)
    {
        (ChocoboRace ?? throw new InvalidOperationException("The FFVII Chocobo module is not active.")).SetInput(held);
    }

    private void RestoreChocobo(Ff7SessionSave save)
    {
        chocoboCarry = save.ChocoboCarry;
        if (save.ChocoboRace is not { } race)
        {
            return;
        }
        StartChocobo(race.Request, race.Parameters, 0, race);
    }

    private void StartChocobo(FieldHostRequest request, byte[] parameters, uint randomSeed, Ff7ChocoboSnapshot? snapshot = null)
    {
        Ff7ChocoboResources resources = Ff7ChocoboResources.Load(CurrentResources, parameters[7] != 0, out Ff7ChocoboNativeData native);
        try
        {
            Ff7ChocoboRuntime race = new(request, parameters, resources.Course, native, randomSeed, snapshot, snapshot is null ? chocoboCarry : null);
            race.Audio += command => Host.SubmitNativeAudio(command);
            ChocoboRace = race;
            chocoboResources = resources;
        }
        catch
        {
            resources.Dispose();
            throw;
        }
    }

    private void DisposeChocoboResources()
    {
        chocoboResources?.Dispose();
        chocoboResources = null;
    }

    private void AdvanceChocobo(FieldHostRequest request, bool advanceClock)
    {
        if (ChocoboRace is null)
        {
            byte[] parameters = Machine.Variables.CopyPersistent().AsSpan(0x200, 29).ToArray();
            if (parameters[8] != 0)
            {
                parameters[9] = 255;
            }
            StartChocobo(request, parameters, Progress.BattleRng?.CrtSeed ?? 1);
            Machine.Variables.WriteByte(FieldBank.Persistent2Byte, 9, parameters[9]);
            Host.SubmitNativeAudio(new(0x23, 64, 0, 0, 0, 0));
            return;
        }
        Ff7ChocoboRuntime race = ChocoboRace;
        if (race.Request != request)
        {
            throw new InvalidDataException("The FFVII Chocobo race lost its native field departure.");
        }
        if (!race.Finished)
        {
            if (advanceClock)
            {
                AdvanceNominalClockCallbacks();
            }
            race.Advance();
            Host.AdvanceNativeMusicClock();
        }
        if (!race.Finished)
        {
            return;
        }
        Ff7ChocoboSnapshot completed = race.Capture();
        FieldVariables variables = new(Machine.Variables.CopyPersistent(), new byte[256]);
        variables.WriteByte(FieldBank.Persistent2Byte, 0x19, checked((byte)(race.Player.Placement - 1)));
        Ff7Progress progress = Progress with { BattleRng = (Progress.BattleRng ?? new(new byte[8])) with { CrtSeed = race.RandomSeed } };
        CompleteMinigameFieldReturn(((FieldMinigameCommand)request.Command).Return, variables, progress, () =>
        {
            chocoboCarry = new(completed.Simulation, completed.Parameters[7] != 0, completed.RecoverySide, completed.RecoveryCount) { Camera = completed.Camera };
            ChocoboRace = null;
            DisposeChocoboResources();
        });
    }
}
