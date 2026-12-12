using System.Buffers.Binary;
using Albeoris.Games.FF8.Jsm;
using Memoria.FF8.Assets;
using Memoria.FF8.Events;
using static Albeoris.Games.FF8.Jsm.Jsm.Opcode;

namespace Memoria.FF8.App.Tests;

public sealed class AutoPlayGuardedReloadChoiceTests
{
    [Theory]
    [InlineData(0, 0)]
    [InlineData(1, 1)]
    [InlineData(4, 0)]
    public void GuardedReloadProvesStateConvergenceWithoutCallingItProgress(int first, int compared)
    {
        (JsmProgram program, int prompt) = Program("ordinary", first, compared);
        AutoPlayGuardedReloadChoice proof = Assert.IsType<AutoPlayGuardedReloadChoice>(Read(program, prompt, first));
        Assert.Equal(first + compared, proof.Selection);
        Assert.Contains(first + 1 - compared, proof.Declines);
        Assert.Equal(new NativePersistentPredicateRead("PSHM_B", 720, 1), proof.Predicate);
        Assert.Equal(2, proof.RequiredValue);
        Assert.Equal(POPM_B, program.Operations[proof.WriteOperation].Opcode);
        Assert.Equal(MAPJUMP3, program.Operations[proof.ReloadOperation].Opcode);
        Assert.Null(AutoPlayGuardedReloadChoice.Read(program, 241, 0, 0, prompt, 7, first, first + 1, _ => 2));
        Assert.Null(AutoPlayGuardedReloadChoice.Read(program, 241, 0, 0, prompt, 7, first, first + 1, _ => null));
        Assert.Null(AutoPlayGuardedReloadChoice.Read(program, 241, 0, 0, prompt, 8, first, first + 1, _ => 1));
    }

    [Theory]
    [InlineData("wrong-byte")]
    [InlineData("word-write")]
    [InlineData("extra-write")]
    [InlineData("overlap-before")]
    [InlineData("reward")]
    [InlineData("gil")]
    [InlineData("request")]
    [InlineData("decline-write")]
    [InlineData("decline-reload")]
    [InlineData("different-field")]
    [InlineData("no-reload")]
    [InlineData("skip-literal")]
    [InlineData("skip-arguments")]
    [InlineData("bypass-gate")]
    [InlineData("jump-middle-gate")]
    [InlineData("equal-offer")]
    [InlineData("nonliteral")]
    [InlineData("unknown-branch")]
    [InlineData("loop")]
    [InlineData("long-path")]
    [InlineData("bad-reload-stack")]
    [InlineData("presentation-stack")]
    public void UnownedOrMeaningfulAlternativesDoNotEstablishTheProof(string scenario)
    {
        (JsmProgram program, int prompt) = Program(scenario, 1, 1);
        Assert.Null(Read(program, prompt, 1));
    }

    [Fact]
    public void SelectedOriginalUniformQuestionHasAByteProofButNoWordPhaseProof()
    {
        string directory = TestResources.GameDirectory;
        string isolated = TestResources.ArtifactDirectory;
        using GameResourceHost resources = new(directory, isolated, watch: false, modLocations: new(isolated, [isolated], isolated, isolated));
        using GameAssets assets = new(directory, resources: resources.Resources, modelOverrides: resources);
        JsmProgram program = JsmProgram.Read(assets.ReadFieldProgram(241));
        AutoPlayGuardedReloadChoice proof = Assert.IsType<AutoPlayGuardedReloadChoice>(AutoPlayGuardedReloadChoice.Read(program, 241, 12, 53, 373, 2, 1, 2, read => read == new NativePersistentPredicateRead("PSHM_B", 720, 1) ? 1 : null));
        Assert.Equal(2, proof.Selection);
        Assert.Contains(1, proof.Declines);
        Assert.Equal(360, proof.GateOperation);
        Assert.Equal(394, proof.WriteOperation);
        Assert.Equal(400, proof.ReloadOperation);
        Assert.Null(AutoPlayPhaseChoice.Read(program, program.Objects[12].Scripts.Single(script => script.Id == 53), 373, 2, 1, 2, address => address == 256 ? 145 : null));
        Assert.Null(AutoPlayGuardedReloadChoice.Read(program, 241, 12, 53, 373, 2, 1, 2, _ => 2));
    }

    private static AutoPlayGuardedReloadChoice? Read(JsmProgram program, int prompt, int first) => AutoPlayGuardedReloadChoice.Read(program, 241, 0, 0, prompt, 7, first, first + 1, _ => 1);

