namespace Memoria.FF7.Formats;

/// <summary>A read-only presentation layer for the selected FFVII resource language.</summary>
public interface IFf7TextLocalizer
{
    string? Find(string key);
}

public static partial class Ff7TextKeys
{
    public static string Field(string field, int ordinal) => $"ff7.field.{field.ToLowerInvariant()}.{ordinal}";
    public static string World(int ordinal) => $"ff7.world.{ordinal}";
}
