using Memoria.FF7.Formats;

namespace Memoria.FF7.Resources;

public sealed record Ff7FieldEyeResources(int Role, int HeadPart, int FirstGroup, PcTexture? ClosedLeft, PcTexture? ClosedRight)
{
    public static PcRenderState AlternateMaterial { get; } = new(0x2820E, 0x20002, 1, uint.MaxValue, 2, 1, 0, 4, 0, 255, ReadOnlyMemory<byte>.Empty);

    internal Ff7FieldExpressionTextures? Expressions { get; init; }

    public static Ff7FieldEyeResources Load(LgpArchive characters, PcFieldModelDescriptor descriptor, HrcHierarchy hierarchy, IReadOnlyList<Ff7BoneGeometry> geometry, Ff7PcFieldPresentationData native, bool advancedBlinking = false)
    {
        int head = hierarchy.Bones.FirstOrDefault(bone => bone.Name.Equals("head", StringComparison.OrdinalIgnoreCase))?.Index ?? -1;
        int partIndex = Enumerable.Range(0, geometry.Count).FirstOrDefault(index => geometry[index].BoneIndex == head, -1);
        int firstGroup = partIndex < 0 ? -1 : Enumerable.Range(0, geometry[partIndex].Polygon.Groups.Count).FirstOrDefault(index => geometry[partIndex].Polygon.Groups[index].TexturesUsed != 0, -1);
        string model = Path.GetFileNameWithoutExtension(descriptor.Hrc);
        int role = native.Role(descriptor.Hrc);
        if (advancedBlinking)
        {
            role = Ff7FieldExpressionTextures.Role(model, role);
        }
        Ff7NativeEyeProfile profile = native.Eyes(role);
        // A single textured eye consumes the first slot even if the native table declares only the right eye.
        if (advancedBlinking && firstGroup >= 0 && geometry[partIndex].Polygon.Groups.Count == firstGroup + 1 && string.IsNullOrEmpty(profile.ClosedLeft))
        {
            profile = profile with { ClosedLeft = profile.ClosedRight };
        }
        PcTexture? Texture(string? name)
        {
            if (!profile.Enabled || name is null)
            {
                return null;
            }
            string resource = Path.ChangeExtension(name, ".tex");
            IReadOnlyList<LgpEntry> entries = characters.Find(resource);
            if (entries.Count > 1)
            {
                throw new InvalidDataException("A native alternate-eye resource has ambiguous archive ownership.");
            }
            return entries.Count == 0 ? null : characters.ReadTexture(entries[0]);
        }
        return new(role, partIndex, firstGroup, Texture(profile.ClosedLeft), Texture(profile.ClosedRight))
        {
            Expressions = advancedBlinking && partIndex >= 0 ? new(characters, model, role, profile) : null
        };
    }

    public PcTexture? Alternate(int part, int group, byte left, byte right, Ff7FieldExpression expression = default)
    {
        if (part != HeadPart || FirstGroup < 0)
        {
            return null;
        }
        if (Expressions is not null)
        {
            // FFNx uses the fourth head material for the independently addressable mouth.
            if (group == 3 && Expressions.Mouth(expression.Mouth) is { } mouth)
            {
                return mouth;
            }
            if (group == FirstGroup || group == FirstGroup + 1)
            {
                var eyes = Expressions.Eyes(left, right, expression, ClosedLeft, ClosedRight);
                return group == FirstGroup ? eyes.Left : eyes.Right;
            }
            return null;
        }
        if (left is not (1 or 2))
        {
            return null;
        }
        // Missing left replacement returns from the native setter before it visits the second group.
        if (left == 2 && ClosedLeft is null)
        {
            return null;
        }
        if (group == FirstGroup)
        {
            return left == 2 ? ClosedLeft : null;
        }
        return group == FirstGroup + 1 && right == 2 ? ClosedRight : null;
    }
}
