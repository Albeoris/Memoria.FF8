using Memoria.FF7.Events;
using Memoria.FF7.Resources;

namespace Memoria.FF7.Runtime;

public sealed partial class Ff7Session
{
    private ushort condorHeld;
    private ushort condorPressed;

    public Ff7CondorRuntime? Condor { get; private set; }

    public void SetCondorInput(ushort held, ushort pressed)
    {
        condorHeld = held;
        condorPressed = pressed;
    }

    private void RestoreCondor(Ff7SessionSave save)
    {
        if (save.Condor is { } snapshot)
        {
            Condor = new(Ff7CondorResources.Load(installation), snapshot.Request, snapshot.Attack, Progress.Gil, snapshot.RandomSeed, snapshot with { RecruitFlags = save.Vm.PersistentVariables[0xB3] & 3 });
        }
    }

    private void AdvanceCondor(FieldHostRequest request, bool advanceClock)
    {
        if (Condor is null)
        {
            int attack = Ff7CondorRuntime.AttackIndex(Machine.Variables.ReadByte(FieldBank.Persistent0Byte, 0xA9));
            int recruitFlags = Machine.Variables.ReadByte(FieldBank.Persistent0Byte, 0xB3);
            Condor = new(Ff7CondorResources.Load(installation), request, attack, Progress.Gil, Progress.BattleRng?.CrtSeed ?? 1, recruitFlags: recruitFlags);
            return;
        }
        Ff7CondorRuntime condor = Condor;
        if (condor.Request != request)
        {
            throw new InvalidDataException("The FFVII Condor module lost its unfinished field departure.");
        }
        if (!condor.Finished)
        {
            if (advanceClock)
            {
                AdvanceNominalClockCallbacks();
            }
            condor.Advance(condorHeld, condorPressed);
            condorPressed = 0;
            Host.AdvanceNativeMusicClock();
        }
        if (!condor.Finished)
        {
            return;
        }
        Ff7CondorSnapshot completed = condor.Capture();
        FieldVariables variables = new(Machine.Variables.CopyPersistent(), new byte[256]);
        variables.WriteByte(FieldBank.Persistent0Byte, 0xAA, checked((byte)condor.AllyCount));
        variables.WriteByte(FieldBank.Persistent0Byte, 0xAF, checked((byte)condor.EnemyCount));
        variables.WriteByte(FieldBank.Persistent0Byte, 0xAB, checked((byte)(completed.NextEnemy - condor.EnemyCount)));
        variables.WriteByte(FieldBank.Persistent0Byte, 0xAC, condor.NativeFieldResult);
        Ff7Progress progress = Progress with { Gil = completed.Funds, BattleRng = (Progress.BattleRng ?? new(new byte[8])) with { CrtSeed = completed.RandomSeed } };
        CompleteMinigameFieldReturn(((FieldMinigameCommand)request.Command).Return, variables, progress, () =>
        {
            Condor = null;
            condorHeld = condorPressed = 0;
        });
    }
}
