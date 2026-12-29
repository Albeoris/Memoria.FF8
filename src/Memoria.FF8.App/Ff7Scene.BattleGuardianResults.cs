using System.Globalization;
using Memoria.FF7.Runtime;
using Memoria.FF8.GameUi;
using Memoria.FF8.Ui;

namespace Memoria.FF8;

internal readonly record struct Ff7BattleResultRow(string Label, string Value = "", Ff7CharacterDisplayIdentity? Character = null, bool Highlight = false);

internal sealed class Ff7BattleResultPages(Ff7BattleReward reward, Ff7BattleResultRow[] partyRows, CrossoverGuestBattleRewardPreview? guestRewards)
{
    private readonly BattleResultPager partyPager = new(6);
    private readonly BattleResultPager guardianPager = new(8);

    internal Ff7BattleReward Reward => reward;
    internal IEnumerable<Ff7BattleResultRow> PartyRows => partyPager.Rows(partyRows);
    internal ushort GuardianAbilityPoints => guestRewards?.GuardianAbilityPoints ?? 0;
    internal IEnumerable<Ff7GuardianResultRow> GuardianRows => guardianPager.Rows(guestRewards?.Guardians ?? []);
    internal bool ShowingGuardians { get; private set; }

    internal bool MoveNext()
    {
        if (ShowingGuardians)
        {
            return guardianPager.MoveNext(guestRewards!.Guardians.Length);
        }
        if (partyPager.MoveNext(partyRows.Length))
        {
            return true;
        }
        ShowingGuardians = guestRewards?.HasGuardianPage == true;
        return ShowingGuardians;
    }

    internal void MoveBack()
    {
        if (ShowingGuardians)
        {
            ShowingGuardians = guardianPager.MoveBack();
        }
        else
        {
            partyPager.MoveBack();
        }
    }
}

internal sealed partial class Ff7Scene
{
    internal static void DrawGuardianResults(IUiCanvas canvas, UiTheme theme, BattleHudLayout layout, float textScale, ushort abilityPoints, IEnumerable<Ff7GuardianResultRow> guardians, Func<int, string> abilityName, Func<string, string, string>? localize = null)
    {
        float fontSize = 20 * layout.Scale * textScale;
        theme.Panel(canvas, layout.ResultRect(16, 8, 352, 26));
        DrawLabel(Text("guardian-forces", "Guardian Forces"), 26, 17, 146, theme.Foreground);
        DrawLabel(Format("guardian-ap-received", "Received {0} AP!", abilityPoints), 180, 17, 178, theme.Foreground, UiAlignment.End);

        Ff7GuardianResultRow[] rows = guardians.ToArray();
        if (rows.Length == 0)
        {
            return;
        }
        theme.Panel(canvas, layout.ResultRect(16, 38, 352, rows.Length * 17 + 6));
        UiColor highlight = new(255, 224, 128);
        for (int index = 0; index < rows.Length; index++)
        {
            Ff7GuardianResultRow guardian = rows[index];
            int y = 42 + index * 17;
            canvas.Image(new(UiImageKind.GuardianForcePortrait, guardian.Portrait), layout.ResultRect(24, y, 13, 13));
            DrawLabel(guardian.Name, 43, y + 1, 106, theme.Foreground);
            string level = Format("level", "Lv. {0}", guardian.Level);
            DrawLabel(guardian.LeveledUp ? "↑ " + level : level, 154, y + 1, 48, guardian.LeveledUp ? highlight : theme.Foreground);
            if (guardian.LearnedAbilities.Length > 0)
            {
                string abilities = string.Join(", ", guardian.LearnedAbilities.Select(abilityName));
                DrawLabel(Format("guardian-learned", "Learned {0}", abilities), 208, y + 1, guardian.AbilityPoints.HasValue ? 100 : 150, highlight);
            }
            if (guardian.AbilityPoints is ushort points)
            {
                DrawLabel(Format("guardian-ap", "{0} AP", points), 314, y + 1, 44, theme.Foreground, UiAlignment.End);
            }
        }

        string Text(string key, string fallback) => localize?.Invoke("battle.results." + key, fallback) ?? fallback;

        string Format(string key, string fallback, object value) => string.Format(CultureInfo.CurrentCulture, Text(key, fallback), value);

        void DrawLabel(string label, float x, float y, float width, UiColor color, UiAlignment alignment = UiAlignment.Start)
        {
            UiRect bounds = layout.ResultRect(x, y, width, 12);
            float measured = canvas.MeasureText(label, fontSize, float.PositiveInfinity).Width;
            canvas.AlignedText(label, fontSize * Math.Min(1, bounds.Width / Math.Max(1, measured)), bounds, color, alignment);
        }
    }
}
