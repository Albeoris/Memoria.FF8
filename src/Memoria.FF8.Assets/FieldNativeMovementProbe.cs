using System.Numerics;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.Assets;

public enum FieldNativeMovementStatus
{
    Accepted,
    Blocked,
    Unsupported
}

public readonly record struct FieldNativeMovementRequest(int Triangle, int FixedX, int FixedY, int FixedZ, byte Direction, int Speed, ushort Radius, bool IsLeader, bool ScriptControlled, byte EarlyRetryState, bool ActorEnvelopesClear);

public readonly record struct FieldNativeSlopeFactors(int NormalX, int NormalY, int NormalZ, int X, int Y);

public sealed record FieldNativeGroundProbe(int FixedX, int FixedY, int RadiusOffsetX, int RadiusOffsetY, int Triangle, int? NativeHeight, int Steering, IReadOnlyList<int> TraversedTriangles, string? UnsupportedReason, bool ActorCollision = false)
{
    public bool Supported => UnsupportedReason is null;
}

public readonly record struct FieldNativeGroundContact(int FixedX, int FixedY, int NativeHeight);

public readonly record struct FieldNativeMovementEndpoint(FieldNativeMovementStatus Status, int FixedX, int FixedY, int FixedZ, int Triangle, byte Direction, byte EarlyRetryState, int RetryCount, bool StraightInterior, string? UnsupportedReason);

public sealed record FieldNativeMovementProposal(int Attempt, byte Direction, int FixedX, int FixedY, IReadOnlyList<FieldNativeGroundProbe> FanProbes);

public sealed record FieldNativeMovementResult(FieldNativeMovementStatus Status, int FixedX, int FixedY, int FixedZ, int Triangle, byte Direction, byte EarlyRetryState, int RetryCount, FieldNativeSlopeFactors? Factors, IReadOnlyList<FieldNativeMovementProposal> Proposals, FieldNativeGroundProbe? CenterProbe, string? UnsupportedReason);

/// <summary>Native 0x479C60 geometry and steering with caller-certified clear actor envelopes or pure ordinary-leader fan contact authority. Field triggers remain the caller's responsibility before applying the result.</summary>
public static class FieldNativeMovementProbe
{
    private readonly record struct Point(int X, int Y, int Z);

    private readonly record struct GroundEvaluation(int FixedX, int FixedY, int RadiusOffsetX, int RadiusOffsetY, int Triangle, int? NativeHeight, int Steering, int TraversedCount, string? UnsupportedReason, bool ActorCollision, FieldNativeGroundProbe? Report)
    {
        internal bool Supported => UnsupportedReason is null;
    }

    private readonly record struct MovementEvaluation(FieldNativeMovementEndpoint Endpoint, FieldNativeMovementResult? Report);

    public static FieldNativeMovementResult Resolve(FieldWalkmesh mesh, FieldNativeMovementRequest request, IReadOnlySet<int>? lockedTriangles = null, Func<FieldNativeGroundProbe, bool>? hasActorCollision = null)
    {
        return ResolveCore(mesh, request, lockedTriangles, true, hasActorCollision, null).Report!;
    }

    /// <summary>Evaluates the same ordered movement and contact queries without retaining diagnostic proposal or triangle histories.</summary>
    public static FieldNativeMovementEndpoint ResolveEndpoint(FieldWalkmesh mesh, FieldNativeMovementRequest request, IReadOnlySet<int>? lockedTriangles = null, Func<FieldNativeGroundContact, bool>? hasActorCollision = null)
    {
        return ResolveCore(mesh, request, lockedTriangles, false, null, hasActorCollision).Endpoint;
    }

