namespace Memoria.FF7.Runtime;

public static class Ff7CondorAutoPlay
{
    public static ushort ChooseInput(Ff7CondorRuntime condor)
    {
        return condor.Phase switch
        {
            Ff7CondorPhase.Deployment => 0x40,
            Ff7CondorPhase.StartConfirmation => condor.MenuSelection == 0 ? (ushort)0x20 : (ushort)0x1000,
            Ff7CondorPhase.Overrun when condor.CanAcknowledge => 0x20,
            _ => 0
        };
    }
}