    private static (JsmProgram Program, int Prompt) Program(string scenario, int first, int compared)
    {
        List<(Jsm.Opcode Opcode, int Parameter)> operations = [];
        Dictionary<string, int> labels = [];
        List<(int Position, string Target)> jumps = [];
        void Add(Jsm.Opcode opcode, int parameter = 0) => operations.Add((opcode, parameter));
        void Mark(string name) => labels.Add(name, operations.Count);
        void Jump(Jsm.Opcode opcode, string target)
        {
            jumps.Add((operations.Count, target));
            Add(opcode);
        }
        Add(LBL);
        if (scenario == "overlap-before")
        {
            Add(PSHN_L, 1);
            Add(POPM_W, 719);
        }
        if (scenario is "bypass-gate" or "jump-middle-gate")
        {
            Add(PSHN_L, 1);
            Jump(JPF, scenario == "bypass-gate" ? "arguments" : "gate-middle");
        }
        Add(PSHM_B, 720);
        Mark("gate-middle");
        Add(PSHN_L, 2);
        Add(CAL, scenario == "equal-offer" ? 6 : 11);
        Jump(JPF, "done");
        Add(UCOFF);
        if (scenario == "skip-arguments")
        {
            Jump(JMP, "question");
        }
        Mark("arguments");
        foreach (int value in new[] { 0, 7, first, first + 1, first, first + 1, 250, 8 })
        {
            Add(PSHN_L, value);
        }
        int prompt = operations.Count;
        Mark("question");
        Add(AASK);
        Add(PSHI_L, 0);
        Add(PSHN_L, compared);
        Add(CAL, 6);
        Jump(JPF, "decline");
        if (scenario == "unknown-branch")
        {
            Add(PSHI_L, 0);
            Jump(JPF, "decline");
        }
        if (scenario == "loop")
        {
            Mark("loop");
            Jump(JMP, "loop");
        }
        if (scenario == "long-path")
        {
            for (int index = 0; index < 520; index++)
            {
                Add(NOP);
            }
        }
        if (scenario == "skip-literal")
        {
            Add(PSHN_L, 999);
            Jump(JMP, "write");
        }
        Add(scenario == "nonliteral" ? PSHM_B : PSHN_L, 2);
        Mark("write");
        Add(scenario == "word-write" ? POPM_W : POPM_B, scenario == "wrong-byte" ? 721 : 720);
        if (scenario is "extra-write" or "reward" or "gil" or "request")
        {
            Add(PSHN_L, 1);
            Add(scenario switch { "reward" => ADDITEM, "gil" => ADDGIL, "request" => REQEW, _ => POPM_B }, 721);
        }
        if (scenario == "presentation-stack")
        {
            Add(EFFECTPLAY2);
        }
        if (scenario == "no-reload")
        {
            Add(RET, 8);
        }
        foreach (int value in new[] { scenario == "different-field" ? 242 : 241, -882, 206, 0, 120 })
        {
            Add(PSHN_L, value);
        }
        if (scenario == "bad-reload-stack")
        {
            Add(PSHN_L, 999);
        }
        Add(MAPJUMP3, 132);
        Mark("decline");
        if (scenario == "decline-write")
        {
            Add(PSHN_L, 3);
            Add(POPM_B, 720);
        }
        if (scenario == "decline-reload")
        {
            foreach (int value in new[] { 241, 0, 0, 0, 0 })
            {
                Add(PSHN_L, value);
            }
            Add(MAPJUMP3);
        }
        Add(UCON);
        Mark("done");
        Add(RET, 8);
        foreach ((int position, string target) in jumps)
        {
            operations[position] = (operations[position].Opcode, labels[target] - position);
        }
        const int offset = 14;
        byte[] bytes = new byte[offset + operations.Count * 4];
        bytes[3] = 1;
        BinaryPrimitives.WriteUInt16LittleEndian(bytes.AsSpan(4), 10);
        BinaryPrimitives.WriteUInt16LittleEndian(bytes.AsSpan(6), offset);
        BinaryPrimitives.WriteUInt16LittleEndian(bytes.AsSpan(12), (ushort)operations.Count);
        for (int index = 0; index < operations.Count; index++)
        {
            var operation = operations[index];
            BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(offset + index * 4), (int)operation.Opcode << 24 | operation.Parameter & 0xFFFFFF);
        }
        return (JsmProgram.Read(bytes), prompt);
    }
}
