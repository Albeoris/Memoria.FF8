using Memoria.FF8.Runtime;

namespace Memoria.FF8.GameUi;

public sealed partial class MenuController
{
    private Func<NativeCharacterVitals?>? readClassicJunctionVitals;
    private Action<NativeCharacterVitals>? writeClassicJunctionVitals;
    private NativeJunctionVisit? classicJunctionVisit;
    private MenuInput classicJunctionAfterHitPointsNotice;

    internal void ConnectClassicJunctionVisit(Func<NativeCharacterVitals?> read, Action<NativeCharacterVitals> write)
    {
        readClassicJunctionVitals = read;
        writeClassicJunctionVitals = write;
    }

    internal string ClassicJunctionHitPointsPrompt => ClassicJunctionGeneralText(116, SystemText("junction.classic.hp-prompt", "Changes current HP\nOK?"));

    private string ClassicJunctionStaleVisitText => SystemText("junction.dashboard.undo-stale", "Undo is unavailable because the relevant game state changed.");

    internal IReadOnlyList<MenuEntry> ClassicJunctionHitPointsEntries()
    {
        bool canRestore = classicJunctionVisit?.IsCurrent(readClassicJunctionVitals?.Invoke()) == true;
        return
        [
            new MenuEntry("yes", ClassicJunctionGeneralText(94, SystemText("ui.executeguardianforcetransfer.entry.label.yes", "Yes")), ClassicJunctionHitPointsPrompt, Action: new MenuAction("classic-junction-hp", "yes")),
            new MenuEntry("keep", ClassicJunctionText(58, SystemText("junction.classic.keep-previous-setting", "Keep previous setting")), ClassicJunctionHitPointsPrompt, Action: new MenuAction("classic-junction-hp", "keep"), Enabled: canRestore) { DisabledReason = canRestore ? null : ClassicJunctionStaleVisitText }
        ];
    }

    private bool PrepareClassicJunctionMutation(MenuAction action, out NativeCharacterVitals? before)
    {
        before = null;
        if (!IsClassicJunctionScreen || action.Kind is not ("junction-gf" or "junction-gf-reassign" or "junction-magic" or "junction-magic-reassign" or "junction-off" or "junction-auto" or "junction-command" or "junction-ability"))
        {
            return true;
        }
        before = readClassicJunctionVitals?.Invoke()?.DeepCopy();
        if (before is null)
        {
            return true;
        }
        if (classicJunctionVisit is null)
        {
            classicJunctionVisit = new NativeJunctionVisit(before);
        }
        else if (!classicJunctionVisit.IsCurrent(before))
        {
            Message = ClassicJunctionStaleVisitText;
            SetActionSound(MenuSound.Error);
            return false;
        }
        return true;
    }

    private bool RequestClassicJunctionHitPointsNotice(MenuInput continuation)
    {
        if (!IsClassicJunctionScreen || classicJunctionVisit is null)
        {
            return false;
        }
        if (!classicJunctionVisit.RequiresHitPointConfirmation)
        {
            classicJunctionVisit = null;
            return false;
        }
        classicJunctionAfterHitPointsNotice = continuation;
        Push("junction-hp-confirm");
        return true;
    }

    private bool ExecuteClassicJunctionHitPointsNotice(MenuAction action)
    {
        if (action.Kind != "classic-junction-hp")
        {
            return false;
        }
        if (ScreenId != "junction-hp-confirm" || classicJunctionVisit is not { } visit || action.SubjectId is not ("yes" or "keep"))
        {
            return true;
        }
        NativeCharacterVitals? vitals = readClassicJunctionVitals?.Invoke();
        if (vitals is not null && visit.IsCurrent(vitals))
        {
            writeClassicJunctionVitals!(visit.Resolve(vitals, keepPreviousSettings: action.SubjectId == "keep"));
        }
        else if (action.SubjectId == "keep")
        {
            Message = ClassicJunctionStaleVisitText;
            SetActionSound(MenuSound.Error);
            return true;
        }
        classicJunctionVisit = null;
        _liveData = null;
        MenuInput continuation = classicJunctionAfterHitPointsNotice;
        if (_history.TryPop(out string? source))
        {
            ScreenId = source;
            Message = "";
            _view = null;
        }
        Navigate(continuation);
        return true;
    }
}
