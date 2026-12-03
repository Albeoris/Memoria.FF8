using System.Globalization;
using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Styling;
using Avalonia.Themes.Fluent;
using Memoria.FF8.Platform;

namespace Memoria.FieldEditor;

internal static class Program
{
    [STAThread]
    private static int Main(string[] args)
    {
        return AppBuilder.Configure(() => new EditorApp(args)).UsePlatformDetect().StartWithClassicDesktopLifetime(args);
    }
}

internal sealed class EditorApp(string[] arguments) : Application
{
    public override void Initialize()
    {
        RequestedThemeVariant = ThemeVariant.Dark;
        Styles.Add(new FluentTheme());
    }

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            try
            {
                EditorOptions options = EditorOptions.Parse(arguments);
                desktop.MainWindow = new EditorWindow(options);
            }
            catch (ArgumentException exception)
            {
                desktop.MainWindow = EditorDialogs.MessageWindow("Memoria Field Editor", exception.Message);
            }
        }
        base.OnFrameworkInitializationCompleted();
    }
}

internal sealed record EditorOptions(string? GameDirectory, string? EnginePath, string? ResourceLanguage, string? ModelSourceDirectory, GraphicsBackend? GraphicsBackend, string? MediaToolsDirectory, string? ModsDirectory, string? UiLanguage)
{
    public static EditorOptions Parse(string[] arguments)
    {
        Dictionary<string, string> values = new(StringComparer.Ordinal);
        for (int index = 0; index < arguments.Length; index += 2)
        {
            string argument = arguments[index];
            if (index + 1 == arguments.Length || argument is not ("--game-dir" or "--engine" or "--resource-language" or "--model-source-dir" or "--graphics-backend" or "--media-tools" or "--mods-dir" or "--ui-language") || !values.TryAdd(argument, arguments[index + 1]))
            {
                throw new ArgumentException($"Invalid field editor argument: {argument}");
            }
        }
        return new(values.GetValueOrDefault("--game-dir"), values.GetValueOrDefault("--engine"), values.GetValueOrDefault("--resource-language"), values.GetValueOrDefault("--model-source-dir"), values.TryGetValue("--graphics-backend", out string? backend) ? GraphicsBackendSelection.Parse(backend) : null, values.GetValueOrDefault("--media-tools"), values.GetValueOrDefault("--mods-dir"), values.GetValueOrDefault("--ui-language"));
    }
}

internal sealed class EditorText(string? selectedLanguage)
{
    private readonly bool russian = (selectedLanguage ?? CultureInfo.CurrentUICulture.Name).StartsWith("ru", StringComparison.OrdinalIgnoreCase);

    public string Get(string english, string russianText) => russian ? russianText : english;
}
