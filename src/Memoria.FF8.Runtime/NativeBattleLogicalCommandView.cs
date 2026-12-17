namespace Memoria.FF8.Runtime;

/// <summary>Drawing data from one immutable command backing, resolved at the point of consumption.</summary>
public ref struct NativeBattleLogicalCommandView
{
    private ReadOnlySpan<int> vertexPayload;
    private bool hasVertexPayload;

    internal void Read(NativeBattleLogicalCommand command)
    {
        Packet = command.Packet;
        WordOffset = command.WordOffset;
        Opcode = command.Opcode;
        Flags20 = command.Flags20;
        ModuleDraw = command.ModuleDraw;
        OrderingBucket = command.OrderingBucket;
        TextureSourceOwner = command.TextureSourceOwner;
        PresentationActorId = command.PresentationActorId;
        ModelTextureOwner = command.ModelTextureOwner;
        ScreenCoverage = command.ScreenCoverage;
        SceneCapture = command.SceneCapture;
        Pilot = command.Pilot;
        WordSpan = command.WordSpan;

        NativeBattleImmutableSlice<int> depths = command.VertexPayloadSlice;
        hasVertexPayload = !depths.IsDefault;
        vertexPayload = depths.AsSpan();
        HasProjectedCoordinates = command.HasProjectedCoordinates;
        ProjectedCoordinateSpan = command.ProjectedCoordinateSpan;
    }

    internal void Read(NativeBattlePlacedModelPrimitives placement, int index, int bucket)
    {
        ref readonly NativeBattleModelPrimitiveRow row = ref placement.Batch.ReadRow(index);
        NativeBattleModelRowOwner owner = placement.Batch.ReadOwner(in row);
        ref readonly NativeBattleModelEmission emission = ref placement.Batch.ReadRawEmission(owner.Emission);
        Packet = placement.ReadPacket(index);
        WordOffset = 1;
        WordSpan = placement.Batch.ReadWords(in row).AsSpan()[1..];
        Opcode = (byte)(WordSpan[0] >> 24);
        Flags20 = row.VertexPayload4.IsEmpty ? (ushort)1 : (ushort)0;
        ModuleDraw = placement.ModuleDraw;
        OrderingBucket = bucket;
        TextureSourceOwner = placement.TextureSourceOwner;
        PresentationActorId = emission.PresentationActorId;
        ModelTextureOwner = emission.ModelTextureOwner;
        ScreenCoverage = null;
        SceneCapture = emission.SceneCapture;
        Pilot = placement.Batch.ReadRawPilot(in owner, in emission);

        hasVertexPayload = true;
        vertexPayload = placement.Batch.ReadVertexPayload4(in row).AsSpan();
        NativeBattleImmutableSlice<BattleSceneScreenPoint>? coordinates = placement.Batch.ReadProjectedCoordinates(in row);
        HasProjectedCoordinates = coordinates.HasValue;
        ProjectedCoordinateSpan = coordinates.GetValueOrDefault().AsSpan();
    }

    public NativeBattlePrimitiveReference Packet { readonly get; private set; }
    public int WordOffset { readonly get; private set; }
    public byte Opcode { readonly get; private set; }
    public ushort Flags20 { readonly get; private set; }
    public int? ModuleDraw { readonly get; private set; }
    public int? OrderingBucket { readonly get; private set; }
    public string? TextureSourceOwner { readonly get; private set; }
    public string? PresentationActorId { readonly get; private set; }
    public NativeBattleModelTextureOwner? ModelTextureOwner { readonly get; private set; }
    public NativeBattleScreenCoverage? ScreenCoverage { readonly get; private set; }
    public NativeBattleSceneCapture? SceneCapture { readonly get; private set; }
    public NativeBattlePilotGeometryReference Pilot { readonly get; private set; }
    public ReadOnlySpan<uint> WordSpan { readonly get; private set; }
    public readonly ReadOnlySpan<int> VertexPayloadSpan => hasVertexPayload ? vertexPayload : throw new InvalidDataException("Native command has no original proxy depth fields.");
    public ReadOnlySpan<BattleSceneScreenPoint> ProjectedCoordinateSpan { readonly get; private set; }
    public bool HasProjectedCoordinates { readonly get; private set; }
}
