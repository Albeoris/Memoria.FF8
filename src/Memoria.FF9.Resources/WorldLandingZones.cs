using System.Numerics;
using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;
using static System.Reflection.Metadata.ILOpCode;

namespace Memoria.FF9.Resources;

public readonly record struct WorldLandingZone(Vector3 Center, float Radius);

internal sealed partial class WorldLiteralReader
{
    internal WorldLandingZone[] LandingZones()
    {
        List<WorldLandingZone> result = [];
        foreach (string method in new[] { "checkGettingOffPosSpecially", "w_movementGetGetoff" })
        {
            code = Method(world, method);
            // Each restricted area compares the flattened player position with a literal center and radius.
            for (cursor = 0; cursor < code.Length - 38; cursor++)
            {
                if (!Next(Ldc_r4) || code[cursor + 5] != (byte)Ldc_r4 || code[cursor + 10] != (byte)Ldc_r4 || code[cursor + 15] != (byte)Call)
                {
                    continue;
                }
                Vector3 center = new(Float(), Float(), Float());
                Take(5);
                SkipLocal();
                SkipLocal();
                Expect(Call);
                EntityHandle methodRef = MetadataTokens.EntityHandle(Word());
                if (methodRef.Kind != HandleKind.MemberReference || !metadata.StringComparer.Equals(metadata.GetMemberReference((MemberReferenceHandle)methodRef).Name, "Distance"))
                {
                    throw Invalid();
                }
                SkipLocal();
                SkipLocal();
                float radius = Float();
                Expect(Bge_un);
                if (radius <= 0)
                {
                    throw Invalid();
                }
                WorldLandingZone zone = new(center, radius);
                if (!result.Contains(zone))
                {
                    result.Add(zone);
                }
            }
        }
        return result.Count == 3 ? result.ToArray() : throw Invalid();

        void SkipLocal()
        {
            ILOpCode op = (ILOpCode)Take(1)[0];
            if (op is Ldloc_s or Stloc_s)
            {
                Take(1);
            }
            else if (op is < Ldloc_0 or > Stloc_3)
            {
                throw Invalid();
            }
        }
    }
}
