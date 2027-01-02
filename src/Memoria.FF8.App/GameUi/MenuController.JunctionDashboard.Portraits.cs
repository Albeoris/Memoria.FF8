using Memoria.FF8.Ui;

namespace Memoria.FF8.GameUi;

public sealed partial class MenuController
{
    private string JunctionGfFocusId => Data.GuardianForces.FirstOrDefault(force => force.CanJunction(Character?.Id)) is { } force ? "gf-portrait-" + force.Id : "slot-HP";

    private MenuCharacter? JunctionAdjacentCharacter(int direction)
    {
        List<MenuCharacter> choices = Data.Characters.ToList();
        if (Character is { } selected && choices.All(character => character.Id != selected.Id))
        {
            choices.Add(selected);
        }
        int current = choices.FindIndex(character => character.Id == Character?.Id);
        int next = current + direction;
        return current >= 0 && next >= 0 && next < choices.Count ? choices[next] : null;
    }

    private string JunctionControlLabel(UiButton button)
    {
        if (button.Id?.StartsWith("gf-portrait-", StringComparison.Ordinal) == true)
        {
            return Data.GuardianForces.FirstOrDefault(force => "gf-portrait-" + force.Id == button.Id)?.Name ?? "";
        }
        return button.Text.Length > 0 ? button.Text : button.Children.OfType<UiLabel>().FirstOrDefault()?.Text ?? "";
    }

    private sealed class JunctionGuardianPortraitRow : UiElement
    {
        public override void Arrange(UiRect bounds)
        {
            base.Arrange(bounds);
            int count = Children.Count;
            if (count == 0)
            {
                return;
            }
            const float gap = 3;
            int rows = count > 16 && bounds.Height >= 110 ? 2 : 1;
            int columns = (count + rows - 1) / rows;
            float rowHeight = (bounds.Height - gap * (rows - 1)) / rows;
            float ownerHeight = Math.Min(20, rowHeight);
            float size = Math.Max(0, Math.Min(rowHeight - ownerHeight, (bounds.Width - gap * (columns - 1)) / columns));
            for (int index = 0; index < count; index++)
            {
                Children[index].Arrange(new UiRect(bounds.X + index % columns * (size + gap), bounds.Y + index / columns * (rowHeight + gap), size, ownerHeight + size));
            }
        }
    }
}
