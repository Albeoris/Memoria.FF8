using System.Globalization;
using Memoria.FF8.Assets;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.GameUi;

internal static class NativeTutorialOtherPlan
{
    public static IReadOnlyDictionary<int, NativeTutorialMenuStep> Create(int id, NativeTutorialDefinition definition, NativeCharacterVitals party)
    {
        Dictionary<int, NativeTutorialMenuStep> result = [];
        void Bind(int pc, ushort input, string screen, string? entry = null, NativeTutorialPress press = NativeTutorialPress.Select)
        {
            if (definition.Inputs[pc] != input)
            {
                throw new InvalidDataException($"Original tutorial{id} input changed at{pc}.");
            }
            result.Add(pc, new NativeTutorialMenuStep(screen, entry, press));
        }
        switch (id)
        {
            case 4:
                Bind(73, 0x100D, "gf", "gf-1");
                Bind(75, 0x100D, "gf", "gf-2");
                Bind(77, 0x100F, "gf", "gf-1");
                Bind(79, 0x100F, "gf", "gf-0");
                Bind(88, 0x100D, "gf", "gf-1");
                Bind(90, 0x1006, "gf", "gf-1", NativeTutorialPress.Confirm);
                // The ability list is already focused; retain the original input without confirming a learning target.
                Bind(114, 0x1006, "gf-learn");
                GuardianForceLearning();
                Bind(279, 0x1004, "gf-learn", press: NativeTutorialPress.Cancel);
                Bind(290, 0x1004, "gf");
                Bind(292, 0x1004, "gf", press: NativeTutorialPress.Cancel);
                Bind(294, 0x1004, "main", press: NativeTutorialPress.Cancel);
                break;
            case 5:
                StatusPages([19, 28, 39]);
                Bind(75, 0x100F, "status-limit", "status-renzokuken", NativeTutorialPress.Confirm);
                Bind(91, 0x100D, "status-renzokuken", "finisher-1");
                Bind(107, 0x100E, "status-renzokuken", "finisher-2");
                Bind(116, 0x100D, "status-renzokuken", "finisher-3");
                Bind(130, 0x100C, "status-renzokuken", "finisher-2");
                Bind(132, 0x100F, "status-renzokuken", "finisher-1");
                CloseStatus([146, 148, 150], "status-renzokuken");
                break;
            case 6:
                StatusPages([10, 12, 14]);
                Bind(32, 0x100F, "status-limit", "status-duel", NativeTutorialPress.Confirm);
                CloseStatus([53, 55], "status-duel");
                break;
            case 7:
                StatusPages([17, 19, 21]);
                Bind(46, 0x100E, "status-limit", "status-angelo", NativeTutorialPress.Confirm);
                Bind(69, 0x1006, "status-angelo", "limit-1", NativeTutorialPress.Confirm);
                Bind(85, 0x100C, "status-angelo", "limit-0");
                Bind(87, 0x1006, "status-angelo", "limit-0", NativeTutorialPress.Confirm);
                Bind(96, 0x1004, "status-angelo-warning", "yes");
                Bind(105, 0x1006, "status-angelo-warning", "yes", NativeTutorialPress.Confirm);
                Bind(107, 0x100E, "status-angelo", "limit-1");
                Bind(109, 0x1006, "status-angelo", "limit-1", NativeTutorialPress.Confirm);
                CloseStatus([132, 134], "status-angelo");
                break;
            case 8:
                Bind(3, 0x1004, "switch-party", press: NativeTutorialPress.Cancel);
                Bind(40, 0x1006, "switch", "switch-party", NativeTutorialPress.Confirm);
                Bind(42, 0x100D, "switch-party", "character-3");
                Bind(44, 0x1006, "switch-party", "character-3", NativeTutorialPress.Confirm);
                Bind(53, 0x100F, "switch-party-target", "character-1");
                Bind(55, 0x100E, "switch-party-target", "character-0");
                Bind(57, 0x100E, "switch-party-target", "character-5");
                Bind(59, 0x100C, "switch-party-target", "character-0");
                Bind(61, 0x100C, "switch-party-target", "character-1");
                Bind(63, 0x1006, "switch-party-target", "character-1", NativeTutorialPress.Confirm);
                Bind(100, 0x1004, "switch-party", press: NativeTutorialPress.Cancel);
                Bind(102, 0x100D, "switch", "switch-junction");
                Bind(153, 0x1006, "switch", "switch-junction", NativeTutorialPress.Confirm);
                Bind(155, 0x100D, "switch-junction", "character-1");
                Bind(157, 0x1006, "switch-junction", "character-1", NativeTutorialPress.Confirm);
                Bind(166, 0x100F, "switch-junction-target", "character-3");
                Bind(180, 0x1006, "switch-junction-target", "character-3", NativeTutorialPress.Confirm);
                Bind(182, 0x100C, "switch-junction-confirm", "yes");
                Bind(184, 0x1006, "switch-junction-confirm", "yes", NativeTutorialPress.Confirm);
                Bind(198, 0x1004, "switch-junction", press: NativeTutorialPress.Cancel);
                Bind(200, 0x1004, "switch", press: NativeTutorialPress.Cancel);
                Bind(202, 0x1004, "main", press: NativeTutorialPress.Cancel);
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(id));
        }
        return result;

