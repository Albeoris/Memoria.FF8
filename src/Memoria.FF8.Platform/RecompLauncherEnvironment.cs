namespace Memoria.FF8.Platform;

public static class RecompLauncherEnvironment
{
    internal const string DataVariable = "RECOMPLAUNCHER_DATA";

    public static bool IsActive => Environment.GetEnvironmentVariable("RECOMPLAUNCHER") == "1";
    public static bool IsBigPicture => IsActive && Environment.GetEnvironmentVariable("RECOMPLAUNCHER_MODE") == "bigpicture";

    public static void ConfigureTemporaryDirectory()
    {
        ApplicationPaths paths = ApplicationPaths.Current;
        if (paths.RecompLauncherData is null)
        {
            return;
        }
        string temporary = Path.Combine(paths.Cache, "tmp");
        Directory.CreateDirectory(temporary);
        foreach (string variable in new[] { "TMPDIR", "TMP", "TEMP" })
        {
            Environment.SetEnvironmentVariable(variable, temporary);
        }
        if (OperatingSystem.IsWindows())
        {
            Environment.SetEnvironmentVariable("DOTNET_BUNDLE_EXTRACT_BASE_DIR", Path.Combine(temporary, ".net"));
        }
    }
}
