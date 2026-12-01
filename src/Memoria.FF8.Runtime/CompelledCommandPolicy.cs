using System.Text.Json.Serialization;

namespace Memoria.FF8.Runtime;

public enum CompelledCommandKind : byte
{
    Magic = 2,
    Item = 4
}

public sealed record CompelledCommandExclusion(
    [property: JsonRequired] NativeStatusId Status,
    [property: JsonRequired] CompelledCommandKind Command);
