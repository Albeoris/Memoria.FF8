using System.Numerics;
using Memoria.FF7.Formats;

namespace Memoria.FF8.Rendering;

public sealed partial class Ff7BattleRenderer
{
    private PcPolygonModel? gunMuzzle;
    private PcPolygonModel? gunCasing;
    private Ff7BattleBillboardRenderer? gunSpark;
    private Ff7BattleBillboardRenderer? gunDust;

    private Ff7BattleBillboardRenderer LoadDustBillboard(short y)
    {
        PcTexture texture = cureTexture ?? throw new InvalidOperationException("FFVII dust requires its original shared effect texture.");
        IReadOnlyList<BattleBillboardQuad>[] frames = new IReadOnlyList<BattleBillboardQuad>[8];
        for (int i = 0; i < frames.Length; i++)
        {
            frames[i] = [new(0, 0, -16, y, (short)(i * 32), 160, 0x3A, 0x7A07, 31, 31)];
        }
        return new(frames, [texture], _ => 0, TriangleBlend.Add);
    }

    private void DrawTimedBillboard(ITriangleRenderer renderer, Ff7BattleTimedBillboard draw, CameraView view)
    {
        switch (draw.Bank)
        {
            case Ff7BattleBillboardBank.DragonFang:
                DrawDragonFangSprite(renderer, draw.Resource, draw.Position, draw.Frame, draw.Resource >= 23 ? 12288 : 8192, (short)draw.Roll, 255, view);
                break;
            case Ff7BattleBillboardBank.DarkDragonBreath:
                byte brightness = (byte)Math.Min(255, (12 - draw.Age) << 5);
                DrawDragonFangSprite(renderer, draw.Resource, draw.Position, draw.Frame, 5120, (short)(draw.Age << 8), brightness, view, true);
                break;
            case Ff7BattleBillboardBank.HellBomber:
                DrawHellBomberSpark(renderer, draw, view);
                break;
            case Ff7BattleBillboardBank.CosmoMemory:
                DrawCosmoMemorySprite(renderer, draw, view);
                break;
            case Ff7BattleBillboardBank.DiamondFlash:
                DrawDiamondFlashBurst(renderer, draw, view);
                break;
            case Ff7BattleBillboardBank.Oil:
                DrawOilImpact(renderer, draw, view);
                break;
            case Ff7BattleBillboardBank.SwampShoot:
            case Ff7BattleBillboardBank.GrandSpark:
                DrawGrandSpark(renderer, draw, view);
                break;
            case Ff7BattleBillboardBank.SouthernCross:
            case Ff7BattleBillboardBank.NorthernCross:
                DrawSouthernCrossBurst(renderer, draw, view);
                break;
            case Ff7BattleBillboardBank.BadMouth:
                DrawBadMouthBurst(renderer, draw, view);
                break;
            case Ff7BattleBillboardBank.WLaser:
                DrawWLaserBurst(renderer, draw, view);
                break;
            case Ff7BattleBillboardBank.UltimaBeam:
            case Ff7BattleBillboardBank.BigBreath:
            case Ff7BattleBillboardBank.WaveArtillery:
            case Ff7BattleBillboardBank.DragonCannon:
                DrawUltimaBeamBurst(renderer, draw, view);
                break;
            case Ff7BattleBillboardBank.BombBlast:
                DrawBombBlastDebris(renderer, draw, view);
                break;
            case Ff7BattleBillboardBank.IcicleDrop:
                DrawIcicleDropDebris(renderer, draw, view);
                break;
            case Ff7BattleBillboardBank.TriangleAttack:
                DrawTriangleAttack(renderer, draw, view);
                break;
            case Ff7BattleBillboardBank.WaterWave:
                DrawWaveSpark(renderer, draw.Position, draw.Frame, true, view);
                break;
            case Ff7BattleBillboardBank.Refuse:
                DrawRefuseSpark(renderer, draw, view);
                break;
            case Ff7BattleBillboardBank.ColdBreath:
                DrawColdBreathBlast(renderer, draw, view);
                break;
            case Ff7BattleBillboardBank.BladeBeam:
                DrawBladeLine(renderer, view, draw.Position, draw.Frame, draw.Basis!);
                break;
            case Ff7BattleBillboardBank.Fireball:
            case Ff7BattleBillboardBank.FireShell:
            case Ff7BattleBillboardBank.Gas:
                DrawFireballBurst(renderer, draw, view);
                break;
            default:
                throw new InvalidDataException("Unknown FFVII secondary billboard bank.");
        }
    }

