using System.Numerics;
using System.Text.Json.Serialization;

namespace Memoria.FF7.Formats;

public sealed record Ff7BattlePrimaryScopeController(ushort Targets, Ff7BattleBraverPoint Source, Ff7BattleSearchScopeBasis Basis, short Length, [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] bool Search = false) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryScopeEmitter(Ff7BattleBraverPoint Source, Ff7BattleSearchScopeBasis Basis, short Length, int Index, [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] bool Search = false) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryScopeSprite(Ff7BattleBraverPoint Position, int Stage = 0, [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] bool Search = false) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryScopeMeshDraw(Ff7BattleBraverPoint Source, Ff7BattleSearchScopeBasis Basis, Ff7BattleSearchScopeMesh Mesh, [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] bool Search = false) : Ff7BattlePrimaryDraw;
public sealed record Ff7BattlePrimaryScopeSpriteDraw(Ff7BattleBraverPoint Position, int Stage, int Frame, [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] bool Search = false) : Ff7BattlePrimaryDraw;

public static partial class Ff7BattlePrimaryEffects
{
    public static Ff7BattlePrimaryState ScheduleSearch(Ff7BattlePrimaryState state, int source, ushort targets, int owner = 0)
    {
        ValidateTargets(targets);
        PrimaryPass pass = new(state, null);
        pass.Allocate(new Ff7BattlePrimaryTargetGroup(Ff7BattlePrimaryFamily.Search, targets, 4, Source: source) { Owner = owner });
        pass.StageRed = 0;
        pass.StageGreen = 0;
        pass.StageBlue = 0;
        pass.FadeTo(1024, 10);
        return pass.Finish(state.Tick, preserveReceipts: true);
    }

    private static void InitializeSearchTarget(Ff7BattlePrimaryTargetGroup group, int target, PrimaryPass pass, Ff7BattlePrimaryContext context)
    {
        Func<int, int, Vector3> joint = context.JointPoint ?? throw new InvalidOperationException("FFVII Search requires actor joints.");
        Ff7BattleBraverPoint source = Ff7BattleBraverPoint.At(joint(group.Source, 9));
        Ff7BattleBraverPoint end = Ff7BattleBraverPoint.At(joint(target, 0));
        Ff7BattleSearchScopeBasis basis = Ff7BattleSearchScopeEffect.AimFromDirection(Ff7BattleEffectMatrix.ProjectileStep(source, end, 1));
        // The beam bank has a single aiming matrix. A staggered target redirects the beams already in flight.
        if (BitOperations.PopCount(group.Targets) > 1)
        {
            for (int i = 0; i < pass.Slots.Length; i++)
            {
                if (pass.Slots[i] is Ff7BattlePrimaryScopeEmitter { Search: true } active && active.Owner == group.Owner)
                {
                    pass.Slots[i] = active with { Basis = basis };
                }
            }
        }
        pass.Allocate(new Ff7BattlePrimaryScopeController((ushort)(1 << target), source, basis, Length(source, end), Search: true) { Owner = group.Owner });
    }

    private static Ff7BattlePrimaryCallback? ExecuteScope(Ff7BattlePrimaryCallback callback, PrimaryPass pass)
    {
        switch (callback)
        {
            case Ff7BattlePrimaryScopeController scope:
                if (scope.Age == 0)
                {
                    for (int index = 0; index < 4; index++)
                    {
                        pass.Allocate(new Ff7BattlePrimaryScopeEmitter(scope.Source, scope.Basis, scope.Length, index, scope.Search) { Owner = scope.Owner });
                    }
                }
                if (scope.Age == (scope.Search ? 16 : 32))
                {
                    pass.ContactMask(scope.Targets);
                }
                if (scope.Age == 39)
                {
                    pass.FadeTo(0, 10);
                    return null;
                }
                return scope with { Age = scope.Age + 1 };
            case Ff7BattlePrimaryScopeEmitter emitter:
                int sign = (emitter.Index >> 1) * 2 - 1;
                short pitch = (short)(Ff7BattleSearchScopeEffect.Sine(emitter.Age << 8) / 40 * sign);
                short yaw = (short)((Ff7BattleSearchScopeEffect.Sine(emitter.Age << 7) >> (emitter.Search ? 5 : 4)) * sign);
                bool inner = (emitter.Index & 1) == 0;
                int transverse = emitter.Search ? (inner ? 5120 : 7680) : (inner ? 12288 : 16384);
                ref short counter = ref (emitter.Search ? ref pass.SearchCounter : ref pass.SearchScopeCounter);
                Ff7BattleSearchScopeMesh mesh = new(inner ? 1 : 0, new((short)(pitch - 1024), yaw, 0), (short)(emitter.Length * 5376 / 2800), transverse, (short)(4096 - counter * (inner ? 32 : 24)));
                pass.Emit(new Ff7BattlePrimaryScopeMeshDraw(emitter.Source, emitter.Basis, mesh, emitter.Search));
                if (inner)
                {
                    Ff7BattleParticlePoint forward = Ff7BattleEffectMatrix.YxzForward(new(pitch, yaw, 0), emitter.Basis);
                    Ff7BattleBraverPoint point = new(
                        (short)(emitter.Source.X + forward.X * emitter.Length / 4096),
                        (short)(emitter.Source.Y + forward.Y * emitter.Length / 4096),
                        (short)(emitter.Source.Z + forward.Z * emitter.Length / 4096));
                    pass.Allocate(new Ff7BattlePrimaryScopeSprite(point, Search: emitter.Search) { Owner = emitter.Owner });
                }
                if (emitter.Age < 8)
                {
                    counter++;
                }
                if (emitter.Age > 24)
                {
                    counter--;
                }
                return emitter.Age == 31 ? null : emitter with { Age = emitter.Age + 1 };
            case Ff7BattlePrimaryScopeSprite sprite:
                pass.Emit(new Ff7BattlePrimaryScopeSpriteDraw(sprite.Position, sprite.Stage, sprite.Age, sprite.Search));
                int count = sprite.Stage == 0 ? Ff7BattleSearchScopeEffect.FirstSpriteFrames : Ff7BattleSearchScopeEffect.SecondSpriteFrames;
                if (sprite.Age + 1 < count)
                {
                    return sprite with { Age = sprite.Age + 1 };
                }
                return !sprite.Search && sprite.Stage == 0 ? sprite with { Stage = 1, Age = 0 } : null;
            default:
                throw new ArgumentOutOfRangeException(nameof(callback));
        }
    }
}
