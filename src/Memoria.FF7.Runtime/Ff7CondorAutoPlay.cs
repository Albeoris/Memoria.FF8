namespace Memoria.FF7.Runtime;

public static class Ff7CondorAutoPlay
{
    public static ushort ChooseInput(Ff7CondorRuntime condor)
    {
        ushort input = RequestedInput(condor);
        return (condor.PreviousInput & input) != 0 ? (ushort)0 : input;
    }

    private static ushort RequestedInput(Ff7CondorRuntime condor)
    {
        if (condor.Menu != Ff7CondorMenu.None)
        {
            return condor.Menu switch
            {
                Ff7CondorMenu.Pause => 0x800,
                Ff7CondorMenu.Overview => 0x100,
                _ => 0x40
            };
        }
        return condor.Phase switch
        {
            Ff7CondorPhase.Deployment => 0x40,
            Ff7CondorPhase.StartConfirmation => condor.MenuSelection == 0 ? (ushort)0x20 : (ushort)0x1000,
            Ff7CondorPhase.Overrun when condor.CanAcknowledge => 0x20,
            _ => 0
        };
    }
}
