using System.Text.Json;
using Memoria.FF8.Runtime;
using Memoria.FF9.Resources;
using Memoria.FF9.Runtime;

namespace Memoria.FF8;

internal sealed class Ff9GameStart(string root, string? language, string savePath) : IDisposable
{
    private Ff9Resources? resources;

    internal Ff9Resources Resources => resources ??= new Ff9Resources(root, language ?? "US");
    internal string SavePath => savePath;
    internal bool ContinueSelected { get; private set; }
    internal string? Notice { get; private set; }

    internal Ff9Session Open(string? resume, bool headless)
    {
        return resume == null ? Ff9Session.NewGame(Resources, retainEffectGraphics: !headless) : Restore(resume, language, headless);
    }

    internal Ff9Session? UpdateTitle(InputFrame input)
    {
        if (input.MenuVertical != 0)
        {
            ContinueSelected = !ContinueSelected;
            Notice = null;
        }
        if (input.Cancel)
        {
            Notice = null;
            return null;
        }
        if (!input.Confirm)
        {
            return null;
        }
        if (!ContinueSelected)
        {
            return Open(null, headless: false);
        }

        try
        {
            return Restore(savePath, requiredLanguage: null, headless: false);
        }
        catch (Exception error) when (error is FileNotFoundException or DirectoryNotFoundException)
        {
            Notice = "No quick save found.";
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or InvalidDataException or JsonException or NotSupportedException)
        {
            Notice = "Could not load the quick save.";
        }
        return null;
    }

    private Ff9Session Restore(string path, string? requiredLanguage, bool headless)
    {
        byte[] saved = File.ReadAllBytes(path);
        using MemoryStream stream = new(saved, writable: false);
        string savedLanguage = requiredLanguage ?? Ff9Session.ReadSaveLanguage(stream);
        if (resources != null && resources.Language == savedLanguage)
        {
            return Ff9Session.Restore(resources, saved, retainEffectGraphics: !headless);
        }

        // A title-screen Continue uses the save's event scripts, even when New Game uses another language.
        Ff9Resources selected = new(root, savedLanguage);
        Ff9Session session;
        try
        {
            session = Ff9Session.Restore(selected, saved, retainEffectGraphics: !headless);
        }
        catch
        {
            selected.Dispose();
            throw;
        }
        resources?.Dispose();
        resources = selected;
        return session;
    }

    public void Dispose()
    {
        resources?.Dispose();
    }
}
