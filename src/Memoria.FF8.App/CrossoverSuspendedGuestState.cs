using Memoria.FF7.Runtime;
using Memoria.FF8.Runtime;
using Memoria.FF8.Assets;

namespace Memoria.FF8;

/// <summary>Owns the suspended FFVIII components during the FFVII session.</summary>
internal sealed class CrossoverSuspendedGuestState
{
    private readonly string? format;
    private byte[]? payload;
    private bool payloadCurrent = true;
    private GameplaySaveComponentDocument? document;
    private NativeCharacterVitals? fieldVitals;
    private (GameAssets? Assets, long Generation) fieldResources;

    public CrossoverSuspendedGuestState(CombinedSessionSave source)
    {
        format = source.Ff8PayloadFormat;
        payload = source.Ff8Payload?.ToArray();
    }

    private CrossoverSuspendedGuestState(CrossoverSuspendedGuestState source)
    {
        format = source.format;
        payload = source.payload;
        payloadCurrent = source.payloadCurrent;
        document = source.document;
        fieldVitals = source.fieldVitals;
        fieldResources = source.fieldResources;
        Revision = source.Revision;
    }

    public long Revision { get; private set; }
    public bool HasPayload => payload is { Length: > 0 };

    // Components are owned by this session. Readers must use copy-on-write edits.
    public GameplaySaveComponentDocument Read()
    {
        if (document is null)
        {
            if (format != CrossoverSaveAdapter.Ff8Codec || payload is not { Length: > 0 })
            {
                throw new NotSupportedException("This crossover save does not contain a supported FFVIII continuation.");
            }
            using MemoryStream source = new(payload, writable: false);
            document = GameplaySaveCodec.Read(source);
        }
        return document;
    }

    public GameplaySaveComponentDocument? TryRead()
    {
        return format == CrossoverSaveAdapter.Ff8Codec && HasPayload ? Read() : null;
    }

    public void RequireRevision(long expectedRevision)
    {
        if (expectedRevision != Revision)
        {
            throw new InvalidOperationException("The suspended FFVIII state changed after this edit was prepared.");
        }
    }

    public void Commit(long expectedRevision, GameplaySaveComponentDocument replacement)
    {
        RequireRevision(expectedRevision);
        if (!ReferenceEquals(Read(), replacement))
        {
            Prepare(expectedRevision, replacement).Commit();
        }
    }

    public PreparedEdit Prepare(long expectedRevision, GameplaySaveComponentDocument replacement, byte[]? encoded = null)
    {
        RequireRevision(expectedRevision);
        GameplaySaveComponentDocument current = Read();
        replacement.Validate();
        PreparedEdit edit = Fork();
        edit.State.Install(replacement);
        if (!ReferenceEquals(current.Characters, replacement.Characters) || !ReferenceEquals(current.NewGamePlus, replacement.NewGamePlus)
            || current.CompletedGame?.MaximumCharacterLevel != replacement.CompletedGame?.MaximumCharacterLevel
            || current.Progression?.Rules.Preferences.Tuning.LevelBasedStatBonuses != replacement.Progression?.Rules.Preferences.Tuning.LevelBasedStatBonuses)
        {
            edit.State.fieldVitals = null;
        }
        if (encoded is not null)
        {
            edit.State.payload = encoded.ToArray();
            edit.State.payloadCurrent = true;
        }
        return edit;
    }

    public PreparedEdit Fork()
    {
        return new(this, Revision, new(this));
    }

    public NativeCharacterVitals ReadFieldVitals(Func<NativeCharacterVitals> readInstalled, GameAssets? assets = null)
    {
        var current = (assets, assets?.Resources.Generation ?? 0L);
        if (fieldVitals is null || fieldResources != current)
        {
            fieldVitals = Read().RestoreCharacterVitals(readInstalled());
            fieldResources = current;
        }
        return fieldVitals;
    }

    public void CommitFieldVitals(NativeCharacterVital[] savedRows, NativeCharacterVital[] projectedRows)
    {
        GameplaySaveComponentDocument current = Read();
        NativeCharacterVitals projected = fieldVitals ?? throw new InvalidOperationException("The suspended FFVIII field vitals have no installed definitions.");
        NativeCharacterVitals updated = projected with { Records = projectedRows };
        Install(current with { Characters = current.Characters with { Records = savedRows } });
        fieldVitals = updated;
    }

    public void ResetGuardianForceProgress(long expectedRevision, IReadOnlyCollection<int> ids, NativeCharacterVitals initial, GameAssets? assets = null)
    {
        RequireRevision(expectedRevision);
        GameplaySaveComponentDocument current = Read();
        NativeCharacterVitals reset = ReadFieldVitals(() => initial, assets).ResetGuardianForceProgress(ids, initial);
        GameplaySaveCharacters projected = GameplaySaveCharacters.Capture(reset);
        GameplaySaveGuardianForce[] guardians = current.Characters.GuardianForces.ToArray();
        foreach (int id in ids.Where(id => id < guardians.Length))
        {
            guardians[id] = guardians[id] with { Experience = reset.GuardianForces[id].Experience, HitPoints = reset.GuardianForces[id].HitPoints };
        }
        NativeCharacterVital[] characters = current.Characters.Records.Select((record, row) => record with { GuardianForceCompatibility = projected.Records[row].GuardianForceCompatibility }).ToArray();
        Commit(expectedRevision, current with { Characters = current.Characters with { GuardianForces = guardians, AdditionalGuardianForces = projected.AdditionalGuardianForces, Records = characters } });
    }

    public CombinedSessionSave Capture(CombinedSessionSave metadata)
    {
        if (!payloadCurrent)
        {
            using MemoryStream destination = new();
            GameplaySaveCodec.Write(destination, Read());
            payload = destination.ToArray();
            payloadCurrent = true;
        }
        return metadata with { Ff8Payload = payload?.ToArray(), Ff8PayloadFormat = format };
    }

    private void Install(GameplaySaveComponentDocument replacement)
    {
        document = replacement;
        payloadCurrent = false;
        Revision++;
    }

    internal sealed class PreparedEdit(CrossoverSuspendedGuestState owner, long revision, CrossoverSuspendedGuestState state)
    {
        public CrossoverSuspendedGuestState State { get; } = state;

        public void Commit()
        {
            owner.RequireRevision(revision);
            if (owner.Revision != State.Revision)
            {
                owner.document = State.document;
                owner.fieldVitals = State.fieldVitals;
                owner.fieldResources = State.fieldResources;
                owner.payload = State.payload;
                owner.payloadCurrent = State.payloadCurrent;
                owner.Revision = State.Revision;
            }
        }
    }
}
