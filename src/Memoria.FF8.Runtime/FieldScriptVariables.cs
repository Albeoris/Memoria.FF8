using System.Security.Cryptography;
using System.Text.Json;

namespace Memoria.FF8.Runtime;

public enum FieldScriptVariableScope
{
    Global,
    Field
}

public sealed record FieldScriptVariableDeclaration(string Name, FieldScriptVariableScope Scope, int Initial = 0)
{
    // Display labels travel with the package. Bindings and saves keep integer values.
    public IReadOnlyDictionary<int, string>? States { get; init; }

    public void ValidateStates()
    {
        if (States is null)
        {
            return;
        }
        if (States.Count > 4096 || States.Any(pair => pair.Key is < -0x800000 or > 0x7FFFFF || string.IsNullOrWhiteSpace(pair.Value) || pair.Value.Length > 120 || pair.Value.Any(char.IsControl) || pair.Value.Trim() != pair.Value)
            || States.Values.Distinct(StringComparer.OrdinalIgnoreCase).Count() != States.Count)
        {
            throw new InvalidDataException($"Variable '{Name}' requires distinct state names (1–120 characters) and signed 24-bit values.");
        }
    }
}

public sealed record FieldScriptVariableRef(FieldScriptVariableScope Scope, string Name);
public sealed record FieldScriptSavedVariable(string Package, string Name, int Value);

public sealed record FieldScriptBinding(string Package, string Name, FieldScriptVariableScope Scope, int Initial);

/// <summary>Verified names for the private operands emitted into one prepared field program.</summary>
public sealed record FieldScriptBindingTable(int Version, string ProgramSha256, FieldScriptBinding[] Bindings)
{
    public const int OperandBase = 0x700000;
    public const int OperandLimit = OperandBase + 32768;

    public static bool IsBindingOperand(int operand) => operand is >= OperandBase and < OperandLimit;

    public byte[] Encode()
    {
        Validate();
        return JsonSerializer.SerializeToUtf8Bytes(this);
    }

    public static FieldScriptBindingTable Read(ReadOnlySpan<byte> content, ReadOnlySpan<byte> program)
    {
        FieldScriptBindingTable table = JsonSerializer.Deserialize<FieldScriptBindingTable>(content) ?? throw new InvalidDataException("Field-script bindings require a valid table.");
        table.Validate();
        if (table.ProgramSha256 != Convert.ToHexString(SHA256.HashData(program)))
        {
            throw new InvalidDataException("Field-script bindings belong to a different effective program.");
        }
        return table;
    }

    public string Fingerprint() => Convert.ToHexString(SHA256.HashData(Encode()));

    public FieldScriptBinding At(int operand)
    {
        int index = operand - OperandBase;
        if ((uint)index >= Bindings.Length)
        {
            throw new InvalidDataException("A script named-variable operand has no declared binding.");
        }
        return Bindings[index];
    }

    public void Validate()
    {
        if (Version != 1 || ProgramSha256 is not { Length: 64 } || !ProgramSha256.All(Uri.IsHexDigit) || Bindings is not { Length: > 0 and <= OperandLimit - OperandBase }
            || Bindings.Any(binding => binding is null || !FieldScriptVariableState.ValidPackage(binding.Package) || !FieldScriptVariableState.ValidName(binding.Name) || !Enum.IsDefined(binding.Scope))
            || Bindings.Select(binding => (binding.Package, binding.Scope, binding.Name)).Distinct().Count() != Bindings.Length)
        {
            throw new InvalidDataException("Field-script bindings have invalid or duplicate variable declarations.");
        }
    }
}

public static class FieldScriptVariableState
{
    public static bool TryGetPackage(string? runtimePackageId, out string package)
    {
        const string prefix = "Memoria/";
        package = runtimePackageId?.StartsWith(prefix, StringComparison.Ordinal) == true ? runtimePackageId[prefix.Length..] : "";
        return ValidPackage(package);
    }

    public static bool ValidName(string? value) => value is { Length: > 0 and <= 80 } && char.IsAsciiLetter(value[0]) && value.All(character => char.IsAsciiLetterOrDigit(character) || character == '_');

    public static bool ValidPackage(string? value) => value is { Length: > 0 and <= 80 } && value.Split('-').All(part => part.Length > 0 && part.All(character => character is >= 'a' and <= 'z' or >= '0' and <= '9'));

    public static void Validate(FieldScriptSavedVariable[]? values)
    {
        if (values is not null && (values.Length > 32768 || values.Any(value => value is null || !ValidPackage(value.Package) || !ValidName(value.Name)) || values.Select(value => (value.Package, value.Name)).Distinct().Count() != values.Length))
        {
            throw new InvalidDataException("Saved field-script variables contain malformed or duplicate names.");
        }
    }

    public static int Read(FieldScriptSavedVariable[]? values, FieldScriptBinding binding)
    {
        return values?.FirstOrDefault(value => value.Package == binding.Package && value.Name == binding.Name)?.Value ?? binding.Initial;
    }

    public static FieldScriptSavedVariable[] Write(FieldScriptSavedVariable[]? values, FieldScriptBinding binding, int value)
    {
        IEnumerable<FieldScriptSavedVariable> previous = values ?? [];
        FieldScriptSavedVariable[] updated = previous.Where(item => item.Package != binding.Package || item.Name != binding.Name)
            .Append(new FieldScriptSavedVariable(binding.Package, binding.Name, value)).OrderBy(item => item.Package, StringComparer.Ordinal).ThenBy(item => item.Name, StringComparer.Ordinal).ToArray();
        if (updated.Length > 32768)
        {
            throw new InvalidDataException("Saved field-script variables exceed the supported count.");
        }
        return updated;
    }
}
