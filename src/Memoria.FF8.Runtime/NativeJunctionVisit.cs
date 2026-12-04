namespace Memoria.FF8.Runtime;

/// <summary>Tracks the successfully applied edits of one Junction visit and resolves its current HP confirmation.</summary>
public sealed class NativeJunctionVisit
{
    private readonly NativeCharacterVitals baseline;
    private readonly HashSet<int> editedRows = [];
    private string expectedFingerprint;
    public bool RequiresHitPointConfirmation { get; private set; }

    public NativeJunctionVisit(NativeCharacterVitals source)
    {
        baseline = source.DeepCopy();
        expectedFingerprint = NativeJunctionEdits.Fingerprint(source);
    }

    public bool IsCurrent(NativeCharacterVitals? current) => current is not null && NativeJunctionEdits.Fingerprint(current) == expectedFingerprint;

    public void ObserveMutation(NativeCharacterVitals before, NativeCharacterVitals after)
    {
        if (!IsCurrent(before) || before.Records.Length != after.Records.Length)
        {
            throw new InvalidOperationException("The Junction visit changed before the mutation was recorded.");
        }
        for (int row = 0; row < before.Records.Length; row++)
        {
            NativeCharacterVital previous = before.Records[row];
            NativeCharacterVital current = after.Records[row];
            if (previous.CharacterId != current.CharacterId)
            {
                throw new InvalidOperationException("The Junction visit cannot replace character identities.");
            }
            if (previous.HitPoints != current.HitPoints || previous.Junction != current.Junction)
            {
                editedRows.Add(row);
            }
        }
        expectedFingerprint = NativeJunctionEdits.Fingerprint(after);
        RequiresHitPointConfirmation = editedRows.Any(row => baseline.Records[row].HitPoints.Minimum > after.Records[row].HitPoints.Maximum);
    }

    public NativeCharacterVitals Resolve(NativeCharacterVitals source, bool keepPreviousSettings)
    {
        if (!IsCurrent(source))
        {
            throw new InvalidOperationException("The party changed after the Junction edit.");
        }
        NativeCharacterVitals result = source.DeepCopy();
        foreach (int row in editedRows)
        {
            NativeCharacterVital previous = baseline.Records[row];
            NativeCharacterVital current = result.Records[row];
            NativeCharacterJunction junction = keepPreviousSettings ? previous.Junction with { MagicJunctions = previous.Junction.MagicJunctions.ToArray() } : current.Junction;
            result.Records[row] = current with { Junction = junction, HitPoints = previous.HitPoints };
        }
        return result.NormalizeJunctionEditRows(editedRows, normalizeStatus: true);
    }
}
