using System.Collections.Immutable;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;
using Memoria.FF7.Events;
using Memoria.FF7.Resources;
using Memoria.AutoPlay;

namespace Memoria.FF7.Runtime;

public enum SessionGame
{
    Ff8,
    Ff7,
    Ff9
}

public sealed record CharacterAppearanceMapping(SessionGame StoryGame, int StoryCharacter, SessionGame AppearanceGame, int AppearanceCharacter, string RigProfile);
public sealed record Ff7MixedCombatBinding(int StoryCharacter, int OriginCharacter = 0, int RulesVersion = 1);

public sealed record Ff7SoundVoicePosition(int Channel, int SoundId, string Fingerprint, int SampleRate, int Channels, long PositionFrames, bool Loop, int LoopStartFrames, int LoopEndFrames, bool LoopStarted, int Pan, int Gain, int NativeVolume = 127, int NativeSampleRate = 0, int PrimaryFrequency = 0, int SecondaryFrequency = 0, double? LoopHandoffRemainingSeconds = null, long NativePanVersion = 0, int? SecondaryPan = null, long NativeFrequencyVersion = 0, long NativeGainVersion = 0)
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? ExternalSample { get; init; }
    public double FractionalFrame { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool Cached { get; init; }
}
public sealed record Ff7MusicVoicePosition(int Track, string Fingerprint, int SampleRate, int Channels, long PositionFrames, int LoopStartFrames, int LoopEndFrames, bool LoopStarted)
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool IsStreaming { get; init; }
}

public sealed record Ff7AudioPresentationState
{
    public int Version { get; init; } = 1;
    public Ff7SoundVoicePosition[] Sounds { get; init; } = [];
    public Ff7MusicVoicePosition? Music { get; init; }
    public byte[]? GuestSoundPayload { get; init; }

    public void Validate()
    {
        if (Version != 1)
        {
            return;
        }
        if (GuestSoundPayload is { Length: > 262144 })
        {
            throw new InvalidDataException("Guest sound presentation exceeds its saved metadata limit.");
        }
        if (Sounds is null || Sounds.Length > 756 || Sounds.Any(sound => sound is null) || Sounds.Select(sound => (sound.Cached, Owner: sound.Cached ? sound.SoundId : sound.Channel)).Distinct().Count() != Sounds.Length)
        {
            throw new InvalidDataException("FFVII saved audio presentation has invalid voice ownership.");
        }
        foreach (Ff7SoundVoicePosition sound in Sounds)
        {
            ValidatePosition(sound.Fingerprint, sound.SampleRate, sound.Channels, sound.PositionFrames, sound.LoopStartFrames, sound.LoopEndFrames, sound.LoopStarted, allowEnd: sound.Loop && !sound.LoopStarted && sound.LoopHandoffRemainingSeconds is not null);
            if (!double.IsFinite(sound.FractionalFrame) || sound.FractionalFrame is < 0 or >= 1 || sound.Channel is < 0 or > 5 || sound.SoundId is < 1 or > 750 || sound.Pan is < -10000 or > 10000 || sound.Gain is < -10000 or > 0 || sound.NativeVolume is < 0 or > 127 || sound.NativeSampleRate < 0 || sound.NativePanVersion < 0 || sound.NativeFrequencyVersion < 0 || sound.NativeGainVersion < 0 || sound.SecondaryPan is < -10000 or > 10000 || sound.PrimaryFrequency != 0 && !Ff7NativeSoundFrequency.Accepted(sound.PrimaryFrequency) || sound.SecondaryFrequency != 0 && !Ff7NativeSoundFrequency.Accepted(sound.SecondaryFrequency) || sound.LoopHandoffRemainingSeconds is double remaining && (!double.IsFinite(remaining) || remaining < 0 || !sound.Loop || sound.LoopStarted) || sound.Cached && sound.Channel != 0 || !sound.Cached && sound.Channel == 0 && sound.Loop || !sound.Loop && (sound.LoopStarted || sound.LoopStartFrames != 0))
            {
                throw new InvalidDataException("FFVII saved sound voice contract is corrupt.");
            }
        }
        if (Music is Ff7MusicVoicePosition music)
        {
            if (music.IsStreaming)
            {
                if (music.Fingerprint is not { Length: 64 } || !music.Fingerprint.All(Uri.IsHexDigit) || music.SampleRate != 44100 || music.Channels != 2 || music.PositionFrames is < 0 or > long.MaxValue / 4 || music.LoopStartFrames != 0 || music.LoopEndFrames != 0 || music.LoopStarted)
                {
                    throw new InvalidDataException("FFVII saved streaming music cursor is corrupt.");
                }
            }
            else
            {
                ValidatePosition(music.Fingerprint, music.SampleRate, music.Channels, music.PositionFrames, music.LoopStartFrames, music.LoopEndFrames, music.LoopStarted);
            }
            if (music.Track is < 1 or > 98)
            {
                throw new InvalidDataException("FFVII saved music presentation has an invalid track.");
            }
        }
    }

