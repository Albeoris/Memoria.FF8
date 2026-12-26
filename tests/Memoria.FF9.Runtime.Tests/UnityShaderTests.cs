using Memoria.Unity.Formats;

namespace Memoria.FF9.Runtime.Tests;

public static partial class UnityTests
{
    private static void TestShaderLayouts()
    {
        const string script = """
            Shader "Tests/Surface" {
            Properties {
                [HideInInspector] _Src ("Source, factor", Float) = 5
                _Depth ("Write depth", Float) = 0
            }
            SubShader {
                LOD 100
                Tags { "Queue"="Transparent+1" "PreviewType"="Sphere" }
                Cull Front
                Pass {
                    Name "BASE"
                    Tags { "LightMode"="Vertex" }
                    Stencil {
                        Ref 2
                        Pass Replace
                    }
                    ZWrite [_Depth]
                    Blend [_Src] [_Dest]
                    GpuProgramID 7
                    Program "vp" {
                        SubProgram "d3d9 " {
                            Keywords { "FOO" "BAR" }
                            Bind "vertex" Vertex
                            "opaque {
                            Cull Back
                            }"
                        }
                    }
                }
                Pass {
                    ColorMask RGB
                }
            }
            Fallback "Tests/Alternative"
            }
            """;
        UnityShader shader = new("", script, "", [], true);
        UnityShaderLayout layout = UnityShaderLayout.Read(shader);
        UnitySubShader sub = layout.SubShaders.Single();
        Require(layout.Fallback == "Tests/Alternative" && layout.Properties["_Src"].Attributes.Single() == "HideInInspector" && layout.Properties["_Src"].DisplayName == "Source, factor", "shader declaration and property attributes");
        Require(sub.Lod == 100 && sub.Passes.Count == 2 && sub.Passes[0].ProgramId == 7 && sub.Passes[0].Name == "BASE", "shader pass list");
        UnityShaderPassLayout first = sub.Passes[0];
        Require(first.Stencil["Pass"] == "Replace" && first.Tags["LIGHTMODE"] == "Vertex" && first.State == UnityShaderPass.Read(shader), "separate shader and stencil passes");
        Require(first.State.QueueIndex == 3001 && first.State.Cull == "Front" && first.State.DepthWrite == "[_Depth]" && first.State.Blend == "[_Src] [_Dest]", "inherited, symbolic and post-stencil state");
        Require(sub.Passes[1].State is { Cull: "Front", Blend: "Off", DepthWrite: "On", ColorMask: "RGB" } && sub.Passes[1].Stencil.Count == 0, "pass-local render state");
        UnityShaderProgram program = first.Programs.Single();
        Require(program is { Backend: "d3d9", Stage: "vp" } && program.Keywords.SequenceEqual(["FOO", "BAR"]) && program.Bindings.Single().Kind == "Bind" && program.Body.Span.Contains("Cull Back", StringComparison.Ordinal), "opaque program text and structured binding");

        Dictionary<string, float> values = new() { ["_Dest"] = 10, ["_Depth"] = 1 };
        UnityMaterial material = new("Surface", default, "", 0, 2145, new Dictionary<string, string>(), new Dictionary<string, UnityTextureBinding>(), values, new Dictionary<string, System.Numerics.Vector4>());
        UnityShaderPass bound = first.State.Resolve(material, layout.Properties);
        Require(bound is { QueueIndex: 2145, DepthWrite: "On", Blend: "SrcAlpha OneMinusSrcAlpha" }, "material queue and render state overrides");
        values["_Depth"] = -1;
        Expect<NotSupportedException>(() => first.State.Resolve(material, layout.Properties));
        Expect<InvalidDataException>(() => UnityShaderLayout.Read(shader with { Script = script[..script.IndexOf("Cull Back", StringComparison.Ordinal)] }));
        Expect<InvalidDataException>(() => UnityShaderLayout.Read(shader with { Script = script + "unexpected" }));
        Expect<InvalidDataException>(() => UnityShaderLayout.Read(shader with { Script = script.Replace("_Depth (", "_Src (", StringComparison.Ordinal) }));
    }

    private static void CheckShader(UnityAssetSet set, UnityArchive file, UnityObject asset, UnityShader shader)
    {
        UnityShaderLayout layout = UnityShaderLayout.Read(shader);
        if (layout.SubShaders.Count == 0)
        {
            Require(layout.Name == "UI/Default Font" && layout.Fallback == "UI/Default", "installed font shader links to the UI pass");
            UnityShaderPass fallback = UnityShaderLayout.FirstPass(set, file, asset);
            Require(fallback is { QueueIndex: 3000, Blend: "SrcAlpha OneMinusSrcAlpha", ColorMask: "[_ColorMask]" }, "fallback render state after stencil");
        }
        foreach (UnityShaderPassLayout pass in layout.SubShaders.SelectMany(sub => sub.Passes))
        {
            Require(pass.State.QueueIndex >= 0 && pass.Programs.All(p => p.Stage is "vp" or "fp" && p.Backend.Length > 0 && !p.Body.IsEmpty), "installed ShaderLab pass and program bodies");
        }
        if (layout.Name == "Hidden/GlobalFog")
        {
            Require(layout.SubShaders[0].Passes.Count == 3 && layout.SubShaders[0].Passes[0].Programs.Any(p => p.Bindings.Any(b => b.Kind == "SetTexture" && b.Declaration.Contains("_CameraDepthTexture", StringComparison.Ordinal))), "combined and separate scene fog passes");
        }
    }
}