        void GuardianForceLearning()
        {
            // 4ACB70 supplies an ascending native list. 4D2A00 wraps within a column and clamps a copied row.
            const int columnSize = 11;
            NativeGuardianForceAbility[] abilities = party.GuardianForceAbilities(1).OrderBy(ability => ability.Ability).Take(2 * columnSize).ToArray();
            if (abilities.Length == 0)
            {
                throw new InvalidDataException("The GF learning tutorial requires at least one available Shiva ability.");
            }
            int column = 0;
            int row = 0;
            (int Pc, ushort Word)[] inputs = [(123, 0x100E), (125, 0x100E), (127, 0x100E), (129, 0x100E), (131, 0x100E), (133, 0x100D), (135, 0x100C), (137, 0x100C), (139, 0x100C), (141, 0x100D), (143, 0x100F), (152, 0x100E), (202, 0x100E), (204, 0x100E)];
            foreach ((int position, ushort word) in inputs)
            {
                int rowCount = Math.Min(columnSize, abilities.Length - column * columnSize);
                switch (word)
                {
                    case 0x100C:
                        row = (row + rowCount - 1) % rowCount;
                        break;
                    case 0x100D when column == 0 && abilities.Length > columnSize:
                        column = 1;
                        row = Math.Min(row, abilities.Length - columnSize - 1);
                        break;
                    case 0x100E:
                        row = (row + 1) % rowCount;
                        break;
                    case 0x100F:
                        column = 0;
                        break;
                }
                Bind(position, word, "gf-learn", Current().Ability.ToString(CultureInfo.InvariantCulture));
            }
            NativeGuardianForceAbility selected = Current();
            Bind(213, 0x1006, "gf-learn", selected.Learned ? null : selected.Ability.ToString(CultureInfo.InvariantCulture), NativeTutorialPress.Confirm);

            NativeGuardianForceAbility Current() => abilities[column * columnSize + row];
        }

        void StatusPages(int[] positions)
        {
            Bind(positions[0], 0x1006, "status", "status-stats", NativeTutorialPress.Confirm);
            Bind(positions[1], 0x1006, "status-stats", press: NativeTutorialPress.Cancel);
            Bind(positions[2], 0x1006, "status", "status-limit", NativeTutorialPress.Confirm);
        }
        void CloseStatus(int[] positions, string limitScreen)
        {
            Bind(positions[0], 0x1004, limitScreen, press: NativeTutorialPress.Cancel);
            Bind(positions[1], 0x1004, "status-limit", press: NativeTutorialPress.Cancel);
            if (positions.Length == 3)
            {
                Bind(positions[2], 0x1004, "status", press: NativeTutorialPress.Cancel);
            }
        }
    }
}
