using System.Numerics;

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

    internal static Vector3? Destination(FieldState field, int scenario)
    {
        return (field.Map, scenario) switch
        {
            (116, 1155) => field.Actors.GetValueOrDefault(2)?.Position,
            (153, 1190) when field.Actors.ContainsKey(3) => new Vector3(-1648, -616, 242),
            (154, 1190) => new Vector3(0, -5, -4620),
            (164, 1190) => new Vector3(472, -13309, 2170),
            _ => null
        };
    }

    internal static string? Objective(int field, int scenario)
    {
        return (field, scenario) switch
        {
            (55, 1400 or 1410) => "7/2",
            (54, 1400 or 1410) => "4/3",
            (51, 1410) => "12/2",
            (100, 1000) => "15/2",
            (101, 1000) => "16/2",
            (102, 1000) => "8/2",
            (103, 1000) => "28/3",
            (103, 1150) => "22/2",
            (105, 1150 or 1152) => "11/2",
            (106, 1152 or 1153) => "14/2",
            (115, 1154 or 1155) => "15/3",
            (153, 1190) => "23/2",
            (154, 1190) => "8/2",
            (158, 1190) => "2/2",
            (159, 1190) => "11/2",
            (160, 1190) => "5/2",
            (162, 1190) => "3/2",
            (163, 1190) => "2/2",
            (164, 1190) => "2/2",
            (165, 1190) => "2/2",
            _ => null
        };
    }
}
