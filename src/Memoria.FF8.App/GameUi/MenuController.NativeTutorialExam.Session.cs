using Memoria.FF8.Assets;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.GameUi;

public sealed partial class MenuController
{
    public void ConnectNativeTutorialExam(NativeTutorialExamCatalog catalog, GameSession session, Func<NativeMenuRules>? readMenuRules = null, Action<NativeMenuRules>? openInformation = null)
    {
        ArgumentNullException.ThrowIfNull(session);
        NativeTutorialExamProgress ReadProgress()
        {
            NativeCharacterVitals? party = session.State.CharacterVitals?.DeepCopy();
            int level = party is null ? 1 : NativeStatDefinitions.Level(party.Records[0].Experience, party.Definitions.Characters[0], party.MaximumCharacterLevel);
            NativeSeeDState? seeD = session.SeeD;
            NativeMenuRules rules = readMenuRules?.Invoke() ?? NativeMenuRules.Original;
            int rank = rules.VisibleSeeDRank(session.State) ?? -1;
            return new NativeTutorialExamProgress(seeD?.TestLevel ?? 0, rank, level, party) { TestLevelDivisor = rules.SeeDExamLevelDivisor };
        }
        void CommitProgress(NativeTutorialExamProgress before, NativeTutorialExamProgress after)
        {
            NativeSeeDState seeD = session.SeeD ?? throw new NotSupportedException("SeeD tests require persistent rank and test progress.");
            NativeTutorialExamProgress current = ReadProgress();
            if (current.PassedTests != before.PassedTests || current.SeeDRank != before.SeeDRank || current.CharacterLevel != before.CharacterLevel || current.TestLevelDivisor != before.TestLevelDivisor)
            {
                throw new InvalidOperationException("SeeD test eligibility changed while answering the questions.");
            }
            // A passed written test sets the next whole rank; rank A leaves its points untouched.
            ushort points = before.SeeDRank == 31 ? seeD.RankPoints : (ushort)Math.Clamp(after.SeeDRank * 100, 100, 3100);
            session.SetSeeD(seeD with { TestLevel = checked((byte)after.PassedTests), RankPoints = points });
        }
        ConnectNativeTutorialExam(catalog, ReadProgress, CommitProgress, () => openInformation?.Invoke(readMenuRules?.Invoke() ?? NativeMenuRules.Original));
    }
}
