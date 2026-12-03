using System.Text.Json.Nodes;
using Memoria.FF8.Assets;
using Memoria.FF8.Mods;

namespace Memoria.FieldEditor.Tests;

public sealed class EditorRouteAndDescriptionTests
{
    [Fact]
    public void AuthoredWaypointsReorderRemoveAndReopenOnOneNativeMovementAnchor()
    {
        string? game = Environment.GetEnvironmentVariable("MEMORIA_FF8_GAME_DIR");
        Assert.SkipUnless(game is not null && Directory.Exists(game), "Set MEMORIA_FF8_GAME_DIR to installed FFVIII resources.");
        using GameAssets assets = new(game!);
        EditorField field = new(assets, 142);
        EditorSite move = field.Sites.Single(site => site.Kind == EditorSiteKind.Move && site.Arguments[0].Value == -4233 && site.Arguments[1].Value == -5514);
        EditorSite next = field.Sites.Single(site => site.ScriptPointer == move.ScriptPointer && site.Kind == EditorSiteKind.Move && site.Arguments[0].Value == -451);
        using Fixture root = new();
        EditorMod package = EditorMod.Create(root.Contents, "waypoint-test", "Waypoint test");
        EditorDocument document = new(field, package);
        EditorWaypoint first = new(-4112, -5514, 8341, 0), second = new(-4460, -5820, 8341, 0);
        document.SetWaypoints(move, [first, second]);
        document.SetWaypoints(move, [second, first]);
        Assert.Empty(document.Waypoints(next));
        Assert.Equal(-451, document.Value(next, 0));
        Assert.Single(document.ActiveEdits);
        Assert.Equal(move.Start, document.ActiveEdits[0].Operation);
        Assert.Empty(document.ActiveEdits[0].Expect);
        document.Undo();
        Assert.Equal(new[] { first, second }, document.Waypoints(move));
        document.Redo();
        document.Save();
        EditorDocument reopened = new(field, package);
        Assert.Equal(new[] { second, first }, reopened.Waypoints(move));
        FieldScriptInstruction[] originalFollow = FieldScriptCompiler.ReadInstructions(field.Program).Where(word => word.ScriptPointer == move.ScriptPointer && word.Opcode == "PMOVEA").ToArray();
        Assert.Single(originalFollow);
        Assert.Equal(originalFollow.Select(word => word.EncodedWord), FieldScriptCompiler.ReadInstructions(reopened.Compile().Program)
            .Where(word => word.ScriptPointer == move.ScriptPointer && word.Opcode == "PMOVEA").Select(word => word.EncodedWord));
        reopened.SetWaypoints(move, []);
        reopened.Save();
        EditorDocument clean = new(field, package);
        Assert.Empty(clean.ActiveEdits);
        Assert.Equal(field.Program, clean.Compile().Program);
    }

    [Fact]
    public void LauncherDescriptionsUpdateSevenLanguagesWithoutReplacingPackageMetadata()
    {
        using Fixture root = new();
        EditorMod package = EditorMod.Create(root.Contents, "description-test", "Description test");
        string path = Path.Combine(package.Directory, NativeModDescriptor.FileName);
        JsonObject existing = JsonNode.Parse(File.ReadAllBytes(path))!.AsObject();
        existing["requiresExplicitEnable"] = true;
        existing["description"]!["pt-BR"] = "Descrição mantida";
        EditorFile.Write(path, System.Text.Json.JsonSerializer.SerializeToUtf8Bytes(existing), overwrite: true);
        EditorModDescriptions descriptions = new(package);
        var translated = EditorModDescriptions.Languages.ToDictionary(language => language, language => "Line 1\n" + language, StringComparer.Ordinal);
        byte[] content = descriptions.Prepare(translated);
        descriptions.Save(content);
        NativeModDescriptor descriptor = NativeModDescriptor.Read(path);
        Assert.True(descriptor.RequiresExplicitEnable);
        Assert.Equal("Descrição mantida", descriptor.DescriptionForLanguage("pt-BR"));
        Assert.All(translated, pair => Assert.Equal(pair.Value, descriptor.DescriptionForLanguage(pair.Key)));
        Assert.Throws<IOException>(() => descriptions.Save(content));
    }

    private sealed class Fixture : IDisposable
    {
        private readonly DirectoryInfo root = Directory.CreateTempSubdirectory("memoria-editor-route-test-");
        public string Contents => root.CreateSubdirectory("Mods").FullName;

        public void Dispose()
        {
            Assert.Equal(Path.TrimEndingDirectorySeparator(Path.GetFullPath(Path.GetTempPath())), root.Parent!.FullName, ignoreCase: OperatingSystem.IsWindows());
            Assert.StartsWith("memoria-editor-route-test-", root.Name, StringComparison.Ordinal);
            root.Delete(recursive: true);
        }
    }
}
