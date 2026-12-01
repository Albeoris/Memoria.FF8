using System.Collections.Immutable;
using System.Numerics;

namespace Memoria.FF7.Runtime;

public readonly record struct Ff7ChocoboRacerView(short Path, Ff7ChocoboPoint Position, short Model, short Jockey, short Animation, short AnimationCounter, short Automatic, short Dash, int Stamina, int MaxStamina, short Finished, short Placement, short Rank)
{
    internal static Ff7ChocoboRacerView From(Ff7ChocoboRacerState racer) => new(racer.Path, racer.Position, racer.Model, racer.Jockey, racer.Animation, racer.AnimationCounter, racer.Automatic, racer.Dash, racer.Stamina, racer.MaxStamina, racer.Finished, racer.Placement, racer.Rank);
}

public sealed record Ff7ChocoboCameraFrame(Matrix4x4 StaticView, Matrix4x4 AnimatedView, int CullStart, int CullEnd, int TargetRacer, bool FinishOrbit, ImmutableArray<bool> Visible, ImmutableArray<Ff7ChocoboPoint> DrawPositions, ImmutableArray<short> DrawYaws);

public sealed record Ff7ChocoboFrame(long Tick, int Countdown, Ff7ChocoboPhase Phase, int FrameCounter, bool Started, bool SecondFinished, int DisplayedFadeAlpha, int PlayerColor, Ff7ChocoboCameraFrame Camera, ImmutableArray<Ff7ChocoboRacerView> Racers, ImmutableArray<Ff7ChocoboRacerView> HudRanking, ImmutableArray<int> RiderAnimations, ImmutableArray<Ff7ChocoboSceneryPose> SceneryPoses);
