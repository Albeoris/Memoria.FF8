using System.Buffers.Binary;
using System.Security.Cryptography;
using Albeoris.Games.FF8.Jsm;
using Memoria.FF8.Assets;
using Memoria.FF8.Events;
using Memoria.FF8.Runtime;
using static Albeoris.Games.FF8.Jsm.Jsm.Opcode;

namespace Memoria.FF8.App.Tests;

public sealed class AutoPlayPurchaseChoiceTests(ITestOutputHelper log)
{
    [Theory]
    [Trait("Category", "GameplayRegression")]
    [InlineData(0, 0, 123)]
    [InlineData(2, 0, 3000)]
    [InlineData(5, 1, 812)]
    public void PriceDebitAndPositiveAnswerBelongToTheSameBranch(int first, int compared, int price)
    {
        (JsmProgram program, int prompt) = Program(first, compared, price, "valid");
        AutoPlayPurchaseChoice proof = Assert.IsType<AutoPlayPurchaseChoice>(AutoPlayPurchaseChoice.Read(program, 0, 0, prompt, 22, first, first + 1));
        Assert.Equal(price, proof.Price);
        Assert.Equal(first + compared, proof.Selection);
        Assert.Equal(first + 1 - compared, proof.Decline);
        Assert.Equal(new NativePersistentPredicateRead("PSHM_B", 661, 1), proof.Predicate);
        Assert.Equal(32, proof.Mask);
    }

    [Theory]
    [Trait("Category", "GameplayRegression")]
    [InlineData("wrong-bank")]
    [InlineData("wrong-comparison")]
    [InlineData("different-price")]
    [InlineData("extra-effect")]
    [InlineData("extra-write")]
    [InlineData("wrong-flag")]
    [InlineData("failure-debit")]
    [InlineData("interior-entry")]
    public void UnownedOrAmbiguousPurchasesAreRejected(string scenario)
    {
        (JsmProgram program, int prompt) = Program(2, 0, 3000, scenario);
        Assert.Null(AutoPlayPurchaseChoice.Read(program, 0, 0, prompt, 22, 2, 3));
    }

    [Fact]
    public void SelectedStationProgramOwnsItsActualFirstRowPriceDebitAndBit()
    {
        using GameAssets assets = new(TestResources.GameDirectory);
        JsmProgram program = JsmProgram.Read(assets.ReadFieldProgram(127));
        AutoPlayPurchaseChoice proof = Assert.IsType<AutoPlayPurchaseChoice>(AutoPlayPurchaseChoice.Read(program, 11, 68, 639, 22, 2, 3));
        Assert.Equal(3000, proof.Price);
        Assert.Equal(2, proof.Selection);
        Assert.Equal(3, proof.Decline);
        Assert.Equal(661, proof.Predicate.Address);
        Assert.Equal(32, proof.Mask);
    }

    [Theory]
    [InlineData(3000, 0, false, false, 1)]
    [InlineData(4000, 0, false, false, 3)]
    [InlineData(4000, 16, false, false, 3)]
    [InlineData(3000, 8, false, false, 0)]
    [InlineData(3000, 0, true, false, 0)]
    [InlineData(3000, 0, false, true, 0)]
    [InlineData(2500, 0, false, false, 0)]
    [InlineData(100000000, 0, false, false, 0)]
    public void SalaryForecastUsesNativeEligibilityPositivePayAndFinitePeriods(int price, uint flags, bool dream, bool zeroPay, int periods)
    {
        using GameAssets assets = new(TestResources.GameDirectory);
        NativeSalaryTable table = assets.ReadNativeSalaryTable();
        if (zeroPay)
        {
            table = table with { Entries = System.Collections.Immutable.ImmutableArray.CreateRange(Enumerable.Repeat((ushort)0, table.Entries.Length)) };
        }
        GameState state = GameSession.CreateColdProcess().State with
        {
            Economy = assets.ReadNewGameEconomy() with { Gil = 2500 },
            CharacterVitals = assets.ReadNewGameCharacterVitals() with { DreamEnabled = dream },
            SeeD = NativeSeeDState.CreateNewGame() with { RankPoints = 100, SalaryMovementCounter = 18827, SalaryTable = table },
            WorldControls = NativeWorldControlState.CreateNewGame() with { EventFlags104 = flags }
        };
        string before = System.Text.Json.JsonSerializer.Serialize(state);
        AutoPlayPurchaseSalaryPlan? plan = AutoPlayController.ForecastPurchaseSalary(state, table, price);
        if (periods == 0)
        {
            Assert.Null(plan);
        }
        else
        {
            Assert.NotNull(plan);
            Assert.Equal(periods, plan.Payments);
            Assert.Equal((ulong)NativeSalaryCalculator.MovementPeriod * (ulong)periods - 18827, plan.MovementUnits);
        }
        Assert.Equal(before, System.Text.Json.JsonSerializer.Serialize(state));
    }

