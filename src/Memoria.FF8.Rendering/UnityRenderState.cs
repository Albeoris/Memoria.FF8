using Memoria.Unity.Formats;

namespace Memoria.FF8.Rendering;

/// <summary>Maps the installed ShaderLab fixed-function pass to the shared triangle pipeline.</summary>
internal readonly record struct UnityRenderState(int Queue, TriangleMaterial Material, bool Cull)
{
    public static UnityRenderState From(UnityShaderPass pass, bool reciprocalDepth = true)
    {
        TriangleBlend blend = (pass.BlendOperation, pass.Blend) switch
        {
            ("Add", "Off" or "One Zero") => TriangleBlend.Replace,
            ("Add", "SrcAlpha OneMinusSrcAlpha") => TriangleBlend.Alpha,
            ("Add", "One OneMinusSrcAlpha") => TriangleBlend.PremultipliedAlpha,
            ("Add", "One SrcAlpha") => TriangleBlend.OneSourceAlpha,
            ("Add", "One One") => TriangleBlend.Add,
            ("Add", "SrcAlpha One") => TriangleBlend.AlphaAdd,
            ("Add", "One OneMinusSrcColor") => TriangleBlend.Screen,
            ("RevSub", "One One") => TriangleBlend.Subtract,
            _ => throw new NotSupportedException($"Unsupported ShaderLab blend {pass.BlendOperation} {pass.Blend}.")
        };

        // Perspective scenes store reciprocal Z. Ordered field layers store increasing distances.
        TriangleDepthComparison depth = pass.DepthTest switch
        {
            "Always" or "False" or "Off" => TriangleDepthComparison.Always,
            "LEqual" => reciprocalDepth ? TriangleDepthComparison.GreaterEqual : TriangleDepthComparison.LessEqual,
            "Less" => reciprocalDepth ? TriangleDepthComparison.Greater : TriangleDepthComparison.Less,
            "GEqual" => reciprocalDepth ? TriangleDepthComparison.LessEqual : TriangleDepthComparison.GreaterEqual,
            "Greater" => reciprocalDepth ? TriangleDepthComparison.Less : TriangleDepthComparison.Greater,
            "Equal" => TriangleDepthComparison.Equal,
            _ => throw new NotSupportedException($"Unsupported ShaderLab depth test {pass.DepthTest}.")
        };
        bool write = pass.DepthWrite switch
        {
            "On" => true,
            "Off" => false,
            _ => throw new NotSupportedException($"Unresolved ShaderLab depth write {pass.DepthWrite}.")
        };
        bool cull = pass.Cull switch
        {
            "Back" => true,
            "Off" => false,
            _ => throw new NotSupportedException($"Unsupported ShaderLab cull mode {pass.Cull}.")
        };
        if (pass.ColorMask is not ("RGB" or "RGBA"))
        {
            throw new NotSupportedException($"Unsupported ShaderLab color mask {pass.ColorMask}.");
        }
        TriangleMaterial material = new(null, blend, depth, write, 0.5f, TriangleSampler.LinearWrap);
        return new UnityRenderState(pass.QueueIndex, material, cull);
    }
}
