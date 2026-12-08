using System.Text.Json;
using Memoria.FF8.Events;
using Memoria.FF8.Mods;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.GameUi;

internal interface INativeTutorialPresentation
{
    MenuController Menu { get; }
    bool IsComplete { get; }
    bool WaitingForInput { get; }
    object Status { get; }
    bool Apply(PlayerAction action);
    void RefreshPresentation();
    JsonElement Capture();
}

internal sealed class NativeTutorialNotice : INativeTutorialPresentation
{
    internal const string Screen = "tutorial-unavailable";
    private readonly NativeTutorialUnavailability rule;
    private readonly Func<string?> readLanguage;
    private readonly JsonElement playback;

    internal NativeTutorialNotice(NativeTutorialUnavailability rule, Func<string?> readLanguage, JsonElement? saved, Func<UiPreferences>? preferences)
    {
        this.rule = rule;
        this.readLanguage = readLanguage;
        playback = saved ?? JsonSerializer.SerializeToElement(new NoticeSnapshot(1, rule.Id));
        if (playback.ValueKind != JsonValueKind.Object || !IsNoticeSnapshot(playback, rule.Id) &&
            (!playback.TryGetProperty(nameof(NativeTutorialSnapshot.Version), out JsonElement version) || version.ValueKind != JsonValueKind.Number || !version.TryGetInt32(out int format) || format is not (1 or 2 or 3) ||
                !playback.TryGetProperty(nameof(NativeTutorialSnapshot.TutorialId), out JsonElement id) || id.ValueKind != JsonValueKind.Number || !id.TryGetInt32(out int lessonId) || lessonId != rule.Id ||
                !playback.TryGetProperty(nameof(NativeTutorialSnapshot.ResourceHash), out JsonElement hash) || hash.ValueKind != JsonValueKind.String ||
                !playback.TryGetProperty(nameof(NativeTutorialSnapshot.Party), out JsonElement party) || party.ValueKind != JsonValueKind.Object))
        {
            throw new InvalidDataException("Saved tutorial notice changed its playback owner.");
        }

        Menu = new MenuController(() => new MenuData(), _ => throw new InvalidOperationException("The tutorial notice has no menu actions."));
        if (preferences is not null)
        {
            Menu.ConnectPreferences(preferences);
            Menu.Presentation = preferences().MenuPresentation;
        }
        Menu.Register(new MenuScreenDefinition { Id = Screen, Title = "", Help = "", Entries = _ => [] });
        Menu.Open(Screen);
        RefreshPresentation();
    }

    private sealed record NoticeSnapshot(int TutorialNoticeVersion, int TutorialId);

    internal static bool IsNoticeSnapshot(JsonElement playback, int tutorialId)
    {
        if (playback.ValueKind != JsonValueKind.Object || !playback.TryGetProperty(nameof(NoticeSnapshot.TutorialNoticeVersion), out JsonElement version))
        {
            return false;
        }
        if (version.ValueKind != JsonValueKind.Number || !version.TryGetInt32(out int format) || format != 1 || playback.EnumerateObject().Count() != 2 ||
            !playback.TryGetProperty(nameof(NoticeSnapshot.TutorialId), out JsonElement id) || id.ValueKind != JsonValueKind.Number || !id.TryGetInt32(out int savedId) || savedId != tutorialId)
        {
            throw new InvalidDataException("Saved tutorial notice changed its lesson or version.");
        }
        return true;
    }

    public MenuController Menu { get; }
    public bool IsComplete { get; private set; }
    public bool WaitingForInput => !IsComplete;
    public object Status => new { TutorialId = rule.Id, Notice = rule.Message(readLanguage()), WaitingForInput, IsComplete, Menu.ScreenId };

    public bool Apply(PlayerAction action)
    {
        if (IsComplete || action.Kind is not (PlayerActionKind.Wait or PlayerActionKind.Confirm or PlayerActionKind.Cancel))
        {
            return false;
        }
        if (action.Kind is PlayerActionKind.Confirm or PlayerActionKind.Cancel)
        {
            IsComplete = true;
        }
        return true;
    }

    public void RefreshPresentation()
    {
        Menu.ShowTutorialMessage(rule.Message(readLanguage()), 192, 128);
    }

    public JsonElement Capture() => playback;
}