    [Theory]
    [InlineData(0, 102, 0, true)]
    [InlineData(32, 102, 0, false)]
    [InlineData(0, 103, 0, false)]
    [InlineData(0, 103, 1, true)]
    public void NativeRequesterEligibilityIncludesItsPreviousFieldAndProspectiveTemporaryWrite(int flags, int previousField, int local, bool eligible)
    {
        using GameAssets assets = new(TestResources.GameDirectory);
        JsmProgram program = JsmProgram.Read(assets.ReadFieldProgram(127));
        EventScript caller = program.Objects[16].Scripts.Single(script => script.Id == 92);
        int? Read(int index) => program.Operations[index].Parameter switch
        {
            661 => flags,
            84 => previousField,
            1029 => local,
            _ => null
        };
        Assert.Equal(eligible, GameWorld.IsAutoPlayPurchaseRequestEligible(program, caller, 1171, Read));
    }

    [Theory]
    [Trait("Category", "GameplayRegression")]
    [InlineData("valid", true)]
    [InlineData("wrong-bank", false)]
    [InlineData("extra-effect", false)]
    [InlineData("different-local", false)]
    [InlineData("interior-entry", false)]
    [InlineData("truncated", false)]
    public void RequesterProofRequiresOwnedGatesAndOnlyItsNativeLocalAssignment(string scenario, bool accepted)
    {
        List<(Jsm.Opcode Opcode, int Parameter)> code =
        [
            (LBL, 0), (PSHM_B, 661), (PSHN_L, 32), (CAL, 12), (PSHN_L, 0), (CAL, 6), (JPF, 19),
            (PSHM_W, scenario == "wrong-bank" ? 76 : 84), (PSHN_L, 102), (CAL, 6), (JPF, scenario == "interior-entry" ? 4 : 3),
            (PSHN_L, 1), (POPM_B, scenario == "different-local" ? 1030 : 1029), (PSHM_B, 1029), (PSHN_L, 1), (CAL, 6), (JPF, 9),
            (UCOFF, 0), (scenario == "extra-effect" ? ADDITEM : IDLOCK, 5), (IDLOCK, 3), (IDLOCK, 4), (PSHN_L, 5), (PSHN_L, 68), (REQEW, 11), (UCON, 0), (RET, 8)
        ];
        if (scenario == "truncated")
        {
            code = [(LBL, 0), (RET, 8)];
        }
        JsmProgram program = Encode(code);
        Assert.Equal(accepted, AutoPlayPurchaseRequestEligibility.Read(program, program.Objects[0].Scripts[0], 23).HasValue);
    }

