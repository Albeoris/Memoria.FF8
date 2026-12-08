using Memoria.FF8.Ui;

namespace Memoria.FF8.GameUi;

public sealed partial class MenuController
{
    private static readonly string[] ElementalDefenseNames = ["Fire", "Ice", "Thunder", "Earth", "Poison", "Wind", "Water", "Holy"];

    private string ElementalDefenseTitle() => J("elemental-defense", "Elemental defense");

    private string ElementalDefensePercentage(int value) => value > 100
        ? FormatSystemText("junction.elemental-defense.absorb", "Absorb {0}%", Number(value - 100))
        : Number(value) + "%";

    private UiElement ElementalDefenseReadout(UiElement value, bool absorbs)
    {
        if (!absorbs)
        {
            return value;
        }
        UiGrid row = Grid([1], [], 2);
        row.ColumnDefinitions.Add(UiGridLength.Pixel(15 * TextScale));
        row.ColumnDefinitions.Add(UiGridLength.Auto);
        Place(row, new UiImage { Id = "elemental-defense-absorb", Source = new UiImageSource(UiImageKind.Icon, 0xAF) }, 0, 0);
        Place(row, value, 0, 1);
        return row;
    }

    private UiElement? BuildGuardianForceElementalDefense(MenuGuardianForce? guardian, bool compact = false)
    {
        if (guardian is null || guardian.ElementalDefense.IsDefault)
        {
            return null;
        }
        UiGrid body = Grid(compact ? [1, 1] : [1, 1, 1, 1], compact ? [1, 1, 1, 1] : [1, 1], 3);
        body.Id = "gf-elemental-defense";
        int rows = body.RowDefinitions.Count;
        for (int element = 0; element < guardian.ElementalDefense.Length; element++)
        {
            short percentage = guardian.ElementalDefense[element];
            UiGrid readout = Grid([1], [1, 0.8f], 3);
            string name = J("element-" + element, ElementalDefenseNames[element]);
            Place(readout, JunctionEffectLabel(true, element, name, 15), 0);
            UiLabel value = JunctionLabel(Number(percentage) + "%", 15);
            value.Id = $"gf-elemental-defense-{element}";
            value.Color = percentage < 0 ? JunctionDecreaseColor : null;
            Place(readout, value, 0, 1);
            Place(body, readout, element % rows, element / rows);
        }
        return body;
    }
}