    private static MovementEvaluation ResolveCore(FieldWalkmesh mesh, FieldNativeMovementRequest request, IReadOnlySet<int>? lockedTriangles, bool includeDetails, Func<FieldNativeGroundProbe, bool>? hasActorCollision, Func<FieldNativeGroundContact, bool>? hasActorContact)
    {
        ArgumentNullException.ThrowIfNull(mesh);
        List<FieldNativeMovementProposal>? proposals = includeDetails ? [] : null;
        byte direction = request.Direction;
        byte earlyRetryState = request.EarlyRetryState;
        int retryCount = 0;
        int proposalCount = 0;
        FieldNativeSlopeFactors? factors = null;

        MovementEvaluation Unsupported(string reason, GroundEvaluation? center = null)
        {
            int triangle = center?.Triangle ?? request.Triangle;
            FieldNativeMovementEndpoint endpoint = new(FieldNativeMovementStatus.Unsupported, request.FixedX, request.FixedY, request.FixedZ, triangle, direction, earlyRetryState, retryCount, false, reason);
            FieldNativeMovementResult? report = includeDetails ? new(FieldNativeMovementStatus.Unsupported, request.FixedX, request.FixedY, request.FixedZ, triangle, direction, earlyRetryState, retryCount, factors, proposals!.AsReadOnly(), center?.Report, reason) : null;
            return new(endpoint, report);
        }

        if (!request.ActorEnvelopesClear)
        {
            return Unsupported("Native actor-contact ordering and steering require a separate caller contract.");
        }
        if (request.Speed < short.MinValue || request.Speed > 7929 * PlayerMovementSpeed.AutoPlayTranslationMultiplier || request.Speed > short.MaxValue && (!request.IsLeader || request.ScriptControlled))
        {
            return Unsupported("Movement speed exceeds the range of the current player translation contract.");
        }
        if (!TryFactors(mesh, request.Triangle, out FieldNativeSlopeFactors slopeFactors, out string? factorReason))
        {
            return Unsupported(factorReason!);
        }
        factors = slopeFactors;
        bool ordinaryLeader = request.IsLeader && !request.ScriptControlled;
        int firstFanTriangle = request.Triangle;
        int lastX = request.FixedX;
        int lastY = request.FixedY;
        GroundEvaluation plusFan = default;
        GroundEvaluation minusFan = default;
        GroundEvaluation straightFan = default;
        while (true)
        {
            retryCount++;
            if (request.IsLeader && earlyRetryState == 1)
            {
                if (retryCount > 2)
                {
                    earlyRetryState = 0;
                    break;
                }
            }
            else if (retryCount > 16)
            {
                break;
            }

            int x = unchecked(request.FixedX + (slopeFactors.X * FieldNativeWalkmeshProbe.Sine(direction) / 4096) * request.Speed / 256);
            int y = unchecked(request.FixedY + (slopeFactors.Y * FieldNativeWalkmeshProbe.Sine(direction + 64) / -4096) * request.Speed / 256);
            List<FieldNativeGroundProbe>? fans = includeDetails ? [] : null;
            for (int fanIndex = 0; fanIndex < 3; fanIndex++)
            {
                int angleOffset = fanIndex == 0 ? 32 : fanIndex == 1 ? -32 : 0;
                int offsetX = request.Radius * FieldNativeWalkmeshProbe.Sine(direction + angleOffset);
                int offsetY = -request.Radius * FieldNativeWalkmeshProbe.Sine(direction + angleOffset + 64);
                // 0x47A066 and 0x47A118 reset the local triangle only before the -32 and straight fans.
                int fanTriangle = fanIndex == 0 ? firstFanTriangle : request.Triangle;
                GroundEvaluation fan = ProbeCore(mesh, fanTriangle, unchecked(x + offsetX), unchecked(y + offsetY), offsetX, offsetY, lockedTriangles, includeDetails);
                if (fan.Supported && (hasActorCollision is not null || hasActorContact is not null))
                {
                    bool actorCollision = hasActorCollision is not null ? hasActorCollision(fan.Report!) : hasActorContact!(new(fan.FixedX, fan.FixedY, fan.NativeHeight!.Value));
                    fan = fan with { ActorCollision = actorCollision, Report = includeDetails ? fan.Report! with { ActorCollision = actorCollision } : null };
                }
                fans?.Add(fan.Report!);
                if (!fan.Supported)
                {
                    proposals?.Add(new(retryCount, direction, x, y, fans!.AsReadOnly()));
                    return Unsupported(fan.UnsupportedReason!);
                }
                if (fanIndex == 0)
                {
                    plusFan = fan;
                }
                else if (fanIndex == 1)
                {
                    minusFan = fan;
                }
                else
                {
                    straightFan = fan;
                }
            }
            firstFanTriangle = straightFan.Triangle;
            lastX = x;
            lastY = y;
            proposalCount++;
            proposals?.Add(new(retryCount, direction, x, y, fans!.AsReadOnly()));
            int plus = plusFan.Steering;
            int minus = minusFan.Steering;
            int straight = straightFan.Steering;
            bool plusCollision = plusFan.ActorCollision;
            bool minusCollision = minusFan.ActorCollision;
            bool straightCollision = straightFan.ActorCollision;
            bool collision = plusCollision || minusCollision || straightCollision;
            if (ordinaryLeader && collision)
            {
                // Native479C60 ordinary leader breaks on any47A720 collision
                // flag before ground steering, then still runs its center/line
                // calls and refuses the final XYZ commit.
                break;
            }
            if (plus == 0 && minus == 0 && straight == 0 && !collision)
            {
                break;
            }
            if (!ordinaryLeader && straight != 0 && plus == 0 && minus == 0)
            {
                direction = unchecked((byte)(direction - straight));
            }
            else if (!ordinaryLeader && straightCollision && !plusCollision && !minusCollision)
            {
                direction = unchecked((byte)(direction - 4));
            }
            if (plus != 0)
            {
                if (minus != 0)
                {
                    break;
                }
                direction = unchecked((byte)(direction - 8));
            }
            else if (plusCollision)
            {
                direction = unchecked((byte)(direction - 8));
            }
            else if (minus != 0 || minusCollision)
            {
                direction = unchecked((byte)(direction + 8));
            }
        }

        // 0x47A2AC retains the last straight fan's offset vector for the final center steering test.
        GroundEvaluation centerProbe = ProbeCore(mesh, request.Triangle, lastX, lastY, straightFan.RadiusOffsetX, straightFan.RadiusOffsetY, lockedTriangles, includeDetails);
        if (!centerProbe.Supported)
        {
            return Unsupported(centerProbe.UnsupportedReason!, centerProbe);
        }
        if (ordinaryLeader)
        {
            // 0x47A2F6 clears the early byte after the field-line call even when geometry rejects the step.
            earlyRetryState = 0;
        }
        bool accepted = centerProbe.Steering == 0 && plusFan.Steering == 0 && minusFan.Steering == 0 && straightFan.Steering == 0 && !plusFan.ActorCollision && !minusFan.ActorCollision && !straightFan.ActorCollision;
        FieldNativeMovementStatus status = accepted ? FieldNativeMovementStatus.Accepted : FieldNativeMovementStatus.Blocked;
        int fixedX = accepted ? lastX : request.FixedX;
        int fixedY = accepted ? lastY : request.FixedY;
        int fixedZ = accepted ? unchecked(centerProbe.NativeHeight!.Value << 12) : request.FixedZ;
        bool straightInterior = accepted && proposalCount == 1 && centerProbe.Triangle == request.Triangle && centerProbe.TraversedCount == 1 && plusFan.Triangle == request.Triangle && plusFan.TraversedCount == 1 && minusFan.Triangle == request.Triangle && minusFan.TraversedCount == 1 && straightFan.Triangle == request.Triangle && straightFan.TraversedCount == 1;
        FieldNativeMovementEndpoint result = new(status, fixedX, fixedY, fixedZ, centerProbe.Triangle, direction, earlyRetryState, retryCount, straightInterior, null);
        FieldNativeMovementResult? full = includeDetails ? new(status, fixedX, fixedY, fixedZ, centerProbe.Triangle, direction, earlyRetryState, retryCount, factors, proposals!.AsReadOnly(), centerProbe.Report, null) : null;
        return new(result, full);
    }

