using System.Numerics;
using Memoria.FF7.Formats;

namespace Memoria.FF8.Rendering;

public sealed partial class Ff7BattleRenderer
{
    private PcPolygonModel[]? searchScopeMeshes;
    private Ff7BattleBillboardRenderer[]? searchScopeSprites;
    private const string SearchDirectory = "ff7/data/battle/special/sarchi/";
    private PcPolygonModel[]? searchMeshes;
    private Ff7BattleBillboardRenderer? searchHit;

    private void DrawSearchScope(ITriangleRenderer renderer, Ff7BattleSearchScopeState state, CameraView view)
    {
        foreach (Ff7BattleSearchScopeMesh mesh in state.Meshes)
        {
            DrawSearchScopeMesh(renderer, state.Source, state.Basis, mesh, view);
        }
        foreach (Ff7BattleSearchScopeSprite sprite in state.Sprites)
        {
            int age = state.Frame - sprite.StartedAt;
            int stage = age < Ff7BattleSearchScopeEffect.FirstSpriteFrames ? 0 : 1;
            int frame = stage == 0 ? age : age - Ff7BattleSearchScopeEffect.FirstSpriteFrames;
            DrawSearchScopeSprite(renderer, sprite.Position, stage, frame, view);
        }
    }

    private void DrawSearchScopeMesh(ITriangleRenderer renderer, Ff7BattleBraverPoint source, Ff7BattleSearchScopeBasis basis, Ff7BattleSearchScopeMesh mesh, CameraView view, bool search = false)
    {
        byte alpha = Ff7BattleSearchScopeEffect.Alpha(mesh.Transparency);
        if (alpha == 0)
        {
            return;
        }
        PcPolygonModel[] models = search ? searchMeshes ??=
        [
            PcPolygonModel.Read(Read(MagicArchive(), SearchDirectory + "sarchi.p"), vertexScale: 25),
            PcPolygonModel.Read(Read(MagicArchive(), SearchDirectory + "sarchi2.p"), vertexScale: 25)
        ] : searchScopeMeshes ??=
        [
            PcPolygonModel.Read(Read(MagicArchive(), "ff7/data/battle/special/scorp/sarchi2.p"), vertexScale: 25),
            PcPolygonModel.Read(Read(MagicArchive(), "sarchi33.p"), vertexScale: 25)
        ];
        DrawModel(renderer, models[mesh.Model], [], mesh.Transform(basis, source), view, BeginEffectMaterial(), alpha / 255f, effectBlendMode: 1);
    }

    private void DrawSearchScopeSprite(ITriangleRenderer renderer, Ff7BattleBraverPoint position, int stage, int frame, CameraView view, bool search = false)
    {
        if (search)
        {
            searchHit ??= LoadBillboard(SearchDirectory + "hit11.s", [SearchDirectory + "hit1.tex"], Ff7BattleSearchScopeEffect.FirstSpriteFrames, _ => 0, TriangleBlend.Replace);
            searchHit.Draw(renderer, frame, view.Transform(position.Position), view.Width, view.Height, view.Focal, 1.5f);
            return;
        }
        const string path = "ff7/data/battle/special/scorp/";
        searchScopeSprites ??=
        [
            LoadBillboard(path + "hit11.s", [path + "hit1.tex"], Ff7BattleSearchScopeEffect.FirstSpriteFrames, _ => 0, TriangleBlend.Add),
            LoadBillboard(path + "baku11.s", [path + "baku1.tex"], Ff7BattleSearchScopeEffect.SecondSpriteFrames, _ => 0, TriangleBlend.Add)
        ];
        searchScopeSprites[stage].Draw(renderer, frame, view.Transform(position.Position), view.Width, view.Height, view.Focal, 2.25f);
    }
}
