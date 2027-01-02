using System.Security.Cryptography;
using System.Text.Json;
using Memoria.FF8.Platform;
using Memoria.FF8.Resources;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.Assets;

public sealed record FieldScriptInputs(int Id, string Name, string Language, byte[] Program, byte[] Messages)
{
    public IReadOnlyList<FieldScriptActorBinding> ScriptActors { get; init; } = [];
}

/// <summary>Compiled field extensions. A prepared generation contains these together with its JSM and MSD.</summary>
public sealed record FieldScriptResources(int Version, string ProgramSha256, string MessagesSha256, FieldScriptBindingTable? Bindings, Dictionary<int, string> TextOverlays)
{
    public IReadOnlyList<FieldScriptActorBinding> Actors { get; init; } = [];

    public static ResourceKey Key(string fieldName) => new($"field/{fieldName}/memoria-script.json");

    public static FieldScriptResources Create(byte[] program, byte[] messages, FieldScriptBindingTable? bindings, IReadOnlyDictionary<int, string> overlays, IReadOnlyList<FieldScriptActorBinding>? actors = null)
    {
        return new(1, Hash(program), Hash(messages), bindings, overlays.ToDictionary()) { Actors = actors ?? [] };
    }

    public byte[] Encode() => JsonSerializer.SerializeToUtf8Bytes(this);

    public static FieldScriptResources Read(byte[] data, byte[] program, byte[] messages)
    {
        FieldScriptResources result = JsonSerializer.Deserialize<FieldScriptResources>(data) ?? throw new InvalidDataException("A compiled field extension must contain its resource identities.");
        if (result.Version != 1 || result.ProgramSha256 != Hash(program) || result.MessagesSha256 != Hash(messages) || result.TextOverlays is null
            || result.TextOverlays.Count > 65536 || result.TextOverlays.Any(pair => pair.Key < 0 || pair.Value is not { Length: > 0 and <= 20000 })
            || result.Actors is null || result.Actors.Count > 255 || result.Actors.Any(actor => actor is null || actor.ObjectId < 0 || !FieldScriptVariableState.ValidName(actor.Name)
                || !FieldScriptVariableState.ValidPackage(actor.Package) || actor.Handlers is null || actor.Handlers.Any(handler => handler is null || !FieldScriptVariableState.ValidName(handler.Name) || handler.Slot < 0 || handler.ScriptPointer < 0))
            || result.Actors.Select(actor => (actor.Package, actor.Name)).Distinct().Count() != result.Actors.Count)
        {
            throw new InvalidDataException("Compiled field extensions do not match the selected JSM and MSD.");
        }
        if (result.Bindings is FieldScriptBindingTable bindings)
        {
            bindings.Validate();
            if (bindings.ProgramSha256 != result.ProgramSha256)
            {
                throw new InvalidDataException("Compiled field variables belong to a different JSM.");
            }
        }
        return result;
    }

    public void Apply(string[] messages)
    {
        foreach ((int id, string text) in TextOverlays)
        {
            if ((uint)id >= messages.Length)
            {
                throw new InvalidDataException($"Authored text overlay {id} is outside the compiled MSD.");
            }
            messages[id] = text;
        }
    }

    private static string Hash(byte[] bytes) => Convert.ToHexString(SHA256.HashData(bytes));
}

public sealed partial class GameAssets
{
    public FieldScriptInputs ReadFieldScriptInputs(int fieldId)
    {
        string name = RequireFieldResourceName(fieldId);
        byte[] program = ReadFieldProgram(fieldId);
        byte[] messages = Read($"field/{name}", name + ".msd");
        return new(fieldId, name, resources.TextLanguage(new($"field/{name}/{name}.msd"), resources.ResourceLanguage), program, messages) { ScriptActors = ReadFieldScriptResources(name, program, messages)?.Actors ?? [] };
    }

    private FieldScriptResources? ReadFieldScriptResources(string field, byte[] program, byte[] messages)
    {
        byte[] content;
        try
        {
            content = resources.Read(FieldScriptResources.Key(field));
        }
        catch (FileNotFoundException)
        {
            return null;
        }
        return FieldScriptResources.Read(content, program, messages);
    }
}