    private void DrawSecondaryEffects(ITriangleRenderer renderer, Ff7BattleSecondaryState state, CameraView view)
    {
        for (int index = 0; index < state.DrawOrder.Count; index++)
        {
            Ff7BattleSecondaryDraw draw = state.DrawOrder[index];
            switch (draw.Kind)
            {
                case Ff7BattleSecondaryDrawKind.Revive:
                    DrawReviveModel(renderer, state.ReviveModels[draw.Index], view);
                    break;
                case Ff7BattleSecondaryDrawKind.Trail:
                    Ff7BattleTrailDraw trail = state.Trails[draw.Index];
                    Vector4 start = TrailColor(trail.StartColor);
                    Vector4 end = TrailColor(trail.EndColor);
                    DrawTrailQuad(renderer, view, trail.Start.Base, trail.Start.Tip, trail.End.Base, trail.End.Tip, start, start, end, end);
                    break;
                case Ff7BattleSecondaryDrawKind.Electromag:
                    DrawElectromagSprite(renderer, state.ElectromagSprites[draw.Index], view);
                    break;
                case Ff7BattleSecondaryDrawKind.TailLaser:
                    DrawTailLaserSprite(renderer, state.TailLaserDraws[draw.Index], view);
                    break;
                case Ff7BattleSecondaryDrawKind.Billboard:
                    DrawTimedBillboard(renderer, state.Billboards[draw.Index], view);
                    break;
                case Ff7BattleSecondaryDrawKind.WaveSpark:
                    DrawWaveSpark(renderer, state.WaveSparks[draw.Index], view);
                    break;
                case Ff7BattleSecondaryDrawKind.LimitPreparation:
                    DrawLimitPreparation(renderer, state.LimitPreparations[draw.Index], view);
                    break;
                case Ff7BattleSecondaryDrawKind.SummonSpark:
                    DrawSummonSpark(renderer, state.SummonSparks[draw.Index], view);
                    break;
                case Ff7BattleSecondaryDrawKind.ScreenPulse:
                    Ff7BattleActorScreenPulse pulse = state.ScreenPulses[draw.Index];
                    DrawScreenPulse(renderer, pulse.Red, pulse.Green, pulse.Blue, view, pulse.Opacity);
                    break;
                case Ff7BattleSecondaryDrawKind.Muzzle:
                    DrawMuzzle(state.Muzzles[draw.Index]);
                    break;
                case Ff7BattleSecondaryDrawKind.Casing:
                    DrawCasing(state.Casings[draw.Index]);
                    break;
                case Ff7BattleSecondaryDrawKind.Spark:
                    DrawSpark(state.Sparks[draw.Index]);
                    break;
                case Ff7BattleSecondaryDrawKind.Dust:
                    DrawDust(state.Dust[draw.Index]);
                    break;
                case Ff7BattleSecondaryDrawKind.Hitmark:
                    DrawHitmark(renderer, state.Hitmarks[draw.Index], view);
                    break;
                default:
                    throw new InvalidDataException("FFVII secondary packet has an unsupported draw kind.");
            }
        }

        static Vector4 TrailColor(int rgb) => new((rgb & 255) / 255f, (rgb >> 8 & 255) / 255f, (rgb >> 16 & 255) / 255f, 1);

        void DrawMuzzle(Ff7BattleGunMuzzle muzzle)
        {
            gunMuzzle ??= PcPolygonModel.Read(Read(MagicArchive(), "ff7/data/battle/magic/mgun/jo_fir.p"), vertexScale: 25);
            Matrix4x4 transform = new(muzzle.XAxis.X / 4096f, muzzle.XAxis.Y / 4096f, muzzle.XAxis.Z / 4096f, 0, muzzle.YAxis.X / 4096f, muzzle.YAxis.Y / 4096f, muzzle.YAxis.Z / 4096f, 0, muzzle.ZAxis.X / 4096f, muzzle.ZAxis.Y / 4096f, muzzle.ZAxis.Z / 4096f, 0, muzzle.Origin.X, muzzle.Origin.Y, muzzle.Origin.Z, 1);
            DrawModel(renderer, gunMuzzle, [], transform, view, BeginEffectMaterial(), effectBlendMode: 1);
        }
        void DrawCasing(Ff7BattleGunCasing casing)
        {
            gunCasing ??= PcPolygonModel.Read(Read(MagicArchive(), "jo_tam.p"), vertexScale: 25);
            Matrix4x4 transform = BattleRigidPose.Rotation(new(0, casing.Yaw, 0)) * Matrix4x4.CreateTranslation(casing.Position.Position);
            DrawModel(renderer, gunCasing, [], transform, view, BeginEffectMaterial(), effectBlendMode: 1);
        }
        void DrawSpark(Ff7BattleGunSpark spark)
        {
            if (gunSpark is null)
            {
                PcTexture texture = cureTexture ?? throw new InvalidOperationException("FFVII ground spark presentation requires its original shared effect texture.");
                gunSpark = new([new BattleBillboardQuad[] { new(0, 0, 0, 0, 0, 192, 0x3A, 0x78C7, 64, 64) }], [texture], _ => 0, TriangleBlend.Add, paletteOverride: 3);
            }
            Matrix4x4 rotation = BattleRigidPose.Rotation(new(0, spark.Yaw, 0));
            Vector3 corner = Vector3.Transform(new Vector3(-1000, -2, -1000), rotation) + spark.Position.Position;
            var axes = new Ff7BattleBillboardRenderer.Axes(view.TransformDirection(Vector3.TransformNormal(Vector3.UnitX, rotation)), view.TransformDirection(Vector3.TransformNormal(Vector3.UnitZ, rotation)));
            gunSpark.Draw(renderer, 0, view.Transform(corner), view.Width, view.Height, view.Focal, 2000f / 512, axes: axes);
        }
        void DrawDust(Ff7BattleGunDust dust)
        {
            gunDust ??= LoadDustBillboard(-32);
            // These two saved scale fields are the signed X and Y diagonal entries.
            int depthOffset = dust.DepthOffset ?? (-dust.MinimumScale >> 4);
            Vector3 anchor = OffsetTowardCamera(view.Transform(dust.Position.Position), -depthOffset);
            gunDust.Draw(renderer, dust.Frame, anchor, view.Width, view.Height, view.Focal, dust.MinimumScale / 4096f, verticalScale: dust.MaximumScale / 4096f);
        }
    }
}
