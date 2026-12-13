using System.Security.Cryptography;
using System.Text;
using Memoria.FF8.Events;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.Events.Tests;

internal static partial class Program
{
    private static void PersistentPredicateOperationContract()
    {
        GameSession session = new(new GameState());
        EventEngine engine = new(session);
        foreach ((string opcode, int width, int expected) in new (string, int, int)[] { ("PSHM_B", 1, 255), ("PSHSM_B", 1, -1), ("PSHM_W", 2, 65535), ("PSHSM_W", 2, -1), ("PSHM_L", 4, -1), ("PSHSM_L", 4, -1) })
        {
            NativePersistentPredicateRead read = new(opcode, 512, width);
            session.SetEventMemory(NativeEventMemory.Empty.Write(512, width, NativeScalarValue.Exact(-1)));
            for (int repeat = 0; repeat < 3; repeat++)
            {
                Require(engine.ReadPersistentPredicateValue(read) == expected, "Repeated predicate read changed native width or sign.");
                string identity = $"native-persistent-predicate-v2|party:{string.Join(',', engine.Scene.Party)}|dream:{(session.CharacterVitals is { } vitals ? vitals.DreamEnabled ? "1" : "0" : "?")}|{opcode}:512/{width}={expected}";
                string fingerprint = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(identity)));
                Require(engine.ReadPersistentPredicateFingerprint([read, read]) == fingerprint && engine.ReadPersistentSurveyFingerprint([read]) == fingerprint, "Repeated predicate read changed canonical fingerprint bytes or duplicate handling.");
            }
            session.SetEventMemory(NativeEventMemory.Empty.Write(512, width, NativeScalarValue.Exact(37)));
            Require(engine.ReadPersistentPredicateValue(read) == 37, "Decoded predicate syntax cached a measured value.");
            session.SetEventMemory(NativeEventMemory.Empty);
            Require(engine.ReadPersistentPredicateValue(read) is null && engine.ReadPersistentPredicateFingerprint([read]) is null && engine.ReadPersistentSurveyFingerprint([read]) is not null, "Cached syntax bypassed missing representation or changed survey unknown handling.");
        }
        foreach (NativePersistentPredicateRead read in new NativePersistentPredicateRead[] { new("PSHM_B", -1, 1), new("PSHM_B", 65535, 1), new("PSHM_W", 1023, 2), new("PSHM_B", 512, 2), new("POPM_B", 512, 1), new("PSHM_B", 87, 1), new("PSHM_B", 103, 1), new("FOREIGN_READ", 512, 1) })
        {
            Require(engine.ReadPersistentPredicateValue(read) is null, "Invalid or foreign predicate descriptor became executable.");
        }
        NativePersistentPredicateRead generic = new("PSHM_W", 256, 2);
        session.SetEventMemory(NativeEventMemory.Empty.Write(256, 2, NativeScalarValue.Exact(41)));
        Require(engine.ReadPersistentPredicateValue(generic) == 41, "Generic predicate fixture was not represented.");
        session.Restore(new GameState { WorldEntryMemory = NativeWorldEntryMemory.CreateNewGame() });
        Require(engine.ReadPersistentPredicateValue(generic) == 0, "Cached syntax retained the old generic memory owner instead of the current canonical owner.");
        for (int address = 2048; address < 2448; address++)
        {
            session.SetEventMemory(session.EventMemory.Write(address, 1, NativeScalarValue.Exact(address)));
            Require(engine.ReadPersistentPredicateValue(new("PSHM_B", address, 1)) == (byte)address, "Bounded predicate syntax capacity changed a later native read.");
        }
        session.SetEventMemory(session.EventMemory.Write(2447, 1, NativeScalarValue.Exact(91)));
        Require(engine.ReadPersistentPredicateValue(new("PSHM_B", 2447, 1)) == 91, "Uncached capacity overflow retained a stale value.");
        PersistentSurveyPassContract();
    }

    private static void PersistentSurveyPassContract()
    {
        GameSession session = new(new GameState { EventMemory = NativeEventMemory.Empty.Write(512, 1, NativeScalarValue.Exact(37)).Write(513, 1, NativeScalarValue.Exact(41)) });
        EventEngine engine = new(session);
        NativePersistentPredicateRead[] reads = [new("PSHM_B", 512, 1)];
        string? before = engine.ReadPersistentSurveyFingerprint(reads);
        Func<IReadOnlyList<NativePersistentPredicateRead>, string?>? escaped = null;
        engine.ReadPersistentSurveyPass(read =>
        {
            escaped = read;
            Require(read(reads) == before && read([new("PSHM_B", 512, 1)]) == before, "Structurally identical read sets changed their fingerprint.");
            List<NativePersistentPredicateRead> mutable = [reads[0]];
            Require(read(mutable) == before, "A mutable descriptor list changed its first sample.");
            mutable[0] = new("PSHM_B", 513, 1);
            Require(read(mutable) == engine.ReadPersistentSurveyFingerprint(mutable), "A caller-owned descriptor list mutated a cached key.");
            session.SetEventMemory(session.EventMemory.Write(512, 1, NativeScalarValue.Exact(91)));
            Require(read(reads) == engine.ReadPersistentSurveyFingerprint(reads) && read(reads) != before, "A real owner update reused the preceding sample.");
            string? beforeParty = read(reads);
            engine.Scene.Party.Add(2);
            Require(read(reads) == engine.ReadPersistentSurveyFingerprint(reads) && read(reads) != beforeParty, "A changed native party reused the preceding sample.");
            Require(read([new("PSHM_B", 514, 1)]) is not null && read([new("PSHM_B", 87, 1)]) is null, "Mixed unrepresented and rejected reads changed survey behavior.");
            return 0;
        });
        session.SetEventMemory(session.EventMemory.Write(512, 1, NativeScalarValue.Exact(73)));
        Require(engine.ReadPersistentSurveyPass(read => read(reads)) == engine.ReadPersistentSurveyFingerprint(reads), "A later pass retained native values from the previous callback.");
        try
        {
            escaped!(reads);
            throw new InvalidOperationException("A survey evaluator escaped its synchronous lifetime.");
        }
        catch (ObjectDisposedException)
        {
        }
        Require(ObserveForeignPredicateProvider(false, false) == ObserveForeignPredicateProvider(true, false), "Survey sampling reordered a stateful external provider.");
        Require(ObserveForeignPredicateProvider(false, true) == ObserveForeignPredicateProvider(true, true), "Survey sampling changed an external provider exception or evaluated a later read.");
    }

    private static string ObserveForeignPredicateProvider(bool sampled, bool fail)
    {
        CountingPredicateServices services = new(fail);
        EventEngine engine = new(services);
        List<string?> fingerprints = [];
        string? Observe(Func<IReadOnlyList<NativePersistentPredicateRead>, string?> read)
        {
            fingerprints.Add(read([new("PSHM_B", 512, 1)]));
            fingerprints.Add(read([new("PSHM_B", 512, 1)]));
            return null;
        }
        string outcome = "complete";
        try
        {
            if (sampled)
            {
                engine.ReadPersistentSurveyPass(Observe);
            }
            else
            {
                Observe(engine.ReadPersistentSurveyFingerprint);
            }
        }
        catch (InvalidDataException error)
        {
            outcome = error.Message;
        }
        return $"{services.Reads}:{outcome}:{string.Join(',', fingerprints)}";
    }

    private sealed class CountingPredicateServices(bool fail) : IEventServices
    {
        public int Reads { get; private set; }
        public bool CanStoreEventMemory => true;
        public NativeEventMemory EventMemory
        {
            get
            {
                Reads++;
                if (fail && Reads == 3)
                {
                    throw new InvalidDataException("ordered provider failure");
                }
                return NativeEventMemory.Empty.Write(512, 1, NativeScalarValue.Exact(Reads));
            }
        }
        public bool IsMoviePlaying => false;
        public void RequestMovie(int movieId)
        {
            throw new NotSupportedException();
        }
        public void RequestField(int fieldId, int gatewayId)
        {
            throw new NotSupportedException();
        }
        public void ShowDialog(string text)
        {
        }
    }

}
