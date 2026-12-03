using Memoria.FF8.Mods;

namespace Memoria.FieldEditor;

internal sealed partial class EditorDocument
{
    public void SetDecoration(FieldBackgroundPatch selector, bool? visible)
    {
        Draft previous = Snapshot();
        if (Presentation.SetBackground(selector, visible))
        {
            PushUndo(previous);
        }
    }
}
