using System.Text.Json;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.Events;

public sealed partial class EventEngine
{
    public static SceneEventState ReadEditorEntryScene(JsonElement snapshot)
    {
        if (!snapshot.TryGetProperty("Scene", out JsonElement scene))
        {
            throw new InvalidDataException("The selected save has no native event scene.");
        }
        return scene.Deserialize<SceneEventState>(CheckpointOptions) ?? throw new InvalidDataException("The selected save has no native event scene.");
    }

    /// <summary>Carries native global event owners into a new allocation without restoring the previous field's actors or fibers.</summary>
    public void InitializeEditorEntryScene(SceneEventState source)
    {
        if (program is not null)
        {
            throw new InvalidOperationException("The editor requires a new process for this field entry.");
        }
        Scene.Party.Clear();
        Scene.Party.AddRange(source.Party);
        Scene.NativeBattleFlagWrites = source.NativeBattleFlagWrites is null ? null : [.. source.NativeBattleFlagWrites];
        Scene.NativeBattleCompletions = source.NativeBattleCompletions is null ? null : [.. source.NativeBattleCompletions];
        Scene.MusicProcess = source.MusicProcess;
        Scene.MusicChannel108 = source.MusicChannel108;
        Scene.MusicChannel112 = source.MusicChannel112;
        Scene.NativeBattleMusic203 = source.NativeBattleMusic203;
        Scene.SoundMusicVolume197 = source.SoundMusicVolume197;
        Scene.SoundMusicVolume198 = source.SoundMusicVolume198;
        Scene.LoadedMusic = source.LoadedMusic;
        Scene.MusicPlaying = source.MusicPlaying;
        Scene.MusicVolume = source.MusicVolume;
        Scene.WorldMusicSelection = source.WorldMusicSelection;
        Scene.NativeLayerZeroScrollCurrent = source.NativeLayerZeroScrollCurrent;
        Scene.NativeBackgroundScrollCurrents = CaptureNativeBackgroundScrollCurrents(source, false);
        Scene.DrawPointIndex = source.DrawPointIndex;
        Scene.NativeDrawPointDisplayMask = source.NativeDrawPointDisplayMask;
        Scene.NativeDrawPointParticles = source.NativeDrawPointParticles;
        // A new allocation builds its own PMD pool from its field. The phase belongs to the field process.
        Scene.NativeFieldParticleRandomPhase = source.NativeFieldParticles?.RandomPhase ?? source.NativeFieldParticleRandomPhase ?? 0;
        Scene.UnlockedTutorials.UnionWith(source.UnlockedTutorials);
        Scene.PartyPower = source.PartyPower;
        Scene.PlaceId = source.PlaceId;
        foreach (var (subject, name) in source.Names)
        {
            Scene.Names[subject] = name;
        }
    }

    /// <summary>Seeds the field-character inputs to SETPC before the new field compacts its actor table.</summary>
    public void InitializeEditorParty(IReadOnlyList<int> party)
    {
        if (Frame != 0 || program is null || party.Count is < 1 or > 3 || party.Distinct().Count() != party.Count || party.Any(identity => identity is < 0 or > 7))
        {
            throw new ArgumentException("A fresh field requires a valid ordered test party before its first callback.");
        }
        Scene.Party.Clear();
        Scene.Party.AddRange(party);
        for (int slot = party.Count; slot < 3; slot++)
        {
            Scene.Party.Add(byte.MaxValue);
        }
    }

    /// <summary>Seeds local operands of a disposable test field before its first native callback.</summary>
    public void InitializeEditorLocalMemory(IReadOnlyList<(int Address, int Width, int Value)> values)
    {
        if (Frame != 0 || program is null)
        {
            throw new InvalidOperationException("Local test variables require an unstarted field allocation.");
        }
        NativeEventMemory memory = EventMemory;
        foreach (var (address, width, value) in values)
        {
            if (address < 1024 || ResolveMemoryOwner(address, width) != NativeEventMemoryOwner.Generic)
            {
                throw new ArgumentException($"Field-local address {address} is owned by a different native process.");
            }
            memory = memory.Write(address, width, NativeScalarValue.Exact(value));
        }
        SetEventMemory(memory);
    }

    public void InitializeEditorNamedMemory(IReadOnlyList<(string Package, string Name, int Value, bool FieldLocal)> values)
    {
        if (Frame != 0 || program is null || values.Count > 4096 || values.Select(value => (value.Package, value.Name, value.FieldLocal)).Distinct().Count() != values.Count)
        {
            throw new ArgumentException("Named test variables require an unstarted field and distinct declared variable names.");
        }
        FieldScriptSavedVariable[]? globals = services.FieldScriptGlobals;
        FieldScriptSavedVariable[]? locals = fieldScriptLocals;
        bool hasGlobal = false;
        foreach (var (package, name, value, fieldLocal) in values)
        {
            FieldScriptVariableScope scope = fieldLocal ? FieldScriptVariableScope.Field : FieldScriptVariableScope.Global;
            FieldScriptBinding? binding = fieldScriptBindings?.Bindings.FirstOrDefault(candidate => candidate.Package == package && candidate.Name == name && candidate.Scope == scope);
            if (binding is null)
            {
                throw new ArgumentException($"The selected field has no {scope} test binding for {package}/{name}.");
            }
            if (fieldLocal)
            {
                locals = FieldScriptVariableState.Write(locals, binding, value);
            }
            else
            {
                globals = FieldScriptVariableState.Write(globals, binding, value);
                hasGlobal = true;
            }
        }
        if (hasGlobal)
        {
            services.SetFieldScriptGlobals(globals!);
        }
        fieldScriptLocals = locals;
    }

    public int ReadEditorNamedVariable(FieldScriptBinding binding)
    {
        return FieldScriptVariableState.Read(binding.Scope == FieldScriptVariableScope.Global ? services.FieldScriptGlobals : fieldScriptLocals, binding);
    }
}
