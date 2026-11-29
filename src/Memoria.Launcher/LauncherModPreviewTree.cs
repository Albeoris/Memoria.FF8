using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Media;
using Memoria.FF8.Mods;

namespace Memoria.Launcher;

internal sealed class LauncherModPreviewTree : TreeView
{
    protected override Type StyleKeyOverride => typeof(TreeView);

    public LauncherModPreviewTree()
    {
        AutoScrollToSelectedItem = false;
        ItemTemplate = new FuncTreeDataTemplate<ModPreviewTreeNode>((branch, _) => new TextBlock { Text = CategoryLabel(branch), TextTrimming = TextTrimming.CharacterEllipsis }, branch => branch.Children);
    }

    private static string CategoryLabel(ModPreviewTreeNode branch)
    {
        if (branch.Category is not { } category)
        {
            return branch.Label;
        }

        string name = category.Name switch
        {
            "Battle arenas" => Ui.Get("Mods.PreviewBattleArenas"),
            "Text" => Ui.Get("Mods.PreviewText"),
            "World map" => Ui.Get("Mods.PreviewWorldMap"),
            "Fields" => Ui.Get("Mods.PreviewFields"),
            "Gameplay" => Ui.Get("Mods.PreviewGameplay"),
            "Lighting" => Ui.Get("Mods.PreviewLighting"),
            "Inventory" => Ui.Get("Mods.PreviewInventory"),
            "Models" => Ui.Get("Mods.PreviewModels"),
            "Video" => Ui.Get("Mods.PreviewVideo"),
            "Audio" => Ui.Get("Mods.PreviewAudio"),
            "Textures" => Ui.Get("Mods.PreviewTextures"),
            "Resources" => Ui.Get("Mods.PreviewResources"),
            _ => category.Name
        };
        return Ui.Get("Mods.CategoryCount", name, category.Count);
    }

    public void Load(ModPreviewTree model)
    {
        ItemsSource = model.Branches;
        IReadOnlyList<ModPreviewTreeNode> path = model.InitialPath;
        if (path.Count == 0)
        {
            return;
        }

        ItemsControl parent = this;
        int index = 0;
        LayoutUpdated += RevealInitialFile;

        void RevealInitialFile(object? sender, EventArgs args)
        {
            if (SelectedItem is not null)
            {
                LayoutUpdated -= RevealInitialFile;
                return;
            }
            while (parent.ContainerFromItem(path[index]) is TreeViewItem container)
            {
                if (++index == path.Count)
                {
                    LayoutUpdated -= RevealInitialFile;
                    SelectedItem = path[^1];
                    container.BringIntoView();
                    return;
                }
                parent = container;
                container.IsExpanded = true;
            }
        }
    }
}
