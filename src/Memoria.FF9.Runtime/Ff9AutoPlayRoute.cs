namespace Memoria.FF9.Runtime;

/// <summary>Story objectives identify field interactions. Only the player controller can approach and activate them.</summary>
internal static class Ff9AutoPlayRoute
{
    internal static FieldInput? ScriptInput(Ff9Session session, int scenario)
    {
        int id = session.Machine.ControlId;
        if (session.State.Map == 115 && scenario == 1155 && session.Machine.Find(id)?.Tag == 15 && !session.State.Actors[id].Pathing)
        {
            return new FieldInput(0x10, 0, 1);
        }
        return null;
    }

    internal static int? Leader(int field, int scenario)
    {
        return (field, scenario) switch
        {
            (116, 1155) => 2,
            _ => null
        };
    }

    internal static string? Objective(int field, int scenario)
    {
        return (field, scenario) switch
        {
            (100, 1000) => "15/2",
            (101, 1000) => "16/2",
            (102, 1000) => "8/2",
            (103, 1000) => "28/3",
            (103, 1150) => "22/2",
            (105, 1150 or 1152) => "11/2",
            (106, 1152 or 1153) => "14/2",
            (115, 1154 or 1155) => "15/3",
            _ => null
        };
    }
}
