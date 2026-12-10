using Memoria.FF7.Resources;

namespace Memoria.FF7.Runtime;

public sealed partial class Ff7Session
{
    private bool AcknowledgeDigitalDiscMedia(byte _)
    {
        byte disc = Machine.Variables.ReadByte(Memoria.FF7.Events.FieldBank.Persistent3Byte, 0);
        installation.RequireDiscMedia(disc);
        return true;
    }
}
