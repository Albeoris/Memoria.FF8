using Memoria.FF8.Platform;

namespace Memoria.Launcher.Tests;

public sealed class FieldEditorLaunchTests
{
    [Theory]
    [InlineData(HostPlatform.Windows, "Memoria.FieldEditor.exe")]
    [InlineData(HostPlatform.Linux, "Memoria.FF8")]
    [InlineData(HostPlatform.MacOS, "Memoria.FF8")]
    public void ToolsLaunchTheIndependentEditorWithThePackagedDispatcherAndSelectedResources(HostPlatform platform, string editorName)
    {
        DirectoryInfo temp = Directory.CreateTempSubdirectory("memoria-launch-editor-");
        try
        {
            string package = temp.FullName;
            string data = Directory.CreateDirectory(Path.Combine(package, "Data")).FullName;
            string editorDirectory = Directory.CreateDirectory(Path.Combine(data, "FieldEditor")).FullName;
            string executable = Path.Combine(editorDirectory, editorName);
            string dispatcher = Path.Combine(data, platform.ExecutableName("Memoria.FF8"));
            File.WriteAllBytes(executable, []);
            File.WriteAllBytes(dispatcher, []);
            string installedGame = Path.Combine(package, "Installed FF8");
            string models = Path.Combine(package, "Model data");
            var start = GameInstallationSelection.CreateFieldEditorStartInfo(package, installedGame, GraphicsBackend.Vulkan, "en", models, null, "ru-RU", platform);
            Assert.Equal(executable, start.FileName);
            Assert.Equal(editorDirectory, start.WorkingDirectory);
            Assert.Equal(new[] { "--engine", dispatcher, "--game-dir", installedGame }, start.ArgumentList.Take(4));
            Assert.Contains("--graphics-backend", start.ArgumentList);
            Assert.Contains("Vulkan", start.ArgumentList);
            Assert.Contains(models, start.ArgumentList);
            Assert.Contains("ru-RU", start.ArgumentList);
            Assert.Equal(package, start.Environment[ApplicationInstallation.ModPackageDirectoryVariable]);
        }
        finally
        {
            temp.Delete(recursive: true);
        }
    }

    [Fact]
    public void DevelopmentArtifactsUseTheRequestedCompatibleBackend()
    {
        DirectoryInfo temp = Directory.CreateTempSubdirectory("memoria-launch-editor-dev-");
        try
        {
            string bin = Directory.CreateDirectory(Path.Combine(temp.FullName, "bin")).FullName;
            string launcher = Directory.CreateDirectory(Path.Combine(bin, "Memoria.Launcher", "release")).FullName;
            string editor = Path.Combine(Directory.CreateDirectory(Path.Combine(bin, "Memoria.FieldEditor", "release")).FullName, "Memoria.FieldEditor.exe");
            string engine = Path.Combine(Directory.CreateDirectory(Path.Combine(bin, "Memoria.FF8.App", "release")).FullName, "Memoria.FF8.exe");
            File.WriteAllBytes(editor, []);
            File.WriteAllBytes(engine, []);
            string manifest = Path.ChangeExtension(engine, ".deps.json");
            File.WriteAllText(manifest, """{"libraries":{"MonoGame.Runtime.Windows.DX12/3.8":{}}}""");
            var start = GameInstallationSelection.CreateFieldEditorStartInfo(launcher, temp.FullName, GraphicsBackend.Direct3D12, "en", null, null, null, HostPlatform.Windows);
            string? configuredEditor = ConfiguredExecutable("MEMORIA_FF8_FIELD_EDITOR_PATH");
            string? configuredEngine = ConfiguredExecutable("MEMORIA_FF8_APP_PATH");
            Assert.Equal(configuredEditor ?? editor, start.FileName);
            Assert.Equal(configuredEngine ?? engine, start.ArgumentList[1]);
            Assert.Equal(configuredEngine, FieldEditorDevelopmentInstall.FindEngine(launcher, HostPlatform.Windows, GraphicsBackend.Vulkan));
            File.WriteAllText(manifest, """{"libraries":{"MonoGame.Framework.WindowsDX/3.8":{}}}""");
            Assert.Equal(configuredEngine, FieldEditorDevelopmentInstall.FindEngine(launcher, HostPlatform.Windows, GraphicsBackend.Auto));
            File.WriteAllText(manifest, """{"libraries":{"MonoGame.Runtime.Windows.Vulkan/3.8":{}}}""");
            Assert.Equal(configuredEngine ?? engine, FieldEditorDevelopmentInstall.FindEngine(launcher, HostPlatform.Windows, GraphicsBackend.Auto));
        }
        finally
        {
            temp.Delete(recursive: true);
        }
    }

    private static string? ConfiguredExecutable(string name)
    {
        string? value = Environment.GetEnvironmentVariable(name);
        return Path.IsPathFullyQualified(value ?? "") && File.Exists(value) ? value : null;
    }
}
