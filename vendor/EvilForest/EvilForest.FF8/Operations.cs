namespace EvilForest.FF8;

internal static partial class Operations
{
    private static readonly string[] Calculations =
    [
        nameof(Values.Add), nameof(Values.Subtract), nameof(Values.Multiply), nameof(Values.Divide), nameof(Values.Modulo),
        nameof(Values.Negate), nameof(Values.Equal), nameof(Values.GreaterThan), nameof(Values.GreaterOrEqual),
        nameof(Values.LessThan), nameof(Values.LessOrEqual), nameof(Values.NotEqual), nameof(Values.BitAnd),
        nameof(Values.BitOr), nameof(Values.BitXor), nameof(Values.BitNot), nameof(Values.ShiftRight), nameof(Values.ShiftLeft),
    ];

    private static readonly Opcode[] ReadOperations = [Opcode.PSHI_L, Opcode.PSHM_B, Opcode.PSHM_W, Opcode.PSHM_L, Opcode.PSHSM_B, Opcode.PSHSM_W, Opcode.PSHSM_L];
    private static readonly Opcode[] WriteOperations = [Opcode.POPI_L, Opcode.POPM_B, Opcode.POPM_W, Opcode.POPM_L];
    private static readonly Opcode[] GroupRequests = [Opcode.REQ, Opcode.REQSW, Opcode.REQEW];
    private static readonly Opcode[] PartyRequests = [Opcode.PREQ, Opcode.PREQSW, Opcode.PREQEW];

    public static string CalculationName(int id)
    {
        return Calculations[id];
    }

    public static int CalculationId(string name)
    {
        return Array.IndexOf(Calculations, name);
    }

    public static int CalculationArity(int id)
    {
        if ((uint)id >= Calculations.Length)
        {
            return 0;
        }
        return id is 5 or 15 ? 1 : 2;
    }

    public static Opcode Read(Storage storage)
    {
        return StorageOpcode(ReadOperations, storage);
    }

    public static Opcode Write(Storage storage)
    {
        return StorageOpcode(WriteOperations, storage);
    }

    public static Storage? Read(Opcode opcode)
    {
        int index = Array.IndexOf(ReadOperations, opcode);
        return index < 0 ? null : (Storage)index;
    }

    public static Storage? Write(Opcode opcode)
    {
        int index = Array.IndexOf(WriteOperations, opcode);
        return index < 0 ? null : (Storage)index;
    }

    private static Opcode StorageOpcode(Opcode[] table, Storage storage)
    {
        if ((uint)storage >= table.Length)
        {
            throw new InvalidDataException($"Unsupported access mode for storage {storage}.");
        }
        return table[(int)storage];
    }

    public static Opcode Request(RequestMode mode, bool party)
    {
        if ((uint)mode >= GroupRequests.Length)
        {
            throw new InvalidDataException($"Unsupported JSM request mode {mode}.");
        }
        return (party ? PartyRequests : GroupRequests)[(int)mode];
    }

    public static (RequestMode Mode, bool Party)? Request(Opcode opcode)
    {
        int index = Array.IndexOf(GroupRequests, opcode);
        if (index >= 0)
        {
            return ((RequestMode)index, false);
        }
        index = Array.IndexOf(PartyRequests, opcode);
        return index < 0 ? null : ((RequestMode)index, true);
    }
}
