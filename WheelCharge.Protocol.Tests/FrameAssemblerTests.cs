using WheelCharge.Protocol;
using Xunit;

namespace WheelCharge.Protocol.Tests;

/// <summary>Накопительная сборка кадров из потокового приёма (FrameAssembler.Feed).</summary>
public class FrameAssemblerTests
{
    [Fact]
    public void Feed_FullFrameInOneCall_ReturnsOneFrame()
    {
        var asm = new FrameAssembler();
        var frame = FrameCodec.Build(Cmd.RespValues, new byte[] { 1, 2, 3 });

        var got = asm.Feed(frame);

        Assert.Single(got);
        Assert.Equal(Cmd.RespValues, got[0].Cmd);
        Assert.Equal(new byte[] { 1, 2, 3 }, got[0].Payload);
        Assert.False(got[0].BadChecksum);
    }

    [Fact]
    public void Feed_ByteByByte_AssemblesExactlyOneFrameOnLastByte()
    {
        var asm = new FrameAssembler();
        var frame = FrameCodec.Build(Cmd.GetValues);

        int total = 0;
        for (int i = 0; i < frame.Length - 1; i++)
        {
            var got = asm.Feed(new[] { frame[i] });
            total += got.Count;
        }
        Assert.Equal(0, total);   // кадр ещё не собран

        var last = asm.Feed(new[] { frame[^1] });
        Assert.Single(last);
        Assert.Equal(Cmd.GetValues, last[0].Cmd);
    }

    [Fact]
    public void Feed_TwoFramesInOneChunk_ReturnsBoth()
    {
        var asm = new FrameAssembler();
        var f1 = FrameCodec.Build(Cmd.RespValues, new byte[] { 9 });
        var f2 = FrameCodec.Build(Cmd.RespConfig, new byte[] { 1, 2 });
        var chunk = new byte[f1.Length + f2.Length];
        f1.CopyTo(chunk, 0);
        f2.CopyTo(chunk, f1.Length);

        var got = asm.Feed(chunk);

        Assert.Equal(2, got.Count);
        Assert.Equal(Cmd.RespValues, got[0].Cmd);
        Assert.Equal(Cmd.RespConfig, got[1].Cmd);
    }

    [Fact]
    public void Feed_BadChecksum_FlaggedNotDropped()
    {
        var asm = new FrameAssembler();
        var frame = FrameCodec.Build(0x0C, new byte[] { 1, 2, 3 });
        frame[^1] ^= 0xFF;

        var got = asm.Feed(frame);

        Assert.Single(got);
        Assert.True(got[0].BadChecksum);
    }

    [Fact]
    public void Feed_GarbageByteBeforeFrame_FrameStillReturnedSameCall()
    {
        // мусорный LEN=0 перед целым кадром: кадр не должен ждать следующей порции байт
        var asm = new FrameAssembler();
        var frame = FrameCodec.Build(Cmd.RespValues, new byte[] { 7 });
        var chunk = new byte[1 + frame.Length];
        chunk[0] = 0x00;
        frame.CopyTo(chunk, 1);

        var got = asm.Feed(chunk);

        Assert.Single(got);
        Assert.Equal(Cmd.RespValues, got[0].Cmd);
    }

    [Fact]
    public void Feed_TruncatedLenOneBeforeFrame_FrameStillReturnedSameCall()
    {
        // LEN=1 (нет места под CMD+CHK) — мусор из двух байт, кадр за ним читается сразу
        var asm = new FrameAssembler();
        var frame = FrameCodec.Build(Cmd.RespConfig, new byte[] { 1, 2 });
        var chunk = new byte[2 + frame.Length];
        chunk[0] = 0x01;
        chunk[1] = 0xEE;
        frame.CopyTo(chunk, 2);

        var got = asm.Feed(chunk);

        Assert.Single(got);
        Assert.Equal(Cmd.RespConfig, got[0].Cmd);
    }

    [Fact]
    public void Feed_KeepsStateAcrossCalls_ForSplitFrames()
    {
        var asm = new FrameAssembler();
        var frame = FrameCodec.Build(Cmd.RespConfig, new byte[] { 1, 2, 3, 4, 5 });
        var head = frame[..3];
        var tail = frame[3..];

        Assert.Empty(asm.Feed(head));
        var got = asm.Feed(tail);

        Assert.Single(got);
        Assert.Equal(Cmd.RespConfig, got[0].Cmd);
    }
}
