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
        TestProgramBodies(first);
        Require(program is { Backend: "d3d9", Stage: "vp" } && program.Keywords.SequenceEqual(["FOO", "BAR"]) && program.Bindings.Single().Kind == "Bind" && program.Body.Span.Contains("Cull Back", StringComparison.Ordinal), "opaque program text and structured binding");

        Dictionary<string, float> values = new() { ["_Dest"] = 10, ["_Depth"] = 1 };
        UnityMaterial material = new("Surface", default, "", 0, 2145, new Dictionary<string, string>(), new Dictionary<string, UnityTextureBinding>(), values, new Dictionary<string, System.Numerics.Vector4>());
        UnityShaderPass bound = first.State.Resolve(material, layout.Properties);
        Require(bound is { QueueIndex: 2145, DepthWrite: "On", Blend: "SrcAlpha OneMinusSrcAlpha" }, "material queue and render state overrides");
        IReadOnlyDictionary<string, UnityShaderValue> properties = layout.BindProperties(material);
        Require(properties["_Src"] is UnityShaderNumber { Value: 5 } && properties["_Depth"] is UnityShaderNumber { Value: 1 } && !properties.ContainsKey("_Dest"), "declared properties use overrides and defaults");
        UnityShaderProperty property = new("Range", "Range(0.1, 0.9)", "0.5", []);
        Require(property.ReadDefault() is UnityShaderNumber { Range: { X: 0.1f, Y: 0.9f }, Value: 0.5f }, "typed shader range");
        Require((property with { Type = "Color", DefaultValue = "(1, 0.25, 0, 1)" }).ReadDefault() is UnityShaderVector { IsColor: true, Value.Y: 0.25f }, "typed color default");
        Require((property with { Type = "2D", DefaultValue = "\"grey\" { }" }).ReadDefault() is UnityShaderTexture { DefaultName: "grey", Binding.Texture.IsNull: true }, "typed texture default");
        Expect<InvalidDataException>(() => (property with { DefaultValue = "NaN" }).ReadDefault());
        Expect<InvalidDataException>(() => (property with { Type = "Color" }).ReadDefault());
        Expect<InvalidDataException>(() => (property with { Type = "CUBE", DefaultValue = "" }).ReadDefault());

        UnityShaderProgram vp = program with { Body = "vs_2_0\nmov oPos, v0".AsMemory(), Keywords = ["SUN"] };
        UnityShaderProgram fp = program with { Body = "ps_2_0\nmov oC0, c0".AsMemory(), Stage = "fp", Keywords = [] };
        UnityShaderVariants variants = new(first with { Programs = [vp, fp, fp with { Keywords = ["WET"] }] }, "d3d9");
        UnityShaderStages wet = variants.Select(material with { Keywords = "WET OTHER" }, ["SUN"]);
        Require(wet.Vertex.Source == vp && wet.Fragment.Source.Keywords.Single() == "WET" && variants.Select(material, ["SUN"]).Fragment.Source == fp, "independent vertex and pixel keyword sets");
        Expect<NotSupportedException>(() => variants.Select(material, []));
        Expect<InvalidDataException>(() => new UnityShaderVariants(first with { Programs = [vp, vp, fp] }, "d3d9"));

        values["_Depth"] = -1;
        Expect<NotSupportedException>(() => first.State.Resolve(material, layout.Properties));
        Expect<InvalidDataException>(() => UnityShaderLayout.Read(shader with { Script = script[..script.IndexOf("Cull Back", StringComparison.Ordinal)] }));
        Expect<InvalidDataException>(() => UnityShaderLayout.Read(shader with { Script = script + "unexpected" }));
        Expect<InvalidDataException>(() => UnityShaderLayout.Read(shader with { Script = script.Replace("_Depth (", "_Src (", StringComparison.Ordinal) }));
    }

    private static void TestProgramBodies(UnityShaderPassLayout pass)
    {
        IReadOnlyList<UnityDecodedProgram> Decode(params UnityShaderProgram[] programs)
        {
            return (pass with { Programs = programs }).DecodePrograms();
        }

        UnityShaderProgram d3d9 = new("vp", "d3d9", [], [new("Matrix", "2 [_World] 3")],
            "vs_3_0\ndef c5, 1, -0.5, 0, 3.5\nmov_sat r1.xy, -c2[a0.x].zw\n".AsMemory());
        UnityDecodedProgram vertex = Decode(d3d9).Single();
        UnityShaderAssembly assembly = (UnityShaderAssembly)vertex.Code;
        Require(vertex.Bindings.Single() is { Kind: "Matrix", Name: "_World", Index: 2, Count: 3 }, "matrix register and row count");
        Require(assembly.Instructions[0].Operands[2].Literal == -0.5f && assembly.Instructions[1] is { Saturate: true, Opcode: "mov" } &&
            assembly.Instructions[1].Operands[1] is { Negate: true, Relative: "a0.x", Index: 2, Components: "zw" }, "text assembly instructions and relative registers");
        Expect<InvalidDataException>(() => Decode(d3d9 with { Stage = "fp" }));
        Expect<InvalidDataException>(() => Decode(d3d9 with { Body = "vs_3_0\nmov r0.x, c0.j\n".AsMemory() }));
        Expect<InvalidDataException>(() => Decode(d3d9 with { Body = "vs_3_0\nif_lt r0.x, c0.x\n".AsMemory() }));
        Expect<InvalidDataException>(() => Decode(d3d9 with { Bindings = [new("ConstBuffer", "\"Globals\" 32"), new("Matrix", "16 [_World] 3"), new("BindCB", "\"Globals\" 0")] }));

        const string combined = """
            !!GLSL#version 120
            #ifdef VERTEX
            uniform vec4 position[2];
            void main() { gl_Position = position[0]; }
            #endif
            #ifdef FRAGMENT
            void main() { gl_FragColor = vec4(0.0); }
            #endif
            """;
        UnityShaderProgram glVertex = new("vp", "opengl", ["FOO"], [], combined.AsMemory());
        UnityShaderProgram glFragment = new("fp", "opengl", ["FOO"], [], "!!GLSL".AsMemory());
        IReadOnlyList<UnityDecodedProgram> pair = Decode(glFragment, glVertex);
        Require(pair[0].Code is UnityGlsl { Version: "120" } fp && fp.Main.Span.Contains("gl_FragColor", StringComparison.Ordinal) &&
            pair[1].Code is UnityGlsl vp && vp.Variables.Single() is { Storage: "uniform", Count: 2, Name: "position" }, "combined GL program by stage and variant");
        Expect<InvalidDataException>(() => Decode(glFragment, glVertex with { Keywords = ["BAR"] }));
        Expect<InvalidDataException>(() => Decode(glVertex));
        Expect<InvalidDataException>(() => Decode(glFragment, glVertex with { Body = combined.AsMemory()[..^3] }));

        // A stage with empty signatures, a return instruction and no resource bindings.
        byte[] container = new byte[96];
        using (BinaryWriter writer = new(new MemoryStream(container)))
        {
            writer.Write("DXBC"u8);
            writer.BaseStream.Position = 20;
            writer.Write(1);
            writer.Write(container.Length);
            writer.Write(3);
            writer.Write(44);
            writer.Write(60);
            writer.Write(76);
            foreach (string tag in new[] { "ISGN", "OSGN" })
            {
                writer.Write(System.Text.Encoding.ASCII.GetBytes(tag));
                writer.Write(8);
                writer.Write(0);
                writer.Write(8);
            }
            writer.Write("SHDR"u8);
            writer.Write(12);
            writer.Write(0x10040);
            writer.Write(3);
            writer.Write(0x0100003e);
        }

        UnityShaderProgram Dxbc()
        {
            string body = "vs_4_0\nroot12:aaaaaaaa\n" + string.Concat(container.Select(b => new string([(char)('a' + (b >> 4)), (char)('a' + (b & 15))])));
            return new("vp", "d3d11", [], [], body.AsMemory());
        }

        Require(Decode(Dxbc()).Single().Code is UnityDxbc { Level9: null } dx && dx.Instructions.Single().Opcode == 62, "model 4 container and token stream");
        Expect<InvalidDataException>(() => Decode(Dxbc() with { Body = "vs_4_0\nroot12:aaaaaaaa\nqq".AsMemory() }));
        container[95] = 0;
        Expect<InvalidDataException>(() => Decode(Dxbc()));
        container[95] = 1;
        container[32] = 48;
        Expect<InvalidDataException>(() => Decode(Dxbc()));
    }

    private static void CheckShader(UnityAssetSet set, UnityArchive file, UnityObject asset, UnityShader shader)
    {
        UnityShaderLayout layout = UnityShaderLayout.Read(shader);
        foreach (UnityShaderProperty property in layout.Properties.Values)
        {
            property.ReadDefault();
        }
        if (layout.SubShaders.Count == 0)
        {
            Require(layout.Name == "UI/Default Font" && layout.Fallback == "UI/Default", "installed font shader links to the UI pass");
            UnityShaderPass fallback = UnityShaderLayout.FirstPass(set, file, asset);
            Require(fallback is { QueueIndex: 3000, Blend: "SrcAlpha OneMinusSrcAlpha", ColorMask: "[_ColorMask]" }, "fallback render state after stencil");
        }
        foreach (UnityShaderPassLayout pass in layout.SubShaders.SelectMany(sub => sub.Passes))
        {
            Require(pass.State.QueueIndex >= 0 && pass.Programs.All(p => p.Stage is "vp" or "fp" && p.Backend.Length > 0 && !p.Body.IsEmpty), "installed ShaderLab pass and program bodies");
            IReadOnlyList<UnityDecodedProgram> programs = pass.DecodePrograms();
            Require(programs.Count == pass.Programs.Count, "all installed shader stages");
            foreach (UnityDecodedProgram program in programs)
            {
                Require(program.Bindings.Count == program.Source.Bindings.Count, "all compiled resource bindings");
                Require(program.Code switch
                {
                    UnityShaderAssembly assembly => assembly.Instructions.Count > 0,
                    UnityGlsl gl => !gl.Main.IsEmpty,
                    UnityDxbc dx => dx.Instructions[^1].Opcode == 62 && (program.Source.Backend == "d3d11_9x" ? dx.Level9?.Instructions.Count > 0 : dx.Level9 == null),
                    _ => false
                }, "decoded shader program");
            }
            if (layout.Name == "PSX/FieldMapActor")
            {
                Require(programs.Any(p => p.Source.Stage == "vp" && p.Bindings.Any(b => b is { Kind: "Matrix", Name: "_MatrixRT" }) && p.Bindings.Any(b => b.Name == "_CharZ")), "installed field camera matrix and actor depth");
                Require(programs.Any(p => p.Source.Stage == "fp" && p.Bindings.Any(b => b is { Kind: "SetTexture", Name: "_MainTex", Semantic: "2D" })), "installed actor texture binding");
            }
        }
        if (layout.Name == "Hidden/GlobalFog")
        {
            Require(layout.SubShaders[0].Passes.Count == 3 && layout.SubShaders[0].Passes[0].Programs.Any(p => p.Bindings.Any(b => b.Kind == "SetTexture" && b.Declaration.Contains("_CameraDepthTexture", StringComparison.Ordinal))), "combined and separate scene fog passes");
        }
    }
}
