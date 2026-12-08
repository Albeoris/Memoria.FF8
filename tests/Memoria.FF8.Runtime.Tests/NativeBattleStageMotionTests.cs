using System.Buffers.Binary;
using System.Collections.Immutable;
using System.Text.Json;

namespace Memoria.FF8.Runtime.Tests;

public sealed class NativeBattleStageMotionTests
{
    private static readonly NativeBattleStageMotion Motion = new(4, 4, 1, 64, 10, 11, 60, 4, 2, 0x2400);

    [Fact]
    public void TextureFramesUseSixteenStepsAndWrapAtCountPlusOne()
    {
        byte[] source = new byte[32];
        Word(0, 2);
        Word(4, 100);
        Word(6, 20);
        Word(8, 8);
        Word(10, 2);
        source[12] = 2;
        source[13] = 3;
        Word(14, 12);
        Word(16, 200);
        Word(18, 30);
        Word(20, 300);
        Word(22, 40);
        NativeBattleStageTextureStep held = NativeBattleStageTextureMotion.Advance50CB20(source.ToImmutableArray(), 0, Motion);
        Assert.Empty(held.Copies);
        NativeBattleStageTextureStep next = NativeBattleStageTextureMotion.Advance50CB20(held.Source, 0, Motion, advanceDisplacedStrip: false);
        Assert.Equal(new NativeBattleTextureCopy(300, 296, 8, 2, 100, 276), Assert.Single(next.Copies));
        Word(14, 47);
        NativeBattleStageTextureStep wrapped = NativeBattleStageTextureMotion.Advance50CB20(source.ToImmutableArray(), 0, Motion);
        Assert.Equal((ushort)2, BinaryPrimitives.ReadUInt16LittleEndian(wrapped.Source.AsSpan(14, 2)));
        Assert.Equal(new NativeBattleTextureCopy(200, 286, 8, 2, 100, 276), Assert.Single(wrapped.Copies));

        void Word(int offset, ushort value) => BinaryPrimitives.WriteUInt16LittleEndian(source.AsSpan(offset), value);
    }

    [Fact]
    public void DisplacedStripCopiesOnlyDuringLogicPulse()
    {
        byte[] source = new byte[16];
        Word(0, 2);
        Word(4, 100);
        Word(6, 20);
        Word(8, 8);
        Word(10, 2);
        source[13] = 3;
        ImmutableArray<byte> original = source.ToImmutableArray();
        NativeBattleStageTextureStep held = NativeBattleStageTextureMotion.Advance50CB20(original, 0, Motion, advanceDisplacedStrip: false);
        Assert.Equal(original, held.Source);
        Assert.Empty(held.Copies);
        Assert.Equal(new[] { new NativeBattleTextureCopy(100, 276, 8, 2, 100, 273), new NativeBattleTextureCopy(100, 273, 8, 3, 100, 275) }, NativeBattleStageTextureMotion.Advance50CB20(held.Source, 0, Motion).Copies);

        void Word(int offset, ushort value) => BinaryPrimitives.WriteUInt16LittleEndian(source.AsSpan(offset), value);
    }

    [Fact]
    public void Stage19SamplesBitOneOfTheIncrementedCounter()
    {
        NativeBattleStageSpecializedState state = NativeBattleStageSpecializedState.FromColdProcess();
        short[] shakes = new short[5];
        for (int callback = 0; callback < shakes.Length; callback++)
        {
            NativeBattleStageSpecializedStep step = NativeBattleStageSpecialized.Advance(state, 0x519FC0, 1, 0, 0, 0, NoGlobal, NoCrt, Motion);
            shakes[callback] = step.CameraShake;
            state = step.State;
        }
        Assert.Equal(new short[] { -1, 0, 0, -1, -1 }, shakes);
    }

    [Theory]
    [InlineData(0x518440u)]
    [InlineData(0x518290u)]
    [InlineData(0x5180C0u)]
    public void PulseStagesUseTheirOwnSixtyFourStepAngle(uint callback)
    {
        NativeBattleStageSpecializedStep first = NativeBattleStageSpecialized.Advance(NativeBattleStageSpecializedState.FromColdProcess(), callback, 1, 0, 0, 0, NoGlobal, NoCrt, Motion);
        Assert.Equal(2048, first.Overlay!.Cue);
        NativeBattleStageSpecializedStep second = NativeBattleStageSpecialized.Advance(first.State, callback, 1, 0, 0, 0, NoGlobal, NoCrt, Motion);
        Assert.Equal((NativeBattleCameraMath.Sine(64) + 4096) / 2, second.Overlay!.Cue);
    }

