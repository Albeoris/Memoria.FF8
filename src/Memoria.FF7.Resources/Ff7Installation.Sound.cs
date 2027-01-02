namespace Memoria.FF7.Resources;

public sealed partial class Ff7Installation
{
    public static bool IsExternalSound(string path)
    {
        if (!path.StartsWith("sfx/", StringComparison.OrdinalIgnoreCase) && !path.StartsWith("ambient/", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }
        string name = path[(path.IndexOf('/') + 1)..].ToLowerInvariant();
        if (name == "config.toml")
        {
            return true;
        }
        if (!name.EndsWith(".ogg", StringComparison.Ordinal))
        {
            return false;
        }
        string stem = name[..^4];
        return stem.Length is > 0 and <= 64 && stem.All(c => char.IsAsciiLetterOrDigit(c) || c == '_') && stem.Any(char.IsAsciiDigit);
    }

    public string? ExternalSoundPath(string name, bool ambient)
    {
        string path = (ambient ? "ambient/" : "sfx/") + name + ".ogg";
        return IsExternalSound(path) ? Replacement(path) : null;
    }
}
