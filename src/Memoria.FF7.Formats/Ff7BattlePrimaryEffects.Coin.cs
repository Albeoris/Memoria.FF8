using System.Collections.Immutable;
using System.Numerics;

namespace Memoria.FF7.Formats;

public readonly record struct Ff7BattleCoinTarget(Ff7BattleBraverPoint Position, int Radius);
public sealed record Ff7BattlePrimaryCoinVolley(Ff7BattleBraverPoint Source, ushort Targets, ImmutableArray<Ff7BattleCoinTarget> Recipients) : Ff7BattlePrimaryCallback
{
    public ImmutableArray<byte> Order { get; init; } = [];
}

public sealed record Ff7BattlePrimaryCoin(Ff7BattleBraverPoint Source, Ff7BattleParticlePoint Step, Ff7BattleSearchScopeBasis Basis) : Ff7BattlePrimaryCallback;

public static partial class Ff7BattlePrimaryEffects
{
    private static readonly Ff7BattleSearchScopeBasis CoinRotation = Ff7BattleEffectMatrix.RotateXyz(new(0, 0, 1024));

    private static Ff7BattlePrimaryCoinVolley CreateCoinVolley(Ff7BattlePrimaryContext context, Ff7BattleBraverPoint source, ushort targets, Func<int, int, Vector3> joint)
    {
        var recipients = ImmutableArray.CreateBuilder<Ff7BattleCoinTarget>(BitOperations.PopCount(targets));
        for (int slot = 0; slot < 10; slot++)
        {
            if ((targets & 1 << slot) != 0)
            {
                int radius = context.UnscaledRadius(slot);
                if (radius <= 0)
                {
                    throw new InvalidDataException("A coin volley requires a positive target radius.");
                }
                recipients.Add(new(Ff7BattleBraverPoint.At(joint(slot, 0)), Math.Min(radius, 1200)));
            }
        }
        return new(source, targets, recipients.MoveToImmutable()) { Owner = 0 };
    }

    private static Ff7BattlePrimaryCoinVolley? AdvanceCoinVolley(Ff7BattlePrimaryCoinVolley volley, PrimaryPass pass)
    {
        int age = volley.Age;
        if (age == 0)
        {
            pass.PositionedSounds.Add(new(672, -1, 64));
        }
        if (age == 25)
        {
            pass.ContactMask(volley.Targets);
        }
        if (age == ResourceProjectileMaximumAge)
        {
            return null;
        }

        // Each round visits every recipient once and launches at most two coins per visit.
        int count = volley.Recipients.Length;
        int quota = 24 / count;
        int remaining = quota - 2 * (age / count);
        ImmutableArray<byte> order = volley.Order;
        if (remaining > 0)
        {
            Func<int> random = pass.Context!.NextCrt;
            int index = age % count;
            if (index == 0)
            {
                order = ShuffleCoinTargets(count, random);
            }
            Ff7BattleCoinTarget recipient = volley.Recipients[order[index]];
            for (int i = 0; i < Math.Min(remaining, 2); i++)
            {
                pass.Allocate(LaunchCoin(volley.Source, recipient, random));
            }
        }
        return volley with { Age = age + 1, Order = order };
    }

    private static ImmutableArray<byte> ShuffleCoinTargets(int count, Func<int> random)
    {
        Span<byte> order = stackalloc byte[count];
        for (byte i = 0; i < count; i++)
        {
            order[i] = i;
        }
        for (int i = 0; i < count - 1; i++)
        {
            int other = i + random() % (count - i);
            (order[i], order[other]) = (order[other], order[i]);
        }
        return ImmutableArray.Create<byte>(order);
    }

    private static Ff7BattlePrimaryCoin LaunchCoin(Ff7BattleBraverPoint source, Ff7BattleCoinTarget recipient, Func<int> random)
    {
        int Offset(short coordinate) => (short)(coordinate + random() % (2 * recipient.Radius) - recipient.Radius);
        Vector3 end = new(Offset(recipient.Position.X), Offset(recipient.Position.Y), Offset(recipient.Position.Z));
        Ff7BattleBraverPoint direction = ProjectileDirection(end - source.Position, out int distance);
        int speed = distance / 4;
        Ff7BattleParticlePoint step = new((short)(speed * direction.X >> 12), (short)(speed * direction.Y >> 12), (short)(speed * direction.Z >> 12));
        Ff7BattleSearchScopeBasis aim = ProjectileAim(Ff7BattleSearchScopeEffect.Normalize(new(step.X, step.Y, step.Z)));
        Ff7BattleSearchScopeBasis basis = Ff7BattleEffectMatrix.Scale(Ff7BattleEffectMatrix.Compose(CoinRotation, aim), 3276, 3276, 3276);
        return new(source, step, basis) { Owner = 0 };
    }

    private static Ff7BattlePrimaryCoin? AdvanceCoin(Ff7BattlePrimaryCoin coin, PrimaryPass pass)
    {
        int steps = Math.Min(coin.Age, 4);
        Ff7BattleGungnirPoint position = new((short)(coin.Source.X + coin.Step.X * steps), (short)(coin.Source.Y + coin.Step.Y * steps), (short)(coin.Source.Z + coin.Step.Z * steps));
        int fade = coin.Age < 6 ? -1 : (coin.Age - 6) << 10;
        pass.Emit(new Ff7BattlePrimaryResourceProjectileDraw(null, position, coin.Basis, fade, fade >= 0, coin.Age));
        return coin.Age == 10 ? null : coin with { Age = coin.Age + 1 };
    }
}
