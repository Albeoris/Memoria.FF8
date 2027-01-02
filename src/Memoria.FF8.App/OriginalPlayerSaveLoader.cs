using Memoria.FF8.Assets;
using Memoria.FF8.Resources;
using Memoria.FF8.Runtime;

namespace Memoria.FF8;

internal static class OriginalPlayerSaveLoader
{
    public static GameState Load(string path, string gameDirectory, GameAssets? sharedAssets = null, ResourceService? resources = null, string? mediaToolsDirectory = null, Func<string, string>? resolveGameFile = null)
    {
        using FileStream selected = File.OpenRead(path);
        return Load(selected, gameDirectory, sharedAssets, resources, mediaToolsDirectory, resolveGameFile);
    }

    internal static GameState Load(Stream selected, string gameDirectory, GameAssets? sharedAssets = null, ResourceService? resources = null, string? mediaToolsDirectory = null, Func<string, string>? resolveGameFile = null)
    {
        using GameAssets? ownedAssets = sharedAssets is null ? new GameAssets(gameDirectory, resources: resources) : null;
        GameAssets assets = sharedAssets ?? ownedAssets!;
        byte[] source = new byte[checked((int)(selected.Length - selected.Position))];
        selected.ReadExactly(source);
        GameSession imported = Import(source, assets);
        using MovieClock clock = new(imported, gameDirectory, mediaToolsDirectory, resolveGameFile);
        using GameWorld candidate = new(imported, gameDirectory, clock, resources, resolveGameFile: resolveGameFile, sharedAssets: assets);
        candidate.EnsureField();
        if (imported.State.Scene == SceneKind.Field)
        {
            imported.SetEventState(candidate.Events.Capture());
        }
        return imported.State;
    }

    internal static GameSession Import(byte[] source, GameAssets assets)
    {
        GameState state = NativePcSaveConverter.Import(source, assets);
        NativeBattleRetainedMemory memory = state.NativeBattleMemory ?? throw new InvalidDataException("Original save import requires its fresh native process memory.");
        return new GameSession(state with { NativeBattleMemory = NativeExecutionStackSelection.Apply(memory, NativeExecutionStackSelection.Read(NativeExecutionStackSelection.ConfiguredPath)) });
    }
}
