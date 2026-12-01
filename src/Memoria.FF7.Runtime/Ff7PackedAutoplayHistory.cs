using System.Text.Json;
using System.Text.Json.Serialization;
using Memoria.AutoPlay;

namespace Memoria.FF7.Runtime;

/// <summary>Save-only representation of ordered refusal receipts. The live planner owns independent event lists.</summary>
internal sealed record Ff7PackedAutoplayHistory([property: JsonRequired] string[] Strings, [property: JsonRequired] Ff7PackedAutoplayHistory.EventHistory[] Events)
{
    private const int MaximumExpandedBytes = 128 * 1024 * 1024;
    private const int ReceiptOverhead = 64;

    internal sealed record EventHistory([property: JsonRequired] int Visit, [property: JsonRequired] int Event, [property: JsonRequired] Receipt[] Receipts);
    internal readonly record struct Receipt(int Source, int Destination, int Guard, int Fingerprint, int Target);

    internal static Ff7PackedAutoplayHistory? Capture(Ff7AutoPlayState? state)
    {
        if (state is null)
        {
            return null;
        }
        Dictionary<string, int> indices = new(StringComparer.Ordinal);
        List<string> strings = [];
        List<EventHistory> histories = [];
        long expandedBytes = 0;
        for (int visit = 0; visit < state.Coverage.Visits.Count; visit++)
        {
            List<AutoPlayEventCoverage<Ff7AutoPlayDeferral>> events = state.Coverage.Visits[visit].Events;
            for (int index = 0; index < events.Count; index++)
            {
                List<AutoPlayUnavailableAttempt> attempts = events[index].UnavailableAttempts;
                if (attempts.Count == 0)
                {
                    continue;
                }
                if (attempts.Count > (MaximumExpandedBytes - expandedBytes) / ReceiptOverhead)
                {
                    return null;
                }
                Receipt[] receipts = new Receipt[attempts.Count];
                for (int row = 0; row < receipts.Length; row++)
                {
                    AutoPlayUnavailableAttempt receipt = attempts[row];
                    if (receipt?.SourceConditionSignature is null || receipt.DestinationVisitKey is null || receipt.GuardKey is null || receipt.GuardFingerprint is null)
                    {
                        throw new InvalidDataException("An autoplay receipt is missing required source or guard data.");
                    }
                    expandedBytes += ReceiptOverhead + StringBytes(receipt.SourceConditionSignature) + StringBytes(receipt.DestinationVisitKey) + StringBytes(receipt.GuardKey) + StringBytes(receipt.GuardFingerprint) + StringBytes(receipt.TargetId);
                    if (expandedBytes > MaximumExpandedBytes)
                    {
                        return null;
                    }
                    receipts[row] = new(Intern(receipt.SourceConditionSignature), Intern(receipt.DestinationVisitKey), Intern(receipt.GuardKey), Intern(receipt.GuardFingerprint), receipt.TargetId is null ? -1 : Intern(receipt.TargetId));
                }
                histories.Add(new(visit, index, receipts));
            }
        }
        return histories.Count == 0 ? null : new(strings.ToArray(), histories.ToArray());

        int Intern(string value)
        {
            if (!indices.TryGetValue(value, out int index))
            {
                index = strings.Count;
                indices.Add(value, index);
                strings.Add(value);
            }
            return index;
        }
    }

    internal void Restore(Ff7AutoPlayState? state)
    {
        if (state?.Coverage?.Visits is not { } visits || Strings is null || Events is not { Length: > 0 } || Strings.Any(value => value is null) || visits.Any(visit => visit?.Events is null || visit.Events.Any(item => item?.UnavailableAttempts is not { Count: 0 })))
        {
            throw new InvalidDataException("Invalid compact autoplay receipt storage.");
        }
        long expandedBytes = 0;
        (int Visit, int Event) previous = (-1, -1);
        foreach (EventHistory history in Events)
        {
            if (history is null || (uint)history.Visit >= (uint)visits.Count || (uint)history.Event >= (uint)visits[history.Visit].Events.Count || (history.Visit, history.Event).CompareTo(previous) <= 0 || history.Receipts is not { Length: > 0 })
            {
                throw new InvalidDataException("Invalid compact autoplay event ownership.");
            }
            previous = (history.Visit, history.Event);
            ValidateReceipts(history.Receipts, ref expandedBytes);
        }
        foreach (EventHistory history in Events)
        {
            var receipts = new List<AutoPlayUnavailableAttempt>(history.Receipts.Length);
            foreach (Receipt row in history.Receipts)
            {
                receipts.Add(new(Strings[row.Source], Strings[row.Destination], Strings[row.Guard], Strings[row.Fingerprint], row.Target == -1 ? null : Strings[row.Target]));
            }
            visits[history.Visit].Events[history.Event].UnavailableAttempts = receipts;
        }
    }

    private void ValidateReceipts(Receipt[] receipts, ref long expandedBytes)
    {
        foreach (Receipt row in receipts)
        {
            if ((uint)row.Source >= (uint)Strings.Length || (uint)row.Destination >= (uint)Strings.Length || (uint)row.Guard >= (uint)Strings.Length || (uint)row.Fingerprint >= (uint)Strings.Length || row.Target != -1 && (uint)row.Target >= (uint)Strings.Length)
            {
                throw new InvalidDataException("Invalid compact autoplay string reference.");
            }
            expandedBytes += ReceiptOverhead + StringBytes(Strings[row.Source]) + StringBytes(Strings[row.Destination]) + StringBytes(Strings[row.Guard]) + StringBytes(Strings[row.Fingerprint]) + (row.Target == -1 ? 0 : StringBytes(Strings[row.Target]));
            if (expandedBytes > MaximumExpandedBytes)
            {
                throw new InvalidDataException("The compact autoplay receipts exceed the expanded storage limit.");
            }
        }
    }

    private static long StringBytes(string? value) => (long)(value?.Length ?? 0) * sizeof(char);

    internal sealed class ReceiptConverter : JsonConverter<Receipt>
    {
        public override Receipt Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
        {
            if (reader.TokenType != JsonTokenType.StartArray)
            {
                throw new JsonException("Expected a compact autoplay receipt.");
            }
            Receipt receipt = new(ReadIndex(ref reader), ReadIndex(ref reader), ReadIndex(ref reader), ReadIndex(ref reader), ReadIndex(ref reader));
            if (!reader.Read() || reader.TokenType != JsonTokenType.EndArray)
            {
                throw new JsonException("Invalid compact autoplay receipt length.");
            }
            return receipt;
        }

        public override void Write(Utf8JsonWriter writer, Receipt value, JsonSerializerOptions options)
        {
            writer.WriteStartArray();
            writer.WriteNumberValue(value.Source);
            writer.WriteNumberValue(value.Destination);
            writer.WriteNumberValue(value.Guard);
            writer.WriteNumberValue(value.Fingerprint);
            writer.WriteNumberValue(value.Target);
            writer.WriteEndArray();
        }

        private static int ReadIndex(ref Utf8JsonReader reader)
        {
            if (!reader.Read() || reader.TokenType != JsonTokenType.Number || !reader.TryGetInt32(out int index))
            {
                throw new JsonException("Invalid compact autoplay receipt index.");
            }
            return index;
        }
    }
}