    /// <summary>Native ordered adjacency/IDLOCK query, retaining blocked steering and plane height instead of discarding them.</summary>
    public static FieldNativeGroundProbe Probe(FieldWalkmesh mesh, int triangleIndex, int fixedX, int fixedY, int radiusOffsetX, int radiusOffsetY, IReadOnlySet<int>? lockedTriangles = null)
    {
        return ProbeCore(mesh, triangleIndex, fixedX, fixedY, radiusOffsetX, radiusOffsetY, lockedTriangles, true).Report!;
    }

    private static GroundEvaluation ProbeCore(FieldWalkmesh mesh, int triangleIndex, int fixedX, int fixedY, int radiusOffsetX, int radiusOffsetY, IReadOnlySet<int>? lockedTriangles, bool includeDetails)
    {
        ArgumentNullException.ThrowIfNull(mesh);
        List<int>? traversed = includeDetails ? [] : null;
        Span<int> firstVisits = stackalloc int[16];
        int traversedCount = 0;
        HashSet<int>? otherVisited = null;
        int x = fixedX / 4096;
        int y = fixedY / 4096;
        int edgeX = unchecked((short)x);
        int edgeY = unchecked((short)y);
        while (true)
        {
            if ((uint)triangleIndex >= mesh.Triangles.Count || triangleIndex > short.MaxValue)
            {
                return UnsupportedProbe("Native adjacency points outside the bounded triangle table.");
            }
            bool repeated;
            if (otherVisited is not null)
            {
                repeated = !otherVisited.Add(triangleIndex);
            }
            else
            {
                repeated = firstVisits[..Math.Min(traversedCount, firstVisits.Length)].Contains(triangleIndex);
                if (!repeated)
                {
                    if (traversedCount < firstVisits.Length)
                    {
                        firstVisits[traversedCount] = triangleIndex;
                    }
                    else
                    {
                        otherVisited = [];
                        foreach (int previous in firstVisits)
                        {
                            otherVisited.Add(previous);
                        }
                        otherVisited.Add(triangleIndex);
                    }
                }
            }
            if (repeated)
            {
                return UnsupportedProbe("Native adjacency would cycle without reaching a containing or blocked triangle.");
            }
            traversedCount++;
            traversed?.Add(triangleIndex);
            WalkmeshTriangle triangle = mesh.Triangles[triangleIndex];
            if (!TryPoint(triangle.A, out Point a) || !TryPoint(triangle.B, out Point b) || !TryPoint(triangle.C, out Point c))
            {
                return UnsupportedProbe("Native geometry requires original signed-WORD vertices.");
            }
            Point start;
            Point end;
            int neighbor;
            if (Edge(a, b, edgeX, edgeY) < 0)
            {
                start = a;
                end = b;
                neighbor = triangle.NeighborA;
            }
            else if (Edge(b, c, edgeX, edgeY) < 0)
            {
                start = b;
                end = c;
                neighbor = triangle.NeighborB;
            }
            else if (Edge(c, a, edgeX, edgeY) < 0)
            {
                start = c;
                end = a;
                neighbor = triangle.NeighborC;
            }
            else
            {
                return FinishProbe(0);
            }
            if (neighbor < short.MinValue || neighbor > short.MaxValue)
            {
                return UnsupportedProbe("Native adjacency requires a signed-WORD neighbor index.");
            }
            if (neighbor >= 0 && lockedTriangles?.Contains(neighbor) != true)
            {
                triangleIndex = neighbor;
                continue;
            }
            int dot = unchecked((end.X - start.X) * radiusOffsetX + (end.Y - start.Y) * radiusOffsetY);
            return FinishProbe(dot < 0 ? -8 : 8);
        }

        GroundEvaluation Result(int? height, int steering, string? reason)
        {
            FieldNativeGroundProbe? report = includeDetails ? new(fixedX, fixedY, radiusOffsetX, radiusOffsetY, triangleIndex, height, steering, traversed!.AsReadOnly(), reason) : null;
            return new(fixedX, fixedY, radiusOffsetX, radiusOffsetY, triangleIndex, height, steering, traversedCount, reason, false, report);
        }

        GroundEvaluation UnsupportedProbe(string reason)
        {
            return Result(null, 0, reason);
        }

        GroundEvaluation FinishProbe(int steering)
        {
            try
            {
                int? height = FieldPartyTraceGeometry.ResolveTriangleHeight(mesh, triangleIndex, x, y);
                return Result(height, steering, height is null ? "Native plane triangle is unavailable." : null);
            }
            catch (OverflowException)
            {
                return UnsupportedProbe("Native signed plane division would overflow.");
            }
        }
    }

