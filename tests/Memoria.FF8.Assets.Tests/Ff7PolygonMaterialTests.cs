using System.Buffers.Binary;
using Memoria.FF7.Formats;

namespace Memoria.FF8.Assets.Tests;

public sealed class Ff7PolygonMaterialTests
{
    [Fact]
    public void Raw_model_keeps_the_decoded_group_record_and_model_clones_follow_their_collection()
    {
        byte[] source = new byte[128 + 100 + 56];
        BinaryPrimitives.WriteInt32LittleEndian(source.AsSpan(48), 1);
        BinaryPrimitives.WriteInt32LittleEndian(source.AsSpan(52), 1);
        BinaryPrimitives.WriteUInt32LittleEndian(source.AsSpan(128 + 8), 0x400);
        BinaryPrimitives.WriteUInt32LittleEndian(source.AsSpan(128 + 92), 0xA1);
        PcPolygonModel model = PcPolygonModel.Read(source);
        PcRenderState state = model.GetRenderState(0);
        Assert.Equal(0x400u, state.Options);
        Assert.Equal(0xA1u, state.VertexAlpha);
        Assert.Equal(source, model.Raw.ToArray());
        Assert.Equal(source.AsSpan(128, 100).ToArray(), state.Raw.ToArray());
        Assert.Equal(model.RenderStates[0], state.Raw);
        Assert.Same(state, (model with { }).GetRenderState(0));
        Assert.Equal(model, model with { });

        byte[] next = state.Raw.ToArray();
        BinaryPrimitives.WriteUInt32LittleEndian(next.AsSpan(92), 0xBB);
        PcPolygonModel replacement = model with { RenderStates = [next] };
        PcRenderState replacementState = replacement.GetRenderState(0);
        Assert.NotSame(state, replacementState);
        Assert.Equal(0xBBu, replacementState.VertexAlpha);
        BinaryPrimitives.WriteUInt32LittleEndian(next.AsSpan(92), 0xCC);
        Assert.Equal(0xCCu, replacement.GetRenderState(0).VertexAlpha);
        Assert.Equal(0xBBu, BinaryPrimitives.ReadUInt32LittleEndian(replacementState.Raw.Span[92..]));
        Assert.Equal(0xA1u, model.GetRenderState(0).VertexAlpha);

        PcPolygonModel malformed = model with { RenderStates = [next, new byte[99]] };
        Assert.Equal(0xCCu, malformed.GetRenderState(0).VertexAlpha);
        Assert.Equal("FF7 P render state requires exactly 100 bytes.", Assert.Throws<InvalidDataException>(() => malformed.GetRenderState(1)).Message);
    }
}
