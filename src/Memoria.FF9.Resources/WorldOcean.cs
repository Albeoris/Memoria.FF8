using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;
using Memoria.FF9.Formats;
using static System.Reflection.Metadata.ILOpCode;

namespace Memoria.FF9.Resources;

internal sealed partial class WorldLiteralReader
{
    /// <summary>The synchronous and streaming loaders share the open-ocean prefab chosen during initialization.</summary>
    internal string OceanPrefab()
    {
        code = Method(Type("WMWorld"), "LoadBlocks");
        int target = Token(Type("WMWorld"), "SeaBlockPrefab");
        cursor = 0;
        Find(Stfld, target);
        int end = cursor;
        for (cursor = 0; cursor < end - 5; cursor++)
        {
            if (!Next(Ldstr) || code[cursor + 4] != 0x70)
            {
                continue;
            }

            cursor++;
            string template = metadata.GetUserString(MetadataTokens.UserStringHandle(Word() & 0x00ffffff));
            if (template != "Block[{0}][{1}]f")
            {
                continue;
            }

            int column = BoxedInteger();
            int row = BoxedInteger();
            Expect(Call);
            Word();
            Expect(Stloc_0);
            Expect(Ldstr);
            if (metadata.GetUserString(MetadataTokens.UserStringHandle(Word() & 0x00ffffff)) != "WorldMap/Prefabs/WorldDisc{0}/r{1}/{2}")
            {
                throw Invalid();
            }
            int disc = BoxedInteger();
            int folder = BoxedInteger();
            if ((uint)column >= WorldGrid.Columns || (uint)row >= WorldGrid.Rows || folder != row || disc is not (1 or 4))
            {
                throw Invalid();
            }
            return $"prefabs/worlddisc{disc}/r{folder}/block[{column}][{row}]f.prefab";
        }
        throw Invalid();

        int BoxedInteger()
        {
            int value = Integer();
            Expect(Box);
            Word();
            return value;
        }
    }
}
