namespace EvilForest.FF8;

internal static partial class Operations
{
    public static int ArgumentCount(Opcode opcode)
    {
        if (NamedFieldActions.OperandCount(opcode) is int named)
        {
            return named;
        }
        return opcode switch
        {
            Opcode.POPI_L or Opcode.POPM_B or Opcode.POPM_W or Opcode.POPM_L or Opcode.WAIT or Opcode.MUSICLOAD => 1,
            Opcode.REQ or Opcode.REQSW or Opcode.REQEW or Opcode.PREQ or Opcode.PREQSW or Opcode.PREQEW => 2,
            Opcode.BASEANIME or Opcode.CANIME or Opcode.CANIMEKEEP or Opcode.RCANIME or Opcode.RCANIMEKEEP or Opcode.RCANIMELOOP => 2,
            Opcode.MES or Opcode.MESW or Opcode.MAPJUMPO or Opcode.MOVIEREADY => 2,
            Opcode.SET3 => 3,
            Opcode.AMES or Opcode.AMESW or Opcode.RAMESW => 4,
            Opcode.ASK => 6,
            Opcode.AASK => 8,
            _ => 0,
        };
    }
}
