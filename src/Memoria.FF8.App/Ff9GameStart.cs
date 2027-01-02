using System.Text.Json;
using Memoria.FF7.Runtime;
using Memoria.FF8.Runtime;
using Memoria.FF9.Resources;
using Memoria.FF9.Runtime;

namespace Memoria.FF8;

internal enum Ff9TitleSound
{
    Cancel = 101,
    Unavailable = 102,
    Select = 103,
    Continue = 1261,
    NewGame = 3096
}

internal sealed class Ff9GameStart(string root, string? language, string savePath, string? modsDirectory = null, Memoria.FF8.Platform.ModDirectories? modLocations = null) : IDisposable
{
    private Ff9Resources? resources;

    private string TitleLanguage => language ?? "US";
    internal Ff9Resources Resources => resources ??= Mods.Ff9ModMount.Open(root, TitleLanguage, modsDirectory, modLocations);
    internal CombinedSessionSave? Envelope { get; private set; }
    internal string SavePath => savePath;
    private int selection;
    internal bool ContinueSelected => selection == 1;
    internal bool CrossWorldSelected => selection == 2;
    internal event Action? OpenCrossWorld;
    internal event Action? OpenContinue;
    internal Action<Ff9Session, CombinedSessionSave>? PrepareGuests { get; set; }
    internal string? Notice { get; private set; }

    internal void ShowNotice(string message)
    {
        Notice = message;
    }

    internal void ReturnToTitle()
    {
        if (resources != null && !resources.Language.Equals(TitleLanguage, StringComparison.OrdinalIgnoreCase))
        {
            resources.Dispose();
            resources = null;
        }
        Envelope = null;
        Notice = null;
        selection = 0;
    }

    internal void PlayTitleMusic(Ff9FieldAudio audio)
    {
        try
        {
            int id = Resources.MovieAudioId("FMV000") ?? throw new InvalidDataException("Missing FFIX title music.");
            audio.PlayMovieMusic(id);
        }
        catch (Exception error) when (GameInstallationCheck.IsInstallationError(error) || error is JsonException)
        {
            ShowNotice($"Sound unavailable. {error.Message}");
        }
    }

    internal Ff9Session Open(string? resume, bool headless)
    {
        if (resume != null)
        {
            return Restore(resume, language, headless);
        }
        Envelope = null;
        return Ff9Session.NewGame(Resources, retainEffectGraphics: !headless);
    }

    internal Ff9Session? UpdateTitle(InputFrame input)
    {
        return UpdateTitle(input, out _);
    }

    internal Ff9Session? UpdateTitle(InputFrame input, out Ff9TitleSound? sound)
    {
        sound = null;
        if (input.MenuVertical != 0)
        {
            int count = OpenCrossWorld == null ? 2 : 3;
            selection = (selection + Math.Sign(input.MenuVertical) + count) % count;
            Notice = null;
            sound = Ff9TitleSound.Select;
        }
        if (input.Cancel)
        {
            if (Notice != null)
            {
                sound = Ff9TitleSound.Cancel;
            }
            Notice = null;
            return null;
        }
        if (!input.Confirm)
        {
            return null;
        }
        if (CrossWorldSelected)
        {
            sound = Ff9TitleSound.Select;
            OpenCrossWorld?.Invoke();
            return null;
        }
        if (!ContinueSelected)
        {
            sound = Ff9TitleSound.NewGame;
            return Open(null, headless: false);
        }

        if (OpenContinue != null)
        {
            sound = Ff9TitleSound.Continue;
            OpenContinue();
            return null;
        }
        try
        {
            Ff9Session restored = Restore(savePath, requiredLanguage: null, headless: false);
            sound = Ff9TitleSound.Continue;
            return restored;
        }
        catch (Exception error) when (error is FileNotFoundException or DirectoryNotFoundException)
        {
            Notice = "No quick save found.";
        }
        catch (Exception error) when (GameInstallationCheck.IsInstallationError(error) || error is JsonException or InvalidOperationException)
        {
            Notice = "Could not load the quick save.";
        }
        sound = Ff9TitleSound.Unavailable;
        return null;
    }

    internal Ff9Session LoadSlot(PlayerSaveStore store, int slot)
    {
        if (!store.IsOriginalSlot(slot))
        {
            return Restore(store.GetPath(slot), null, headless: false);
        }
        Ff9Session restored = store.LoadFf9Native(slot, Resources);
        Envelope = null;
        return restored;
    }

    private Ff9Session Restore(string path, string? requiredLanguage, bool headless)
    {
        using FileStream file = File.OpenRead(path);
        if (CrossoverSaveAdapter.ReadEnvelope(file) is { } envelope)
        {
            return RestoreCombined(envelope, headless);
        }
        if (file.Length > CrossWorldSession.MaximumStandaloneBytes)
        {
            throw new InvalidDataException("The selected save exceeds the supported size.");
        }
        byte[] saved = new byte[file.Length];
        file.ReadExactly(saved);
        Ff9Session restored = RestorePayload(saved, requiredLanguage, headless);
        Envelope = null;
        return restored;
    }

    internal Ff9Session RestoreCombined(CombinedSessionSave envelope, bool headless)
    {
        envelope.Validate();
        byte[] payload = envelope.Ff9Payload ?? throw new InvalidDataException("This save has no FFIX continuation.");
        CombinedSessionSave selected = CrossoverSaveAdapter.SelectWorld(envelope, SessionGame.Ff9);
        CharacterMappingAssociations.Validate(selected.MappingsFor(SessionGame.Ff9));
        Ff9Session restored = RestorePayload(payload, null, headless, selected);
        Envelope = selected;
        return restored;
    }

    private Ff9Session RestorePayload(byte[] saved, string? requiredLanguage, bool headless, CombinedSessionSave? envelope = null)
    {
        using MemoryStream stream = new(saved, writable: false);
        string savedLanguage = requiredLanguage ?? Ff9Session.ReadSaveLanguage(stream);
        Ff9Session Prepare(Ff9Resources candidate)
        {
            Ff9Session restored = Ff9Session.Restore(candidate, saved, retainEffectGraphics: !headless);
            if (envelope != null)
            {
                if (restored.Battle is { } battle && envelope.MappingsFor(SessionGame.Ff9).Any(mapping => battle.Units.Any(unit => unit.Member?.Slot == mapping.StoryCharacter)))
                {
                    throw new InvalidDataException("A native FFIX battle cannot be resumed with a different party.");
                }
                PrepareGuests?.Invoke(restored, envelope);
            }
            return restored;
        }
        if (resources != null && resources.Language == savedLanguage)
        {
            return Prepare(resources);
        }

        // A title-screen Continue uses the save's event scripts, even when New Game uses another language.
        Ff9Resources selected = Mods.Ff9ModMount.Open(root, savedLanguage, modsDirectory, modLocations);
        Ff9Session session;
        try
        {
            session = Prepare(selected);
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