    [Fact]
    public void UnaffordableRecordedPurchaseEarnsSalaryThenPaysAndReachesFirstBoardingConsumer()
    {
        string source = Environment.GetEnvironmentVariable("MEMORIA_FF8_PURCHASE_SOURCE") ?? TestResources.FixturePath("App.Tests.AutoPlayPurchaseChoiceTests.1");
        Assert.SkipUnless(File.Exists(source), "Select an original stopped controller checkpoint.");
        byte[] sourceHash = SHA256.HashData(File.ReadAllBytes(source));
        string sourceDirectory = Path.GetDirectoryName(Path.GetFullPath(source))!;
        AutoPlayRunState sourceState = System.Text.Json.JsonSerializer.Deserialize<AutoPlayRunState>(AutoPlayCampaignStore.ReadManifest(source).Json, AutoPlayController.JsonOptions)!;
        string[] dependencies = AutoPlayController.CaptureDependencies(sourceState).ToArray();
        HashSet<string> blocks = AutoPlayCheckpointStore.VerifyCollectionCheckpoints(sourceDirectory, dependencies, null, holdVerifiedFiles: false, TestContext.Current.CancellationToken);
        Dictionary<string, byte[]> sourceFiles = dependencies.Select(name => Path.Combine(sourceDirectory, name))
            .Concat(blocks.Select(name => Path.Combine(sourceDirectory, AutoPlayCheckpointStore.BlockDirectoryName, name)))
            .Distinct(StringComparer.OrdinalIgnoreCase).ToDictionary(path => path, path => SHA256.HashData(File.ReadAllBytes(path)), StringComparer.OrdinalIgnoreCase);
        DirectoryInfo output = Directory.CreateTempSubdirectory("memoria-purchase-");
        try
        {
            string directory = TestResources.GameDirectory;
            string mods = Path.Combine(output.FullName, "mods");
            Directory.CreateDirectory(mods);
            using GameResourceHost resources = new(directory, watch: false, modLocations: new(mods, [mods], mods, mods));
            using GameAssets assets = new(directory, resources: resources.Resources, modelOverrides: resources);
            GameSession session = new(GameWorld.CreateColdProcess(directory).State);
            GameWorld? world = null;
            List<ScriptCommand> payments = [];
            GameWorld World()
            {
                if (world is null)
                {
                    world = new(session, directory, sharedAssets: assets, validateWorldPresentation: false);
                    world.Events.CommandExecuted += command =>
                    {
                        if (command.Name == "ADDGIL")
                        {
                            payments.Add(command);
                        }
                    };
                }
                return world;
            }
            void Restore(GameState state)
            {
                world?.Dispose();
                world = null;
                session.Restore(state);
            }
            using AutoPlayController controller = new(session, World, Restore, Path.Combine(output.FullName, "runs")) { StrategicCombat = true, ForwardOnlyDialogue = true, PlayMovies = true };
            try
            {
                controller.ResumeFrom(source);
                World().EnsureField();
                Assert.Equal(127, session.State.FieldId);
                Assert.Equal(2500u, session.State.Economy!.Gil);
                string[] results = session.State.AppliedBattleResultIds;
                NativeItemStock[] items = session.State.Economy.Items.ToArray();
                Assert.Equal(99, results.Length);
                const string key = "127:205:11:68:639:22:2:3";
                Assert.Contains(2, controller.State.Coverage.Choices.Single(item => item.Key == key).CompletedOptions);
                AutoPlayPurchaseChoice proof = Assert.IsType<AutoPlayPurchaseChoice>(World().ReadAutoPlayPurchaseChoice("127:205", "127:line:16"));
                Assert.NotNull(AutoPlayController.ForecastPurchaseSalary(session.State, World().Events.SelectedSalaryTable, proof.Price));
                long proofAllocated = GC.GetAllocatedBytesForCurrentThread();
                long proofStart = System.Diagnostics.Stopwatch.GetTimestamp();
                AutoPlayPurchaseChoice? warm = null;
                for (int probe = 0; probe < 1000; probe++)
                {
                    warm = World().ReadAutoPlayPurchaseChoice("127:205", "127:line:16");
                }
                proofAllocated = GC.GetAllocatedBytesForCurrentThread() - proofAllocated;
                double proofElapsed = System.Diagnostics.Stopwatch.GetElapsedTime(proofStart).TotalMilliseconds;
                Assert.Equal(proof, warm);
                uint highestGil = session.State.Economy.Gil;
                long allocated = GC.GetTotalAllocatedBytes(precise: true);
                System.Diagnostics.Stopwatch clock = System.Diagnostics.Stopwatch.StartNew();
                int ticks = 0;
                for (; ticks < 2048 && session.State.FieldId != 104 && controller.Error is null; ticks++)
                {
                    controller.Advance(1);
                    highestGil = Math.Max(highestGil, session.State.Economy!.Gil);
                }
                clock.Stop();
                log.WriteLine(System.Text.Json.JsonSerializer.Serialize(new { Ticks = ticks, controller.State.Steps, session.State.FieldId, World().Events.Frame, session.State.Economy.Gil, HighestGil = highestGil, Counter = session.State.SeeD!.SalaryMovementCounter, Payments = payments.Select(item => item.Arguments).ToArray(), AllocatedBytes = GC.GetTotalAllocatedBytes(precise: true) - allocated, ElapsedMilliseconds = clock.Elapsed.TotalMilliseconds, WarmProofAllocatedBytesPerCall = proofAllocated / 1000.0, WarmProofMillisecondsPer1000Calls = proofElapsed, SourceFiles = sourceFiles.Count + 1, SourceBytes = sourceFiles.Keys.Sum(path => new FileInfo(path).Length) + new FileInfo(source).Length }));
                Assert.True(controller.Error is null, controller.Error);
                Assert.True(highestGil >= proof.Price, $"Earned gil reached only {highestGil}.");
                Assert.Single(payments);
                Assert.Equal(-proof.Price, payments[0].Arguments[0]);
                Assert.Equal(104, session.State.FieldId);
                Assert.Equal(proof.Mask, session.State.EventMemory.Read(proof.Predicate.Address, 1).RequireExact() & proof.Mask);
                Assert.Contains(2, controller.State.Coverage.Choices.Single(item => item.Key == key).CompletedOptions);
                Assert.Equal(results, session.State.AppliedBattleResultIds);
                Assert.Equal(items, session.State.Economy.Items);
                World().EnsureField();
                controller.Advance(1);
                Assert.Null(controller.Error);
                Assert.Equal(104, World().Events.FieldId);
                Assert.NotNull(World().Events.PlayerActor);
                Assert.Equal(results, session.State.AppliedBattleResultIds);
            }
            finally
            {
                world?.Dispose();
            }
            Assert.Equal(sourceHash, SHA256.HashData(File.ReadAllBytes(source)));
            foreach ((string path, byte[] hash) in sourceFiles)
            {
                Assert.Equal(hash, SHA256.HashData(File.ReadAllBytes(path)));
            }
        }
        finally
        {
            output.Delete(recursive: true);
        }
    }

