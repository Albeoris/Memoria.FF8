using Memoria.FF8.Assets;
using Memoria.FF8.Ui;

namespace Memoria.FF8.GameUi;

internal sealed partial class ModelBrowserWorkspace
{
    private void AddOffsetControls(UiStack controls, System.Numerics.Vector3 offset, Action<int, float> shift)
    {
        for (int i = 0; i < 3; i++)
        {
            int axis = i;
            UiGrid row = Grid([1, 2, 1]);
            row.Children.Add(Button("model-visual-shift-minus-" + i, "−", () => shift(axis, -1)));
            UiElement label = Label($"{"XYZ"[axis]} {offset[axis]:G4}", 16);
            label.GridColumn = 1;
            row.Children.Add(label);
            row.Children.Add(Button("model-visual-shift-plus-" + i, "+", () => shift(axis, 1), column: 2));
            controls.Children.Add(row);
        }
    }

    private void AddVisualMapping(UiStack controls, ModelVisualEditor editor)
    {
        controls.Children.Add(Button("model-visual-edit", Text("model.visual.binding", "Model binding"), editor.ToggleExpanded, value: editor.Expanded ? "−" : "+"));
        if (editor.Target.StartsWith("field/", StringComparison.Ordinal))
        {
            controls.Children.Add(Button("model-visual-package-asset", Text("model.visual.package-asset", "Save for individual field actors"), editor.TogglePackageAsset, value: editor.PackageAsset ? "✓" : "□"));
        }
        controls.Children.Add(Button("model-visual-compare", Text("model.visual.original", "Show original"), editor.ToggleComparison, value: editor.CompareOriginal ? "✓" : "□"));
        if (editor.Error is not null)
        {
            controls.Children.Add(Label(editor.Error, 16));
        }
        if (!editor.Expanded)
        {
            return;
        }

        UiGrid tabs = Grid([1, 1]);
        tabs.Children.Add(Button("model-visual-actions", Text("model.visual.actions", "Actions"), () => editor.SelectTab(true), value: editor.EditingActions ? "›" : ""));
        tabs.Children.Add(Button("model-visual-joints", Text("model.visual.joints", "Joints"), () => editor.SelectTab(false), value: editor.EditingActions ? "" : "›", column: 1));
        controls.Children.Add(tabs);
        if (editor.DiscoverBanks is not null)
        {
            controls.Children.Add(Button("model-visual-banks", Text("model.visual.banks", "Animation bank"), editor.OpenBanks, value: editor.Bank));
            if (editor.Banks is { } banks)
            {
                foreach (string bank in banks)
                {
                    controls.Children.Add(Button("model-visual-bank-" + bank, bank, () => editor.ChooseBank(bank)));
                }
                return;
            }
        }
        if (editor.Native.Kind == "battle")
        {
            ModelVisualSocketMap? socket = editor.Mapping.Sockets.FirstOrDefault(item => item.Socket == "weapon");
            controls.Children.Add(Button("model-visual-weapon", Text("model.visual.weapon", "Weapon attachment"), editor.SelectSocket, value: socket is null ? "—" : editor.Nodes.FirstOrDefault(option => option.Key == socket.VisualKey)?.Name ?? socket.VisualKey));
            if (editor.EditingSocket)
            {
                if (socket is not null)
                {
                    AddOffsetControls(controls, new(socket.OffsetX, socket.OffsetY, socket.OffsetZ), editor.ShiftSocket);
                }
                controls.Children.Add(Button("model-visual-clear-socket", Text("model.visual.unbind", "Clear joint binding"), () => editor.SetWeaponSocket(null)));
                foreach (ModelVisualOption option in editor.Nodes)
                {
                    controls.Children.Add(Button("model-visual-socket-" + option.Key, option.Name, () => editor.SetWeaponSocket(option.Key)));
                }
                return;
            }
        }
        if (editor.Selected is int selected)
        {
            controls.Children.Add(Button("model-visual-back", Text("common.back", "Back"), () => editor.Select(null)));
            if (editor.EditingActions)
            {
                controls.Children.Add(Label(editor.ActionLabel(selected), 17));
                controls.Children.Add(Button("model-visual-native", Text("model.visual.transfer", "Use native motion"), () => editor.SetSlot(selected, true, null)));
                controls.Children.Add(Button("model-visual-still", Text("model.visual.rest", "Rest pose"), () => editor.SetSlot(selected, false, null)));
            }
            else
            {
                controls.Children.Add(Label(editor.Native.Bones[editor.NativeJoints[selected]].Name, 17));
                controls.Children.Add(Button("model-visual-remove", Text("model.visual.unbind", "Clear joint binding"), () => editor.SetJoint(selected, null)));
            }
            IReadOnlyList<ModelVisualOption> options = editor.EditingActions ? editor.Clips : editor.Nodes;
            foreach (ModelVisualOption option in options)
            {
                controls.Children.Add(Button("model-visual-choice-" + option.Key, option.Name, () =>
                {
                    if (editor.EditingActions)
                    {
                        editor.SetSlot(selected, false, option.Key);
                    }
                    else
                    {
                        editor.SetJoint(selected, option.Key);
                    }
                }));
            }
            return;
        }

        controls.Children.Add(Button("model-visual-default", Text("model.visual.unbound-rest", "Rest pose for unmapped actions"), editor.ToggleRest, enabled: editor.Mapping.Joints.Count == 0, value: editor.Mapping.Static ? "✓" : "□"));
        UiGrid sizing = Grid([1, 2, 1]);
        sizing.Children.Add(Button("model-visual-shrink", "−", () => editor.Resize(1 / 1.25f)));
        UiElement scale = Label(controller.FormatSystemText("model.visual.scale", "Scale {0:G4}", editor.Mapping.Scale), 16);
        scale.GridColumn = 1;
        sizing.Children.Add(scale);
        sizing.Children.Add(Button("model-visual-grow", "+", () => editor.Resize(1.25f), column: 2));
        controls.Children.Add(sizing);
        controls.Children.Add(Button("model-visual-placement", Text("model.visual.placement", "Alignment"), editor.ToggleAlignment));
        if (editor.ShowAlignment)
        {
            AddOffsetControls(controls, new(editor.Mapping.OffsetX, editor.Mapping.OffsetY, editor.Mapping.OffsetZ), editor.Move);
            UiGrid turns = Grid([1, 1, 1]);
            for (int i = 0; i < 3; i++)
            {
                int axis = i;
                turns.Children.Add(Button("model-visual-turn-" + i, "XYZ"[i] + " +90°", () => editor.Turn(axis), column: i));
            }
            controls.Children.Add(turns);
        }
        if (editor.EditingActions)
        {
            for (int i = 0; i < editor.ActionSource.Animations.Count; i++)
            {
                int slot = i;
                ModelVisualSlotMap? map = editor.Mapping.Slots.FirstOrDefault(item => item.NativeSlot == slot && item.Bank == editor.Bank);
                string value = map?.ClipKey is string clip ? editor.Clips.FirstOrDefault(item => item.Key == clip)?.Name ?? clip
                    : map is not null || editor.Mapping.Static ? Text("model.visual.rest", "Rest pose") : Text("model.visual.transfer", "Use native motion");
                controls.Children.Add(Button("model-visual-slot-" + slot, editor.ActionLabel(slot), () =>
                {
                    if (controller.FieldActionCount > slot && controller.FieldActionSlot != slot)
                    {
                        controller.StepFieldAction(slot - controller.FieldActionSlot);
                    }
                    editor.Select(slot);
                }, value: value));
            }
        }
        else
        {
            foreach ((int bone, int node) in editor.NativeJoints.Index())
            {
                EditableBone source = editor.Native.Bones[node];
                ModelVisualJointMap? map = editor.Mapping.Joints.FirstOrDefault(item => item.NativeBone == bone);
                string value = map is null ? "—" : editor.Nodes.FirstOrDefault(item => item.Key == map.VisualKey)?.Name ?? map.VisualKey;
                controls.Children.Add(Button("model-visual-bone-" + bone, source.SemanticId ?? source.Name, () => editor.Select(bone), value: value));
            }
        }
    }
}