    private static bool TryFactors(FieldWalkmesh mesh, int triangleIndex, out FieldNativeSlopeFactors factors, out string? reason)
    {
        factors = default;
        reason = null;
        if ((uint)triangleIndex >= mesh.Triangles.Count || triangleIndex > short.MaxValue)
        {
            reason = "Original actor triangle is outside the bounded native table.";
            return false;
        }
        WalkmeshTriangle triangle = mesh.Triangles[triangleIndex];
        if (!TryPoint(triangle.A, out Point a) || !TryPoint(triangle.B, out Point b) || !TryPoint(triangle.C, out Point c))
        {
            reason = "Native geometry requires original signed-WORD vertices.";
            return false;
        }
        Point u = new(b.X - a.X, b.Y - a.Y, b.Z - a.Z);
        Point v = new(c.X - b.X, c.Y - b.Y, c.Z - b.Z);
        int nx = unchecked(u.Y * v.Z - u.Z * v.Y) / 256;
        int ny = unchecked(u.Z * v.X - u.X * v.Z) / 256;
        int nz = unchecked(u.X * v.Y - u.Y * v.X) / 256;
        long squaredLength = (long)nx * nx + (long)ny * ny + (long)nz * nz;
        if (squaredLength == 0)
        {
            reason = "Quantized normal is zero; native actor-zero triangle fallback is outside this contract.";
            return false;
        }

        //56BC50 uses the selected PC precision53 profile, shared with camera
        //and world conversion. Cross/256 is bounded by2^23, so the squared sum
        //is exact; Y/Z are stored as FLOAT before the magic DOUBLE conversion.
        double root = Math.Sqrt(squaredLength);
        double scale = 4096.0 / root;
        nx = NativePrecision53.RoundInteger(nx * scale);
        ny = NativePrecision53.RoundInteger((float)(ny * scale));
        nz = NativePrecision53.RoundInteger((float)(nz * scale));
        int dx = NativeSquareRoot(unchecked(nx * nx / 4096 + nz * nz / 4096));
        int dy = NativeSquareRoot(unchecked(ny * ny / 4096 + nz * nz / 4096));
        if (dx == 0)
        {
            reason = "Native zero-X denominator replaces actor triangle with actor zero's triangle; caller state is required.";
            return false;
        }
        int fx = Math.Abs(Math.Clamp(unchecked(nz << 12) / dx, -4096, 4096));
        int fy = dy == 0 ? 0 : Math.Abs(Math.Clamp(unchecked(nz << 12) / dy, -4096, 4096));
        factors = new FieldNativeSlopeFactors(nx, ny, nz, fx, fy);
        return true;
    }

    private static int NativeSquareRoot(int value)
    {
        // 0x56BED0 truncates sqrt(value / 4096) * 4096. Here value is in [0,8192].
        // Exact squares have an exactly representable x87 root; other squares are far from integer boundaries.
        long squared = (long)value * 4096;
        int result = (int)Math.Sqrt(squared);
        while ((long)(result + 1) * (result + 1) <= squared)
        {
            result++;
        }
        while ((long)result * result > squared)
        {
            result--;
        }
        return result;
    }

    private static int Edge(Point start, Point end, int x, int y)
    {
        return unchecked(x * (end.Y - start.Y) + end.X * (start.Y - y) + start.X * (y - end.Y));
    }

    private static bool TryPoint(Vector3 value, out Point point)
    {
        point = default;
        if (!Word(value.X) || !Word(value.Y) || !Word(value.Z))
        {
            return false;
        }
        point = new Point((short)value.X, (short)value.Y, (short)value.Z);
        return true;

        static bool Word(float value)
        {
            return float.IsFinite(value) && value == MathF.Truncate(value) && value is >= short.MinValue and <= short.MaxValue;
        }
    }
}
