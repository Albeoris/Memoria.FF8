namespace Memoria.Launcher;

internal static class LauncherCapabilities
{
    private static bool SupportedDesktop => OperatingSystem.IsWindows() || OperatingSystem.IsLinux() || OperatingSystem.IsMacOS();
    public static bool CanLaunchGame => SupportedDesktop && Memoria.FF8.Platform.HostPlatforms.IsSupportedArchitecture;
    public static bool CanUpdate => SupportedDesktop && Memoria.FF8.Platform.HostPlatforms.IsSupportedArchitecture && !Memoria.FF8.Platform.RecompLauncherEnvironment.IsActive;
    public static StringComparer PathComparer => OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;
    public static string GameStatus => Ui.Get("Core.GamePlatformRequired");
    public static string UpdateStatus => Ui.Get(Memoria.FF8.Platform.RecompLauncherEnvironment.IsActive ? "Updates.RecompLauncherManaged" : "Core.UpdatePlatformRequired");
}
