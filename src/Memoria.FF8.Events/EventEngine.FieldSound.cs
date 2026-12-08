using System.Collections.Immutable;
using System.Text.Json.Serialization;

namespace Memoria.FF8.Events;

public sealed record NativeFieldSoundTable(string MemberName, string? Sha256, ImmutableArray<uint> EffectIds);
public sealed record NativeRetainedFieldSoundWord(int FieldId, string MemberName, string Sha256, uint EffectId);
public sealed record NativeFieldSoundRequest(int Version, int FieldId, string ProgramHash, int ObjectId, int ScriptId, int Operation, long Frame, int EffectIndex, string TableMember, string? TableHash, int TableCount, uint RawVolume, uint RawPan, uint RawChannelMask, GlobalSoundRequest? Sound)
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public NativeRetainedFieldSoundWord? RetainedWord { get; init; }
}
public sealed record NativeMediaHistoryBoundary(int FieldSounds, int ParticleRequests);

public sealed partial class EventEngine
{
    private readonly Dictionary<long, (NativeFieldSoundRequest Request, Memoria.FF8.Runtime.NativeGlobalSoundProcess? Process)> preparedFieldSounds = [];

    public Func<NativeFieldSoundTable?>? ResolveFieldSoundEffectTable { get; set; }
    public Func<int, NativeFieldSoundTable>? ReadNativeFieldSoundTable { get; set; }

    public void BindNativeFieldSoundWord()
    {
        if (NativeRuntimeProfile is { IsVerified: true } && ReadNativeFieldSoundTable?.Invoke(FieldId) is { Sha256: { } hash } current && !current.EffectIds.IsDefaultOrEmpty)
        {
            Scene.NativeFieldSoundWord = new NativeRetainedFieldSoundWord(FieldId, current.MemberName, hash, current.EffectIds[0]);
        }
    }

    private bool IsValidRetainedFieldSoundWord(NativeRetainedFieldSoundWord word)
    {
        if ((uint)word.FieldId > ushort.MaxValue || !IsNativeHash(word.Sha256) || !IsFieldSoundMember(word.MemberName))
        {
            return false;
        }
        return ReadNativeFieldSoundTable is null || ReadNativeFieldSoundTable(word.FieldId) is { } source &&
            source.MemberName == word.MemberName && source.Sha256 == word.Sha256 && !source.EffectIds.IsDefaultOrEmpty && source.EffectIds[0] == word.EffectId;
    }

    private static bool IsFieldSoundMember(string? member)
    {
        return !string.IsNullOrWhiteSpace(member) && member.EndsWith(".sfx", StringComparison.OrdinalIgnoreCase);
    }

    private static bool IsNativeHash(string? value)
    {
        return value is { Length: 64 } && value.All(Uri.IsHexDigit);
    }

    private string? UnsupportedFieldSound(Fiber fiber, int effectIndex)
    {
        if (fiber.Stack.Count < 3 || ResolveFieldSoundEffectTable is null)
        {
            return "EFFECTPLAY2 requires three original operands and the current field SFX table";
        }
        NativeFieldSoundTable? table;
        try
        {
            table = ResolveFieldSoundEffectTable();
        }
        catch (Exception exception) when (exception is IOException or InvalidDataException or ArgumentException or ArithmeticException or NotSupportedException or InvalidOperationException)
        {
            return $"EFFECTPLAY2 field table: {exception.Message}";
        }
        if (table is null || table.EffectIds.IsDefault || !IsFieldSoundMember(table.MemberName) || (table.Sha256 is null ? !table.EffectIds.IsEmpty : !IsNativeHash(table.Sha256)))
        {
            return "EFFECTPLAY2 requires original field SFX metadata";
        }
        // Native 471010 resets the count on a missing table and retains the backing DWORDs.
        // 51FF00 admits index == count. Only the first retained DWORD is represented here.
        NativeRetainedFieldSoundWord? retained = table.EffectIds.IsEmpty && effectIndex == 0 ? Scene.NativeFieldSoundWord : null;
        if (effectIndex == table.EffectIds.Length && retained is null)
        {
            return "EFFECTPLAY2 equal-count index requires the original retained loader DWORD";
        }
        int[] arguments = fiber.Stack.Take(3).Reverse().ToArray();
        uint volume = unchecked((uint)arguments[0]);
        uint pan = unchecked((uint)arguments[1]);
        uint rawMask = unchecked((uint)arguments[2]);
        GlobalSoundRequest? sound = null;
        PreparedGlobalSoundEmission? emission = null;
        if (retained is not null || effectIndex >= 0 && effectIndex < table.EffectIds.Length)
        {
            if (services.GlobalSoundProcess is not Memoria.FF8.Runtime.NativeGlobalSoundProcess process || !services.CanStoreGlobalSoundProcess)
            {
                return "EFFECTPLAY2 requires the current persistent global sound allocator";
            }
            try
            {
                emission = PrepareGlobalSound(retained?.EffectId ?? table.EffectIds[effectIndex], rawMask, unchecked((byte)pan), volume & 127, process);
                sound = emission.Request;
            }
            catch (Exception exception) when (exception is IOException or InvalidDataException or ArgumentException or ArithmeticException or NotSupportedException)
            {
                return $"EFFECTPLAY2 global descriptor: {exception.Message}";
            }
        }
        preparedFieldSounds[fiber.Sequence] = (new NativeFieldSoundRequest(1, FieldId, programHash, fiber.ObjectId, fiber.Script.Id, fiber.Position, Frame, effectIndex, table.MemberName, table.Sha256, table.EffectIds.Length, volume, pan, rawMask, sound) { RetainedWord = retained }, emission?.Process);
        return null;
    }

