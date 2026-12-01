using Memoria.FF8.GameUi;

namespace Memoria.FF8.App.Tests;

public sealed class NativeTextPreferenceTests
{
    [Fact]
    public void OriginalPresetPersistsNativeProfileAndSystemSwitchRestoresAdaptive()
    {
        string path = Path.Combine(Path.GetTempPath(), "memoria-font-preferences-" + Guid.NewGuid().ToString("N"), "ui.json");
        try
        {
            UiPreferences preferences = new UiPreferences().WithSetting("Native font profile", "multilingual-atlases").WithSetting("Text fonts", "Native").WithSetting("Text layout", "Original-compatible");
            preferences.Save(path);
            UiPreferences loaded = UiPreferences.Load(path);
            Assert.Equal(GameTextFontMode.Native, loaded.TextFontMode);
            Assert.Equal(GameTextLayoutMode.OriginalCompatible, loaded.TextLayoutMode);
            Assert.Equal("multilingual-atlases", loaded.NativeFontProfileId);
            loaded.WithSetting("Text fonts", "System").Save(path);
            loaded = UiPreferences.Load(path);
            Assert.Equal(GameTextFontMode.System, loaded.TextFontMode);
            Assert.Equal(GameTextLayoutMode.Adaptive, loaded.TextLayoutMode);
            Assert.Equal("multilingual-atlases", loaded.NativeFontProfileId);
            UiPreferences system = loaded.WithSetting("Text layout", "Original-compatible");
            Assert.Equal(GameTextFontMode.System, system.TextFontMode);
            Assert.Equal(GameTextLayoutMode.Adaptive, system.TextLayoutMode);
        }
        finally
        {
            Directory.Delete(Path.GetDirectoryName(path)!, true);
        }
    }

    [Fact]
    public void LoadingRejectsUnknownModesAndNormalizesSystemLayout()
    {
        string path = Path.Combine(Path.GetTempPath(), "memoria-font-invalid-" + Guid.NewGuid().ToString("N") + ".json");
        try
        {
            File.WriteAllText(path, "{\"TextFontMode\":100}");
            Assert.Throws<InvalidDataException>(() => UiPreferences.Load(path));
            File.WriteAllText(path, "{\"TextLayoutMode\":100}");
            Assert.Throws<InvalidDataException>(() => UiPreferences.Load(path));
            File.WriteAllText(path, "{\"TextLayoutMode\":1,\"TextFontMode\":0,\"UiFontSize\":34}");
            UiPreferences loaded = UiPreferences.Load(path);
            Assert.Equal(GameTextLayoutMode.Adaptive, loaded.TextLayoutMode);
            Assert.Equal(34, loaded.UiFontSize);
        }
        finally
        {
            File.Delete(path);
        }
    }
}
