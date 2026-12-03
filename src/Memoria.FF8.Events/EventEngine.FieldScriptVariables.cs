using System.Security.Cryptography;
using System.Text.Json;
using Albeoris.Games.FF8.Jsm;
using Memoria.FF8.Platform;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.Events;

public sealed partial class EventEngine
{
    private FieldScriptBindingTable? fieldScriptBindings;
    private string? fieldScriptBindingsSha256;
    private FieldScriptSavedVariable[]? fieldScriptLocals;

    private static bool IsFieldScriptVariableOperation(JsmOperation operation) => operation.Opcode is Jsm.Opcode.PSHM_L or Jsm.Opcode.POPM_L && FieldScriptBindingTable.IsBindingOperand(operation.Parameter);

    private static string? ValidateFieldScriptBindings(JsmProgram program, string hash, FieldScriptBindingTable? bindings, IReadOnlyList<FieldScriptActorBinding>? actors)
    {
        if (bindings is not null)
        {
            bindings.Validate();
            if (bindings.ProgramSha256 != hash)
            {
                throw new InvalidDataException("Field-script variables belong to a different effective program.");
            }
        }
        int[] operands = program.Operations.Where(IsFieldScriptVariableOperation).Select(operation => operation.Parameter).Distinct().Order().ToArray();
        if (operands.Length > 0 && bindings is null)
        {
            throw new InvalidDataException("A configured field-script variable is missing its compiled binding table.");
        }
        FieldScriptBinding[] referenced = bindings is null ? [] : operands.Select(bindings.At).ToArray();
        if (actors is not { Count: > 0 })
        {
            return referenced.Length == 0 ? null : Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(referenced)));
        }
        if (!actors.Select(actor => actor.ObjectId).SequenceEqual(program.NativeObjects.TakeLast(program.AuthoredActorCount))
            || actors.Any(actor => actor.Handlers.Any(handler => (uint)handler.ScriptPointer >= program.NativeScriptPointers.Count
                || (uint)handler.Slot >= program.Objects[actor.ObjectId].Scripts.Count
                || program.NativeScriptPointers[handler.ScriptPointer].Script != program.Objects[actor.ObjectId].Scripts[handler.Slot])))
        {
            throw new InvalidDataException("Authored field actors and handlers do not match the compiled directory.");
        }
        var identity = actors.Select(actor => new { actor.Package, actor.Name, actor.ObjectId, actor.ModelFieldId, actor.ModelId, actor.Handlers });
        return Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(new { Variables = referenced, Actors = identity })));
    }

    private FieldScriptBinding ReadFieldScriptBinding(JsmOperation operation)
    {
        return (fieldScriptBindings ?? throw new InvalidDataException("This field has no named-variable binding table.")).At(operation.Parameter);
    }

    private NativeScalarValue ReadFieldScriptVariable(JsmOperation operation)
    {
        FieldScriptBinding binding = ReadFieldScriptBinding(operation);
        return NativeScalarValue.Exact(FieldScriptVariableState.Read(binding.Scope == FieldScriptVariableScope.Global ? services.FieldScriptGlobals : fieldScriptLocals, binding));
    }

    private string? UnsupportedFieldScriptVariable(Fiber fiber, JsmOperation operation)
    {
        if (operation.Opcode == Jsm.Opcode.PSHM_L)
        {
            return null;
        }
        if (fiber.Stack.Count == 0 || !fiber.Stack.PeekValue().IsExact || fiber.Stack.PeekValue().ActorInfoOrigin is not null)
        {
            return "Writing a named field-script variable requires a resolved integer operand.";
        }
        FieldScriptBinding binding = ReadFieldScriptBinding(operation);
        return binding.Scope == FieldScriptVariableScope.Global && !services.CanStoreFieldScriptGlobals ? "The current game session cannot store named global field-script variables." : null;
    }

    private int WriteFieldScriptVariable(Fiber fiber, JsmOperation operation)
    {
        FieldScriptBinding binding = ReadFieldScriptBinding(operation);
        int value = fiber.Stack.PeekValue().RequireExact();
        if (binding.Scope == FieldScriptVariableScope.Global)
        {
            services.SetFieldScriptGlobals(FieldScriptVariableState.Write(services.FieldScriptGlobals, binding, value));
        }
        else
        {
            fieldScriptLocals = FieldScriptVariableState.Write(fieldScriptLocals, binding, value);
        }
        _ = PopNativeScalar(fiber);
        return value;
    }

    private void ValidateSavedFieldScriptVariables(string? bindingHash, FieldScriptSavedVariable[]? locals)
    {
        FieldScriptVariableState.Validate(locals);
        if (bindingHash != fieldScriptBindingsSha256)
        {
            throw new InvalidDataException("A saved field requires its original enabled field-script bindings.");
        }
        if (locals is { Length: > 0 } && (fieldScriptBindings is null || locals.Any(local => !fieldScriptBindings.Bindings.Any(binding => binding.Scope == FieldScriptVariableScope.Field && binding.Package == local.Package && binding.Name == local.Name))))
        {
            throw new InvalidDataException("Saved local field-script state contains a variable outside the allocation.");
        }
    }
}