    private static (JsmProgram Program, int Prompt) Program(int first, int compared, int price, string scenario)
    {
        List<(Jsm.Opcode Opcode, int Parameter)> code = [];
        void Add(Jsm.Opcode opcode, int value = 0) => code.Add((opcode, value));
        Add(LBL);
        if (scenario == "interior-entry")
        {
            Add(JMP);
        }
        foreach (int value in new[] { 0, 22, first, first + 1, first, first + 1, 10, 10 })
        {
            Add(PSHN_L, value);
        }
        int prompt = code.Count;
        Add(AASK, 111);
        Add(PSHI_L);
        Add(PSHN_L, compared);
        Add(CAL, 6);
        int answer = code.Count;
        Add(JPF);
        Add(PSHM_L, scenario == "wrong-bank" ? 76 : 72);
        Add(PSHN_L, price);
        Add(CAL, scenario == "wrong-comparison" ? 11 : 9);
        int affordability = code.Count;
        Add(JPF);
        if (scenario == "failure-debit")
        {
            Add(PSHN_L, 1);
            Add(ADDGIL);
        }
        int failure = code.Count;
        Add(JMP);
        int paid = code.Count;
        Add(PSHN_L, scenario == "different-price" ? price + 1 : price);
        Add(CAL, 5);
        Add(ADDGIL);
        Add(PSHM_B, 661);
        Add(PSHN_L, 32);
        Add(CAL, 13);
        Add(POPM_B, scenario == "wrong-flag" ? 662 : 661);
        if (scenario is "extra-effect" or "extra-write")
        {
            Add(PSHN_L, 1);
            Add(scenario == "extra-effect" ? ADDITEM : POPM_B, 700);
        }
        int tail = code.Count;
        Add(RET, 8);
        code[answer] = (JPF, tail - answer);
        code[affordability] = (JPF, paid - affordability);
        code[failure] = (JMP, tail - failure);
        if (scenario == "interior-entry")
        {
            code[1] = (JMP, paid);
        }
        return (Encode(code), prompt);
    }

    private static JsmProgram Encode(List<(Jsm.Opcode Opcode, int Parameter)> code)
    {
        byte[] bytes = new byte[14 + code.Count * 4];
        bytes[3] = 1;
        BinaryPrimitives.WriteUInt16LittleEndian(bytes.AsSpan(4), 10);
        BinaryPrimitives.WriteUInt16LittleEndian(bytes.AsSpan(6), 14);
        BinaryPrimitives.WriteUInt16LittleEndian(bytes.AsSpan(12), (ushort)code.Count);
        for (int index = 0; index < code.Count; index++)
        {
            var operation = code[index];
            int encoded = (int)operation.Opcode > 0x7F && operation.Parameter == 0 ? (int)operation.Opcode : (int)operation.Opcode << 24 | operation.Parameter & 0xFFFFFF;
            BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(14 + index * 4), encoded);
        }
        return JsmProgram.Read(bytes);
    }
}