    [Theory]
    [InlineData(false, -1)]
    [InlineData(true, -2)]
    public void BothBossStagesKeepEachShakeForTwoAvailableCallbacksAndResumeMidPhase(bool strips, short negative)
    {
        NativeBattleStage37State city = new() { Hp = 2048, Pulse = strips ? 0 : 1, Strips = strips ? 1 : 0 };
        NativeBattleFinalStage142State final = NativeBattleFinalStage142State.FromColdProcess() with { TargetRatio = 2048, TransitionA = strips ? 0 : 1, TransitionB = strips ? 1 : 0 };
        NativeBattleStageState stage = NativeBattleStageState.FromColdProcess();
        short[] expected = [negative, negative, 1, 1];
        for (int frame = 0; frame < 12; frame++)
        {
            NativeBattleStage37Step stage37 = NativeBattleStage37.Advance518F50(city, 1, 0, 0, Motion);
            NativeBattleFinalStage142Step stage142 = NativeBattleFinalStage142.Advance(final, stage, 1, 0, 0, Motion);
            Assert.Equal(expected[frame % expected.Length], stage37.CameraShake);
            Assert.Equal(expected[frame % expected.Length], stage142.CameraShake);
            Assert.Equal(Math.Max(0, 10 - frame), stage37.State.FadeRemaining);
            Assert.Equal(Math.Max(0, 10 - frame), stage142.State.FlashCountdown);
            Assert.Equal(Math.Min(10, frame + 2), strips ? stage37.State.Strips : stage37.State.Pulse);
            Assert.Equal(Math.Min(10, frame + 2), strips ? stage142.State.TransitionB : stage142.State.TransitionA);
            if (frame == 1)
            {
                Assert.Equal(205, stage37.Draws[0].Intensity);
                Assert.Equal(205, stage142.Commands.First(command => command.Kind == NativeBattleFinalStage142CommandKind.Overlay).X);
                Assert.Equal(stage37.State, NativeBattleStage37.Advance518F50(stage37.State, 0, 0, 0, Motion).State);
            }
            city = JsonSerializer.Deserialize<NativeBattleStage37State>(JsonSerializer.Serialize(stage37.State))!;
            final = NativeBattleTestSnapshots.RestoreJson<NativeBattleFinalStage142State>(NativeBattleTestSnapshots.Json(stage142.State))!;
        }
    }

    [Fact]
    public void WindStagesShareOneGustRiseDrawAndPreserveMagnitudeAndSignDraws()
    {
        static Queue<uint> Samples() => new([89, 119, 767]);
        Queue<uint> globals = Samples();
        int signs = 0;
        int Sign()
        {
            Assert.Empty(globals);
            signs++;
            return 0x3FFF;
        }
        NativeBattleStageSpecializedStep stage92 = NativeBattleStageSpecialized.Advance(NativeBattleStageSpecializedState.FromColdProcess(), 0x5156D0, 0, 0, 0, 0, globals.Dequeue, Sign, Motion);
        Assert.Equal((89, 119, 239, -1023), (stage92.State.Delay92, stage92.State.Rise92, stage92.State.Countdown92, stage92.State.Magnitude92));
        globals = Samples();
        NativeBattleStage137Step stage137 = NativeBattleStage137.Advance50DFF0(new() { Deforming = false }, 1, 0, 0, 0, 0, 0, new(100, 200, 300), globals.Dequeue, Sign, Motion);
        Assert.Equal((89, 119, 239, -1023), (stage137.State.WaveDelay, stage137.State.WaveRise, stage137.State.WaveCounter, stage137.State.WaveAmplitude));
        Assert.Equal(2, signs);
        NativeBattleStage137Step next = NativeBattleStage137.Advance50DFF0(stage137.State, 1, 0, 0, 0, 0, 0, new(100, 200, 300), NoGlobal, NoCrt, Motion);
        int sine = NativeBattleCameraMath.Sine(4);
        Assert.Equal(new NativeBattleVector((short)(100 + ((2000 * sine) >> 12)), (short)(200 + ((-500 * sine) >> 12)), 300), next.CameraEye);
        NativeBattleStageSpecializedStep middle = NativeBattleStageSpecialized.Advance(stage92.State with { Delay92 = 0, Countdown92 = 120 }, 0x5156D0, 1, 0, 0, 0, NoGlobal, NoCrt, Motion);
        Assert.Equal((short)-1023, middle.RotationSpeed);
        Assert.Equal(119, middle.State.Countdown92);
    }

    [Fact]
    public void Stage137KeepsTheOriginalLightningTimerAndUsesThePostIncrementPhaseBit()
    {
        NativeBattleStage137State state = new() { ShakePeriod = 3, ShakeAmplitude = 7 };
        int globalDraws = 0;
        short[] expected = [0, 7, 7, 0, 0, 14];
        for (int frame = 0; frame < expected.Length; frame++)
        {
            NativeBattleStage137Step step = NativeBattleStage137.Advance50DFF0(state, 1, 0, 0, 0, 0, 0, default, () =>
            {
                globalDraws++;
                return 59;
            }, NoCrt, Motion);
            Assert.Equal(expected[frame], step.CameraShake);
            Assert.Equal(frame == 5 ? 1 : 0, globalDraws);
            state = step.State;
        }
        Assert.Equal(59, state.ShakePeriod);
    }

    [Theory]
    [InlineData(0, 18)]
    [InlineData(1024, 16)]
    [InlineData(3072, 20)]
    public void Stage137VertexDeformationKeepsTheExactFixedPointBias(int phase, short expectedY)
    {
        NativeBattleRawMesh mesh = new([new(new(0, 20, 100), 0), new(new(0, 0, 100), 0)], []);
        NativeBattleRawMesh result = NativeBattleStage137.Deform50E120(mesh, phase, Motion);
        Assert.Equal(expectedY, result.Vertices[0].Position.Y);
        Assert.Equal((short)0, result.Vertices[1].Position.Y);
    }

    private static uint NoGlobal() => throw new InvalidOperationException("The callback should not draw a global sample.");
    private static int NoCrt() => throw new InvalidOperationException("The callback should not draw a CRT sample.");
}
