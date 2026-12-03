using System.Security.Cryptography;
using System.Text.Json;
using Memoria.FF8.Events;
using Memoria.FF8.Mods;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.App.Tests;

public sealed class FieldScriptRuntimeTests
{
    private const string Source = """
        using EvilForest.FF8;
        using static EvilForest.FF8.Values;
        public static class Field
        {
            public static void Define(FieldWriter field)
            {
                var actor = field.Group(GroupKind.Actor, "Actor");
                field.Script(actor, "Initialize", callable: false, () =>
                {
                    field.Push(11);
                    field.Parameterized(Opcode.POPM_L, 7340032);
                    field.Push(17);
                    field.Parameterized(Opcode.POPM_L, 7340033);
                    field.Return();
                });
                field.Script(actor, "Default", callable: false, () =>
                {
                    field.Wait(4);
                    field.Parameterized(Opcode.PSHM_L, 7340032);
                    field.Parameterized(Opcode.PSHM_L, 7340033);
                    field.Parameterized(Opcode.CAL, 0);
                    field.Parameterized(Opcode.POPM_L, 1100);
                    field.Return();
                });
            }
        }
        """;

    [Fact]
    public void NamedLocalsAndGlobalsAreSeparatedAndResumeWithoutReplaying()
    {
        byte[] program = FieldScriptCompiler.CompileSource(Source);
        FieldScriptBindingTable bindings = Bindings(program);
        GameSession session = new(new GameState { FieldId = 226 });
        EventEngine engine = new(session);
        engine.LoadField(226, program, [], scriptBindings: bindings);
        engine.Step();
        Assert.Null(engine.LastFault);
        Assert.Equal(11, Assert.Single(session.State.FieldScriptGlobals!).Value);
        JsonElement checkpoint = engine.Capture();
        Assert.Equal(17, checkpoint.GetProperty("FieldScriptLocals")[0].GetProperty("Value").GetInt32());

        GameplaySaveStory durable = GameplaySaveStory.Capture(session.State);
        string document = JsonSerializer.Serialize(durable);
        Assert.Equal(11, Assert.Single(JsonSerializer.Deserialize<GameplaySaveStory>(document)!.FieldScriptGlobals!).Value);

        GameState savedState = JsonSerializer.Deserialize<GameState>(JsonSerializer.Serialize(session.State))!;
        GameSession resumed = new(savedState);
        EventEngine resumedField = new(resumed);
        resumedField.LoadField(226, program, [], restoringCheckpoint: true, scriptBindings: bindings);
        resumedField.Restore(checkpoint);
        for (int step = 0; step < 6; step++)
        {
            resumedField.Step();
        }
        Assert.Null(resumedField.LastFault);
        Assert.Equal(28, resumed.EventMemory.Read(1100, 4).RequireExact());
        Assert.Equal(11, Assert.Single(resumed.State.FieldScriptGlobals!).Value);

        resumedField.LoadField(226, program, [], scriptBindings: bindings);
        Assert.False(resumedField.Capture().TryGetProperty("FieldScriptLocals", out _));
        Assert.Equal(11, Assert.Single(resumed.State.FieldScriptGlobals!).Value);
    }

    [Fact]
    public void RejectsMismatchedBindingIdentityOnExactRestore()
    {
        byte[] program = FieldScriptCompiler.CompileSource(Source);
        FieldScriptBindingTable bindings = Bindings(program);
        EventEngine source = new(new GameSession(new GameState { FieldId = 226 }));
        source.LoadField(226, program, [], scriptBindings: bindings);
        JsonElement checkpoint = source.Capture();
        var altered = bindings with { Bindings = [bindings.Bindings[0] with { Initial = 5 }, bindings.Bindings[1]] };
        EventEngine mismatch = new(new GameSession(new GameState { FieldId = 226 }));
        mismatch.LoadField(226, program, [], restoringCheckpoint: true, scriptBindings: altered);
        Assert.Throws<InvalidDataException>(() => mismatch.Restore(checkpoint));
        Assert.Throws<InvalidDataException>(() => mismatch.LoadField(226, program, []));
    }

    private static FieldScriptBindingTable Bindings(byte[] program) => new(1, Convert.ToHexString(SHA256.HashData(program)),
        [new("example", "flag", FieldScriptVariableScope.Global, 0), new("example", "flag", FieldScriptVariableScope.Field, 0)]);
}