    private static void ValidatePosition(string fingerprint, int rate, int channels, long position, int loopStart, int loopEnd, bool repeating, bool allowEnd = false)
    {
        if (fingerprint is null || fingerprint.Length != 64 || !fingerprint.All(Uri.IsHexDigit) || rate <= 0 || channels is not (1 or 2) || position < 0 || (allowEnd ? position > loopEnd : position >= loopEnd) || loopStart < 0 || loopEnd <= loopStart || repeating && position < loopStart)
        {
            throw new InvalidDataException("FFVII saved PCM presentation cursor is corrupt.");
        }
    }
}

public sealed record Ff7TickContinuation(FieldInputState Input, FieldScriptReturn[]? ScriptReturns = null, Ff7NativeScriptActivity[]? ScriptActivity = null);

public sealed record Ff7SessionSave
{
    public const int CurrentVersion = 1;
    public int Version { get; init; } = CurrentVersion;
    public required string ResourceProfile { get; init; }
    public required string Language { get; init; }
    public required string FieldName { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public Ff7ResourceContext? FieldResourceContext { get; init; }
    public long FieldGeneration { get; init; }
    public required Ff7Progress Progress { get; init; }
    public required FieldVmSnapshot Vm { get; init; }
    public required Ff7FieldProcess Process { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public byte[]? NativeSaveData { get; init; }
    public Ff7AudioPresentationState? AudioPresentation { get; init; }
    public short BattleBigShotChargeRotation { get; init; }
    public short BattleBigShotCounterRotation { get; init; }
    public short BattleSearchScopeScaleCounter { get; init; }
    public short BattleSilkDirection { get; init; } = 1;
    public byte BattleCameraPresentationCounter { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public ushort[]? ScannedEnemies { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public Ff7NativeGatewayDeparture? GatewayDeparture { get; init; }
    public Ff7TickContinuation? TickContinuation { get; init; }
    public Ff7WorldProcess? World { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public bool? WorldPartyMenuPending { get; init; }
    public AutoPlayEventCoverageState? EventCoverage { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public Ff7AutoPlayState? AutoPlay { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public Ff7BattleSnapshot? Battle { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public Ff7ChocoboSnapshot? ChocoboRace { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public Ff7ChocoboCarryState? ChocoboCarry { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public Ff7CondorSnapshot? Condor { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public Ff7SubmarineSnapshot? Submarine { get; init; }

    public void Validate()
    {
        if (Version != CurrentVersion || string.IsNullOrWhiteSpace(ResourceProfile) || string.IsNullOrWhiteSpace(Language) || string.IsNullOrWhiteSpace(FieldName) || FieldGeneration < 0 || Progress is null || Vm is null || Process is null)
        {
            throw new InvalidDataException("Unsupported or corrupt FFVII session save.");
        }
        Progress.Validate();
        if (NativeSaveData is not null && NativeSaveData.Length != Ff7NativeSaveSlot.Size)
        {
            throw new InvalidDataException("The preserved native FFVII save slot has an invalid size.");
        }
        Process.Validate();
        if (GatewayDeparture is { } gateway && (gateway.Field != FieldName || gateway.Generation != FieldGeneration || gateway.Tick < 0 || gateway.GatewayIndex < 0 || gateway.From is null || gateway.To is null || gateway.From.Triangle < 0 || gateway.To.Triangle < 0 || gateway.Transition is null || gateway.Transition != Process.Transition || Process.GlobalCommand != Ff7GlobalCommand.Transition))
        {
            throw new InvalidDataException("The native gateway departure receipt does not match its pending source transition.");
        }
        ChocoboCarry?.Validate();
        if (Submarine is { } submarine && (Process.GlobalCommand != Ff7GlobalCommand.Minigame || Process.GlobalRequestId != submarine.Request.Id || submarine.Request.Command is not FieldMinigameCommand { Game: 4 } || Vm.PendingRequests?.Contains(submarine.Request) != true || submarine.Mission != Vm.PersistentVariables[0x300 + 0x5D]))
        {
            throw new InvalidDataException("The FFVII submarine snapshot requires its actual unfinished native departure and mission parameter.");
        }
        if (Condor is { } condor && (Process.GlobalCommand != Ff7GlobalCommand.Minigame || Process.GlobalRequestId != condor.Request.Id || condor.Request.Command is not FieldMinigameCommand { Game: 3 } || Vm.PendingRequests?.Contains(condor.Request) != true || condor.Attack != Ff7CondorRuntime.AttackIndex(Vm.PersistentVariables[0xA9]) || (ulong)condor.Funds + condor.Spent != Progress.Gil))
        {
            throw new InvalidDataException("The FFVII Condor snapshot requires its actual unfinished field departure and native parameters.");
        }
        if (ChocoboRace is { } race)
        {
            race.Validate();
            if (Process.GlobalCommand != Ff7GlobalCommand.Minigame || Process.GlobalRequestId != race.Request.Id || Vm.PendingRequests?.Contains(race.Request) != true || !race.Parameters.AsSpan().SequenceEqual(Vm.PersistentVariables.AsSpan(0x200, 29)))
            {
                throw new InvalidDataException("The FFVII Chocobo snapshot requires its matching field departure and persistent parameters.");
            }
        }
        if (Process.GlobalCommand == Ff7GlobalCommand.Minigame && (World is not null || Battle is not null || Process.Transition is not null || Process.GlobalRequestId is not long minigameId || Process.Receipts.Count(receipt => receipt.Request.Id == minigameId && receipt.Request.Command is FieldMinigameCommand && !receipt.Reply.Completed && Vm.PendingRequests?.Contains(receipt.Request) == true) != 1))
        {
            throw new InvalidDataException("The FFVII minigame departure requires its matching unfinished field request.");
        }
        if (Battle is not null)
        {
            int initialFormation = Battle.InitialFormationId ?? Battle.FormationId;
            bool hasOwner = World is { } world
                ? world.BattleState?.Pending is { } occurrence && occurrence.Id == Battle.RequestId && occurrence.Formation == initialFormation
                : Process.GlobalCommand == Ff7GlobalCommand.Battle && Process.GlobalRequestId == Battle.RequestId && Process.Receipts.Any(receipt => receipt.Request.Id == Battle.RequestId && receipt.Request.Command is FieldBattleCommand command && command.Formation == initialFormation && !receipt.Reply.Completed);
            if (!hasOwner || Progress.CompletedBattles.Any(receipt => receipt.FieldGeneration == FieldGeneration && receipt.RequestId == Battle.RequestId) || Progress.WorldBattleResults.Any(receipt => receipt.FieldGeneration == FieldGeneration && receipt.RequestId == Battle.RequestId) || Progress.FieldBattleResults?.Any(receipt => receipt.FieldGeneration == FieldGeneration && receipt.RequestId == Battle.RequestId) == true)
            {
                throw new InvalidDataException("The FFVII battle snapshot requires its matching unfinished encounter owner.");
            }
        }
        if (World?.BattleState?.Pending is { } pending && (Progress.CompletedBattles.Any(receipt => receipt.FieldGeneration == FieldGeneration && receipt.RequestId == pending.Id) || Progress.WorldBattleResults.Any(receipt => receipt.FieldGeneration == FieldGeneration && receipt.RequestId == pending.Id) || Progress.FieldBattleResults?.Any(receipt => receipt.FieldGeneration == FieldGeneration && receipt.RequestId == pending.Id) == true))
        {
            throw new InvalidDataException("An FFVII world encounter has already been settled.");
        }
        if (Battle is { } battle)
        {
            Ff7BattleSession.ValidateGuestVitalsSnapshot(battle);
        }
        AudioPresentation?.Validate();
        AutoPlay?.Validate();
        if (EventCoverage is not null)
        {
            AutoPlayEventCoverageLedger.Validate(EventCoverage);
        }
        if (World is not null && (TickContinuation is not null || World.WorldId is not (0 or 2 or 3) || World.EntrySelector is < 0 or > 65535 || World.Vm is null))
        {
            throw new InvalidDataException("FFVII world continuation conflicts with its field scheduler or resource identity.");
        }
        if ((TickContinuation is null) != (Vm.CycleCursor is null) || TickContinuation is not null && (TickContinuation.Input is null || TickContinuation.Input != Vm.Input))
        {
            throw new InvalidDataException("A partial FFVII field tick requires matching scheduler and latched-input ownership.");
        }
        if (TickContinuation?.ScriptReturns is { } returns && (returns.Length > 4096 || returns.Any(value => value is null || value.Entity < 0 || value.Entity >= Vm.Entities.Length || value.Priority is < 0 or >= 7 || value.ProgramCounter is < 0 or > 65535 || value.Tick != Vm.Tick)))
        {
            throw new InvalidDataException("A partial FFVII field tick has corrupt native script-return observations.");
        }
    }
}

public sealed record Ff7GuestBattleSettlementCharacter(int StoryCharacter, int OriginRow, ushort SettledHp, string DormantCharacterHash)
{
    internal bool IsValid => StoryCharacter is >= 0 and <= 8 && OriginRow is >= 0 and <= 10 && SettledHp <= 9999 && IsHash(DormantCharacterHash);

    internal static bool IsHash(string hash) => hash is { Length: 64 } && hash.All(Uri.IsHexDigit);
}

public sealed record Ff7GuestBattleSettlementReceipt(Guid EncounterId, long FieldGeneration, long RequestId, int FormationId, int StoryCharacter, int OriginRow, string SourceFf8Hash, string SettledFf8Hash, ushort SettledHp, string DormantCharacterHash)
{
    public Ff7BattleOutcome Outcome { get; init; } = Ff7BattleOutcome.Victory;
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public Ff7GuestBattleSettlementCharacter[]? AdditionalGuests { get; init; }

    public IReadOnlyList<Ff7GuestBattleSettlementCharacter> GetGuests() => [new(StoryCharacter, OriginRow, SettledHp, DormantCharacterHash), .. AdditionalGuests ?? []];

    internal bool IsValid
    {
        get
        {
            IReadOnlyList<Ff7GuestBattleSettlementCharacter> guests = GetGuests();
            return EncounterId != Guid.Empty && FieldGeneration >= 0 && RequestId > 0 && FormationId is >= 0 and <= 1023
                && Ff7GuestBattleSettlementCharacter.IsHash(SourceFf8Hash) && Ff7GuestBattleSettlementCharacter.IsHash(SettledFf8Hash)
                && (AdditionalGuests is null or { Length: 1 or 2 }) && guests.All(guest => guest is { IsValid: true })
                && guests.Select(guest => guest.StoryCharacter).Distinct().Count() == guests.Count && guests.Select(guest => guest.OriginRow).Distinct().Count() == guests.Count;
        }
    }
}

/// <summary>The inactive FFVIII payload retains its own codec and required execution contract.</summary>
public sealed record CombinedSessionSave
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public Ff7EnemyIntegrationContext? EnemyIntegration { get; init; }
    public const string FormatIdentifier = "memoria-crossover-session";
    public string Format { get; init; } = FormatIdentifier;
    public int Version { get; init; } = 1;
    public SessionGame ActiveGame { get; init; }
    public byte[]? Ff8Payload { get; init; }
    public string? Ff8PayloadFormat { get; init; }
    public Ff7SessionSave? Ff7 { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public byte[]? Ff9Payload { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool ImportedSource { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public bool? TurnBasedBattle { get; init; }
    public CharacterAppearanceMapping[] Mappings { get; init; } = [];

    public CharacterAppearanceMapping[] MappingsFor(SessionGame host, SessionGame? origin = null)
    {
        if (Mappings.Length == 0 || Array.TrueForAll(Mappings, Matches))
        {
            return Mappings;
        }
        return Array.FindAll(Mappings, Matches);

        bool Matches(CharacterAppearanceMapping mapping) => mapping.StoryGame == host && (origin is null || mapping.AppearanceGame == origin);
    }

    [JsonIgnore]
    public CharacterAppearanceMapping[] Ff8GuestsInFf7 => MappingsFor(SessionGame.Ff7, SessionGame.Ff8);

    public bool HasWorld(SessionGame game) => game switch
    {
        SessionGame.Ff7 => Ff7 is not null,
        SessionGame.Ff8 => Ff8Payload is { Length: > 0 },
        SessionGame.Ff9 => Ff9Payload is { Length: > 0 },
        _ => false
    };
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public Dictionary<int, string>? CharacterNameOverrides { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public Dictionary<int, string>? Ff8CharacterNameOverrides { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public Dictionary<int, string>? Ff9CharacterNameOverrides { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public Ff7GuestBattleSettlementReceipt[]? GuestBattleSettlements { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public ImmutableDictionary<int, decimal>? GuestExperienceRemainders { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public ImmutableDictionary<int, decimal>? GuardianExperienceRemainders { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public ImmutableDictionary<string, decimal>? AdditionalGuardianExperienceRemainders { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public Ff7MixedCombatBinding? MixedCombat { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public Ff7MixedCombatBinding[]? MixedCombatBindings { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public byte[]? MixedBattlePayload { get; init; }

    public IReadOnlyList<Ff7MixedCombatBinding> GetMixedCombatBindings() => MixedCombatBindings ?? (MixedCombat is { } binding ? [binding] : []);

    public string? CharacterNameOverride(SessionGame host, int storyCharacter) => host switch
    {
        SessionGame.Ff7 => CharacterNameOverrides?.GetValueOrDefault(storyCharacter),
        SessionGame.Ff8 => Ff8CharacterNameOverrides?.GetValueOrDefault(storyCharacter),
        SessionGame.Ff9 => Ff9CharacterNameOverrides?.GetValueOrDefault(storyCharacter),
        _ => throw new ArgumentOutOfRangeException(nameof(host))
    };

    public void ValidateCharacterNameOverrides()
    {
        static bool Invalid(Dictionary<int, string>? names, SessionGame host)
        {
            return names?.Any(pair => (uint)pair.Key >= WorldRoster.Count(host) || string.IsNullOrWhiteSpace(pair.Value) || pair.Value != pair.Value.Trim() || pair.Value.Any(char.IsControl) || System.Globalization.StringInfo.ParseCombiningCharacters(pair.Value).Length > 20) == true;
        }
        if (Invalid(CharacterNameOverrides, SessionGame.Ff7) || Invalid(Ff8CharacterNameOverrides, SessionGame.Ff8) || Invalid(Ff9CharacterNameOverrides, SessionGame.Ff9))
        {
            throw new InvalidDataException("Crossover character presentation names require supported story identities and one through twenty text elements.");
        }
    }

    public void Validate()
    {
        if (EnemyIntegration is { } integration && !Enum.IsDefined(integration.Preference))
        {
            throw new InvalidDataException("Invalid FFVII enemy integration preference.");
        }
        if (Format != FormatIdentifier || Version is not (1 or 2) || !Enum.IsDefined(ActiveGame) || Mappings is null)
        {
            throw new InvalidDataException("Unsupported crossover save envelope.");
        }
        if (!HasWorld(ActiveGame) || Ff9Payload is { Length: 0 } || Ff8Payload is { Length: 0 } || Ff8Payload is not null && string.IsNullOrWhiteSpace(Ff8PayloadFormat))
        {
            throw new InvalidDataException("The active game or stored FFVIII codec is missing from the crossover save.");
        }
        WorldRoster.Validate(Mappings, allowLegacyDuplicates: Version == 1);
        ValidateCharacterNameOverrides();
        if (GuestExperienceRemainders?.Any(pair => pair.Key is < 0 or > 10 || pair.Value is <= 0 or >= 1) == true)
        {
            throw new InvalidDataException("A guest experience remainder must be a fraction of one point for an FFVIII character.");
        }
        if (GuardianExperienceRemainders?.Any(pair => pair.Key is < 0 or > 15 || pair.Value is <= 0 or >= 1) == true ||
            AdditionalGuardianExperienceRemainders?.Any(pair => string.IsNullOrWhiteSpace(pair.Key) || pair.Value is <= 0 or >= 1) == true)
        {
            throw new InvalidDataException("A Guardian Force experience remainder must be a fraction of one point for an FFVIII Guardian Force.");
        }
        IReadOnlyList<Ff7MixedCombatBinding> mixed = GetMixedCombatBindings();
        if (MixedCombatBindings is not null && (MixedCombat is not null || MixedCombatBindings.Length is < 2 or > 3)
            || mixed.Count > 0 && (Ff8Payload is not { Length: > 0 } || mixed.Any(binding => binding is not { StoryCharacter: >= 0 and <= 8, OriginCharacter: >= 0 and <= 10, RulesVersion: 1 })
            || mixed.Select(binding => binding.StoryCharacter).Distinct().Count() != mixed.Count || mixed.Select(binding => binding.OriginCharacter).Distinct().Count() != mixed.Count))
        {
            throw new InvalidDataException("Mixed combat requires an explicit supported origin character and suspended save.");
        }
        Ff7?.Validate();
        IReadOnlyList<Ff7BattleGuestSlotState> slots = Ff7?.Battle?.GetGuestSlotStates() ?? [];
        if ((MixedBattlePayload is { Length: > 0 } || slots.Count > 1) && (slots.Count == 0 || mixed.Count != slots.Count || slots.Any(slot => !mixed.Contains(new(slot.Binding.StoryCharacter, slot.Binding.OriginCharacter)))))
        {
            throw new InvalidDataException("A mixed action payload requires its active native host battle and matching explicit bindings.");
        }
        if (GuestBattleSettlements is { } settlements && (Ff7 is null || Ff8Payload is not { Length: > 0 } || !ValidGuestSettlementHistory(Ff7, settlements)))
        {
            throw new InvalidDataException("Combined guest settlements require unique encounter identities and matching committed host battle results.");
        }
    }

    public CombinedSessionSave RestoreLegacyFieldBattleResults()
    {
        Validate();
        if (Ff7 is null || GuestBattleSettlements is not { Length: > 0 } guests)
        {
            return this;
        }
        List<Ff7FieldBattleResultReceipt> results = [.. (Ff7.Progress.FieldBattleResults ?? [])];
        int count = results.Count;
        foreach (Ff7GuestBattleSettlementReceipt guest in guests)
        {
            if (guest.Outcome is not (Ff7BattleOutcome.Escaped or Ff7BattleOutcome.Defeat) || guest.FieldGeneration != Ff7.FieldGeneration || results.Any(result => result.FieldGeneration == guest.FieldGeneration && result.RequestId == guest.RequestId) || Ff7.Progress.WorldBattleResults.Any(result => result.FieldGeneration == guest.FieldGeneration && result.RequestId == guest.RequestId))
            {
                continue;
            }
            if (Ff7.Process.Receipts.Any(host => host.Request.Id == guest.RequestId && host.Request.Command is FieldBattleCommand command && command.Formation == guest.FormationId && host.Reply.Completed))
            {
                results.Add(new(guest.FieldGeneration, guest.RequestId, guest.FormationId, guest.Outcome));
            }
        }
        if (results.Count == count)
        {
            return this;
        }
        CombinedSessionSave restored = this with { Ff7 = Ff7 with { Progress = Ff7.Progress with { FieldBattleResults = results.ToArray() } } };
        restored.Validate();
        return restored;
    }

    private static bool ValidGuestSettlementHistory(Ff7SessionSave host, Ff7GuestBattleSettlementReceipt[] settlements)
    {
        HashSet<(long Generation, long Request, ushort Formation)>? victories = null;
        Dictionary<(long Generation, long Request), Ff7FieldBattleResultReceipt>? fieldResults = null;
        HashSet<(long Generation, long Request, int Formation, Ff7BattleOutcome Outcome)>? worldResults = null;
        HashSet<Guid> encounters = [];
        HashSet<(long Generation, long Request)> requests = [];
        foreach (Ff7GuestBattleSettlementReceipt receipt in settlements)
        {
            if (receipt is null || !receipt.IsValid || !encounters.Add(receipt.EncounterId) || !requests.Add((receipt.FieldGeneration, receipt.RequestId)))
            {
                return false;
            }
            if (receipt.Outcome == Ff7BattleOutcome.Victory)
            {
                victories ??= host.Progress.CompletedBattles.Select(result => (result.FieldGeneration, result.RequestId, result.Formation)).ToHashSet();
                if (!victories.Contains((receipt.FieldGeneration, receipt.RequestId, checked((ushort)receipt.FormationId))))
                {
                    return false;
                }
                continue;
            }
            if (receipt.Outcome is not (Ff7BattleOutcome.Escaped or Ff7BattleOutcome.Defeat))
            {
                return false;
            }
            fieldResults ??= (host.Progress.FieldBattleResults ?? []).ToDictionary(result => (result.FieldGeneration, result.RequestId));
            if (fieldResults.TryGetValue((receipt.FieldGeneration, receipt.RequestId), out Ff7FieldBattleResultReceipt? field))
            {
                if (field.Formation != receipt.FormationId || field.Outcome != receipt.Outcome)
                {
                    return false;
                }
                continue;
            }
            worldResults ??= host.Progress.WorldBattleResults.Select(result => (result.FieldGeneration, result.RequestId, result.Formation, result.Outcome)).ToHashSet();
            if (!worldResults.Contains((receipt.FieldGeneration, receipt.RequestId, receipt.FormationId, receipt.Outcome)) && !ValidLegacyGuestSettlementHost(host, receipt))
            {
                return false;
            }
        }
        return true;
    }

    private static bool ValidLegacyGuestSettlementHost(Ff7SessionSave host, Ff7GuestBattleSettlementReceipt receipt)
    {
        if (host.FieldGeneration > receipt.FieldGeneration)
        {
            return true;
        }
        if (host.FieldGeneration == receipt.FieldGeneration && host.Process.Receipts.Any(result => result.Request.Id == receipt.RequestId && result.Request.Command is FieldBattleCommand command && command.Formation == receipt.FormationId && result.Reply.Completed))
        {
            return true;
        }
        if (receipt.Outcome != Ff7BattleOutcome.Defeat || host.FieldGeneration != receipt.FieldGeneration || host.Battle is not { Outcome: Ff7BattleOutcome.Defeat } battle || battle.RequestId != receipt.RequestId || battle.FormationId != receipt.FormationId)
        {
            return false;
        }
        IReadOnlyList<Ff7BattleGuestSlotState> slots = battle.GetGuestSlotStates();
        IReadOnlyList<Ff7GuestBattleSettlementCharacter> guests = receipt.GetGuests();
        return slots.Count == guests.Count && slots.All(slot => slot.Binding.EncounterId == receipt.EncounterId && slot.Binding.SourcePayloadSha256 == receipt.SourceFf8Hash && guests.Any(guest => guest.StoryCharacter == slot.Binding.StoryCharacter && guest.OriginRow == slot.Binding.OriginRow));
    }
}

public static class CombinedSessionCodec
{
    private static readonly byte[] Signature = "MEMORIA-CROSSOVER\0"u8.ToArray();
    private const int MaximumPayloadBytes = 64 * 1024 * 1024;
    private static readonly JsonSerializerOptions ValueOptions = new() { Converters = { new JsonStringEnumConverter() } };
    private static readonly JsonSerializerOptions PackedValueOptions = new(ValueOptions)
    {
        Converters = { new Ff7PackedAutoplayHistory.ReceiptConverter() },
        TypeInfoResolver = new DefaultJsonTypeInfoResolver { Modifiers = { UsePackedAutoplayReceipts } }
    };
    private static readonly JsonSerializerOptions Options = WithDeferredSnapshots(ValueOptions);
    private static readonly JsonSerializerOptions PackedOptions = WithDeferredSnapshots(PackedValueOptions);

    private sealed record PackedSave([property: JsonRequired] CombinedSessionSave Session, [property: JsonRequired] Ff7PackedAutoplayHistory History);

    private static JsonSerializerOptions WithDeferredSnapshots(JsonSerializerOptions valueOptions)
    {
        // Register on the options so an absent snapshot need not configure its entire JSON graph.
        return new(valueOptions)
        {
            Converters =
            {
                new DeferredJsonConverter<Ff7BattleSnapshot>(valueOptions),
                new DeferredJsonConverter<Ff7WorldProcess>(valueOptions),
                new DeferredJsonConverter<Ff7AutoPlayState>(valueOptions)
            }
        };
    }

    private static void UsePackedAutoplayReceipts(JsonTypeInfo info)
    {
        if (info.Type == typeof(AutoPlayEventCoverage<Ff7AutoPlayDeferral>))
        {
            info.Properties.Single(property => property.Name == nameof(AutoPlayEventCoverage<Ff7AutoPlayDeferral>.UnavailableAttempts)).ShouldSerialize = static (_, _) => false;
        }
    }

    public static bool HasSignature(Stream source)
    {
        ArgumentNullException.ThrowIfNull(source);
        if (!source.CanSeek)
        {
            throw new ArgumentException("Save signature detection requires a seekable stream.", nameof(source));
        }
        long original = source.Position;
        try
        {
            Span<byte> signature = stackalloc byte[Signature.Length];
            return source.ReadAtLeast(signature, signature.Length, false) == signature.Length && signature.SequenceEqual(Signature);
        }
        finally
        {
            source.Position = original;
        }
    }

    public static void Write(Stream destination, CombinedSessionSave save)
    {
        ArgumentNullException.ThrowIfNull(destination);
        ArgumentNullException.ThrowIfNull(save);
        if (save.Version == 1 && (save.Ff9Payload != null || save.ImportedSource || save.Mappings?.Any(mapping => mapping != null && (mapping.StoryGame != SessionGame.Ff7 || mapping.AppearanceGame != SessionGame.Ff8)) == true))
        {
            // Older readers must not silently discard a world when they resave the active game.
            save = save with { Version = 2 };
        }
        save.Validate();
        Ff7PackedAutoplayHistory? history = Ff7PackedAutoplayHistory.Capture(save.Ff7?.AutoPlay);
        byte[] payload = history is null ? JsonSerializer.SerializeToUtf8Bytes(save, Options) : JsonSerializer.SerializeToUtf8Bytes(new PackedSave(save, history), PackedOptions);
        if (payload.Length > MaximumPayloadBytes)
        {
            throw new InvalidDataException("The crossover save exceeds the supported payload limit.");
        }
        using BinaryWriter writer = new(destination, Encoding.UTF8, true);
        writer.Write(Signature);
        // The negative length marks the compact variant of the same checksummed container.
        writer.Write(history is null ? payload.Length : -payload.Length);
        writer.Write(SHA256.HashData(payload));
        using BrotliStream compressed = new(destination, CompressionLevel.Optimal, true);
        compressed.Write(payload);
    }

    public static CombinedSessionSave Read(Stream source)
    {
        ArgumentNullException.ThrowIfNull(source);
        try
        {
            using BinaryReader reader = new(source, Encoding.UTF8, true);
            if (!reader.ReadBytes(Signature.Length).AsSpan().SequenceEqual(Signature))
            {
                throw new InvalidDataException("The file is not a crossover session save.");
            }
            int storedLength = reader.ReadInt32();
            if (storedLength == 0 || storedLength is < -MaximumPayloadBytes or > MaximumPayloadBytes)
            {
                throw new InvalidDataException("The crossover save payload length is invalid.");
            }
            bool packed = storedLength < 0;
            int length = Math.Abs(storedLength);
            byte[] hash = reader.ReadBytes(32);
            byte[] payload = new byte[length];
            using BrotliStream compressed = new(source, CompressionMode.Decompress, true);
            compressed.ReadExactly(payload);
            if (compressed.ReadByte() != -1 || !CryptographicOperations.FixedTimeEquals(SHA256.HashData(payload), hash))
            {
                throw new InvalidDataException("The crossover save payload is corrupt.");
            }
            CombinedSessionSave save;
            if (packed)
            {
                PackedSave document = JsonSerializer.Deserialize<PackedSave>(payload, PackedOptions) ?? throw new InvalidDataException("The compact crossover save is empty.");
                save = document.Session ?? throw new InvalidDataException("The compact crossover save has no session.");
                Ff7PackedAutoplayHistory history = document.History ?? throw new InvalidDataException("The compact crossover save has no autoplay history.");
                history.Restore(save.Ff7?.AutoPlay);
            }
            else
            {
                save = JsonSerializer.Deserialize<CombinedSessionSave>(payload, Options) ?? throw new InvalidDataException("The crossover save is empty.");
            }
            return save.RestoreLegacyFieldBattleResults();
        }
        catch (Exception exception) when (exception is EndOfStreamException or JsonException or InvalidOperationException)
        {
            throw new InvalidDataException("The crossover save is truncated or malformed.", exception);
        }
    }

    public static void Save(string path, CombinedSessionSave save)
    {
        ArgumentNullException.ThrowIfNull(save);
        if (save.Ff7 is { } ff7 && (ff7.Battle is not null || ff7.Process?.GlobalCommand == Ff7GlobalCommand.Battle))
        {
            throw new InvalidOperationException("Finish the current FFVII battle before saving.");
        }
        string fullPath = Path.GetFullPath(path);
        Directory.CreateDirectory(Path.GetDirectoryName(fullPath)!);
        string temporary = fullPath + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            using (FileStream destination = new(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                Write(destination, save);
                destination.Flush(true);
            }
            using (FileStream verification = File.OpenRead(temporary))
            {
                Read(verification);
            }
            File.Move(temporary, fullPath, true);
        }
        finally
        {
            if (File.Exists(temporary))
            {
                File.Delete(temporary);
            }
        }
    }
}