    private int[] ExecuteFieldSound(Fiber fiber, int effectIndex)
    {
        (NativeFieldSoundRequest request, Memoria.FF8.Runtime.NativeGlobalSoundProcess? process) = preparedFieldSounds[fiber.Sequence];
        if (process is not null)
        {
            try
            {
                services.SetGlobalSoundProcess(process);
            }
            catch (NotSupportedException exception)
            {
                throw NativeOwnerPublicationFault(fiber, exception);
            }
        }
        preparedFieldSounds.Remove(fiber.Sequence);
        int[] arguments = Pop(fiber, 3);
        EnsureNativeMediaHistoryBoundary();
        Scene.NativeFieldSoundRequests.Add(request);
        if (request.Sound is GlobalSoundRequest sound)
        {
            Scene.GlobalSoundRequests.Add(sound);
            AudioCommandExecuted?.Invoke(sound);
        }
        return [effectIndex, .. arguments];
    }

    private void ValidateFieldSoundCheckpoint(Checkpoint saved)
    {
        ValidateNativeMediaHistoryBoundary(saved.Scene);
        if (saved.Scene.NativeFieldSoundWord is { } word && !IsValidRetainedFieldSoundWord(word))
        {
            throw new InvalidDataException("Saved native field SFX loader word has inconsistent source provenance.");
        }
        foreach ((NativeFieldSoundRequest request, int index) in saved.Scene.NativeFieldSoundRequests.Select((request, index) => (request, index)))
        {
            bool rejected = request.EffectIndex < 0 || request.EffectIndex > request.TableCount;
            bool validHash = request.TableHash is null ? request.TableCount == 0 : IsNativeHash(request.TableHash);
            bool validIndex = request.RetainedWord is { } retained
                ? request.TableCount == 0 && request.EffectIndex == 0 && request.Sound?.OriginalEffectId == retained.EffectId && IsValidRetainedFieldSoundWord(retained)
                : request.EffectIndex != request.TableCount && rejected == (request.Sound is null);
            if (request.Version != 1 || (uint)request.FieldId > ushort.MaxValue || !IsNativeHash(request.ProgramHash) || request.ObjectId < 0 || request.ScriptId < 0 || request.Operation < 0 || request.Frame < 0 || request.TableCount < 0 || !validHash || !IsFieldSoundMember(request.TableMember) || !validIndex)
            {
                throw new InvalidDataException("Saved field SFX request has inconsistent table, operand or native range provenance.");
            }
            if (request.Sound is GlobalSoundRequest sound && (sound.RawChannelMask != request.RawChannelMask || sound.RawPan != unchecked((byte)request.RawPan) || sound.Volume != (request.RawVolume & 127) || !saved.Scene.GlobalSoundRequests.Contains(sound)))
            {
                throw new InvalidDataException("Saved field SFX request differs from its resolved global voice attempt.");
            }
            if (index >= saved.Scene.NativeMediaHistoryBoundary!.FieldSounds && (request.FieldId != saved.FieldId || request.ProgramHash != saved.ProgramHash || request.Frame > saved.Frame || !MatchesNativeMediaInstruction(request.ObjectId, request.ScriptId, request.Operation) || program!.Operations[request.Operation].Opcode != Albeoris.Games.FF8.Jsm.Jsm.Opcode.EFFECTPLAY2 || program.Operations[request.Operation].Parameter != request.EffectIndex))
            {
                throw new InvalidDataException("Saved field SFX request does not identify its original issuing instruction.");
            }
        }
    }

    private void CopyNativeMediaHistory(SceneEventState previous)
    {
        Scene.NativeFieldSoundWord = previous.NativeFieldSoundWord;
        Scene.NativeFieldSoundRequests.AddRange(previous.NativeFieldSoundRequests);
        Scene.NativeParticleRequests.AddRange(previous.NativeParticleRequests);
        Scene.NativeMediaHistoryBoundary = new NativeMediaHistoryBoundary(Scene.NativeFieldSoundRequests.Count, Scene.NativeParticleRequests.Count);
        preparedFieldSounds.Clear();
    }

    private void EnsureNativeMediaHistoryBoundary()
    {
        Scene.NativeMediaHistoryBoundary ??= new NativeMediaHistoryBoundary(Scene.NativeFieldSoundRequests.Count, Scene.NativeParticleRequests.Count);
    }

    private static void ValidateNativeMediaHistoryBoundary(SceneEventState scene)
    {
        if (scene.NativeMediaHistoryBoundary is not NativeMediaHistoryBoundary boundary)
        {
            if (scene.NativeFieldSoundRequests.Count != 0 || scene.NativeParticleRequests.Count != 0 || scene.NativeParticleSlots.Count != 0)
            {
                throw new InvalidDataException("Saved native media history has no current field boundary.");
            }
            return;
        }
        if (boundary.FieldSounds < 0 || boundary.FieldSounds > scene.NativeFieldSoundRequests.Count || boundary.ParticleRequests < 0 || boundary.ParticleRequests > scene.NativeParticleRequests.Count)
        {
            throw new InvalidDataException("Saved native media history boundary exceeds its retained requests.");
        }
    }

    private bool MatchesNativeMediaInstruction(int objectId, int scriptId, int operation)
    {
        return program is not null && (uint)objectId < program.Objects.Count && program.Objects[objectId].Scripts.Any(script => script.Id == scriptId && script.ContainsOperation(operation));
    }
}
