using System.Numerics;
using Memoria.FF9.Formats;
using Memoria.FF9.Resources;
using Memoria.Unity.Formats;

namespace Memoria.FF8.Rendering;

public sealed partial class Ff9WorldRenderer
{
    private void DrawScenery(ITriangleRenderer target, View view, Matrix4x4 block, WorldScenery scenery, int frame)
    {
        WorldMaterial material = scenery.Material;
        UnityModelPart part = scenery.Mesh;
        Matrix4x4 transform = Matrix4x4.CreateTranslation(scenery.Offset) * block;
        // The posed part already carries the serialized main texture transform.
        Vector2 delta = material.OffsetAt(frame) - material.Properties.Textures["_MainTex"].Offset;
        delta.Y = -delta.Y;
        TriangleDetail? detail = Detail(material);
        if (detail != null && delta != Vector2.Zero)
        {
            detail = detail with { Offset = detail.Offset - detail.Scale * delta };
        }

        float brightness = detail == null ? material.Properties.Floats.GetValueOrDefault("_Brightness", 1) : 1;
        Vector4 tint = new(view.Weather.SurfaceLight * brightness, 1);
        Submit(target, view, transform, part.Vertices, part.Uvs, part.Indices, material.Shader, material.TextureAt(frame), false, tint, 0, Vector2.One, delta, view.TerrainFog, detail);
    }

    private void DrawStream(ITriangleRenderer target, View view, Matrix4x4 transform, WorldMesh layer, WorldMaterial surface, int frame)
    {
        // The scroll pass dots untransformed mesh normals with Unity's three camera-space lights.
        Matrix4x4 directions = view.Transform * Matrix4x4.CreateScale(1, 1, -1);
        Vector3 top = Vector3.TransformNormal(Vector3.UnitY, directions);
        Vector3 west = Vector3.TransformNormal(-Vector3.UnitX, directions);
        Vector3 south = Vector3.TransformNormal(Vector3.Normalize(new Vector3(0, 1, 4)), directions);
        UnityRenderState pass = Pass(surface.Shader);
        UnityTexture2D texture = surface.TextureAt(frame);
        TriangleMaterial material = pass.Material with
        {
            Texture = textures.Get(texture),
            Sampler = texture.Sampler(),
            MinimumAlpha = 0,
            TextureSelectsAlpha = false,
            FogColor = view.Weather.Fog,
            FogStart = view.FogStart,
            FogEnd = view.FogEnd,
            FogProfile = view.TerrainFog
        };
        ReadOnlySpan<CameraSpaceVertex> vertices = cameraMesh.Transform(layer.Vertices, layer.Uvs, transform, null, Vector2.One, surface.OffsetAt(frame), true);
        for (int i = 0; i < layer.Indices.Length; i += 3)
        {
            int a = layer.Indices[i];
            int b = layer.Indices[i + 1];
            int c = layer.Indices[i + 2];
            if (!pass.Cull || FacesCamera(vertices[a].Position, vertices[b].Position, vertices[c].Position, false))
            {
                DrawTriangle(target, view, Light(vertices[a], a), Light(vertices[b], b), Light(vertices[c], c), material, view.Radius);
            }
        }

        CameraSpaceVertex Light(CameraSpaceVertex vertex, int index)
        {
            Vector3 normal = layer.Normals[index];
            Vector3 weights = new(Vector3.Dot(top, normal), Vector3.Dot(west, normal), Vector3.Dot(south, normal));
            Vector3 light = view.Weather.Lighting(Vector3.Max(weights, Vector3.Zero));
            return vertex with { Color = new Vector4(light, 1) };
        }
    }
}
