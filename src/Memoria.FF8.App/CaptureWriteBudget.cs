namespace Memoria.FF8;

internal sealed class CaptureWriteBudget(long remaining)
{
    internal long Remaining { get; private set; } = Math.Max(0, remaining);
    internal bool Exhausted { get; private set; }

    internal void Reserve(long bytes)
    {
        if (bytes > Remaining)
        {
            Exhausted = true;
            throw new IOException("The checkpoint write exceeds the remaining capture byte budget.");
        }
        Remaining -= bytes;
    }

    internal Stream Limit(Stream stream) => new LimitedStream(stream, this);

    private sealed class LimitedStream(Stream stream, CaptureWriteBudget budget) : Stream
    {
        public override bool CanRead => stream.CanRead;
        public override bool CanSeek => stream.CanSeek;
        public override bool CanWrite => stream.CanWrite;
        public override long Length => stream.Length;
        public override long Position
        {
            get => stream.Position;
            set => stream.Position = value;
        }

        public override void Flush() => stream.Flush();
        public override int Read(byte[] buffer, int offset, int count) => stream.Read(buffer, offset, count);
        public override int Read(Span<byte> buffer) => stream.Read(buffer);
        public override long Seek(long offset, SeekOrigin origin) => stream.Seek(offset, origin);
        public override void SetLength(long value)
        {
            budget.Reserve(Math.Max(0, value - Length));
            stream.SetLength(value);
        }

        public override void Write(byte[] buffer, int offset, int count) => Write(buffer.AsSpan(offset, count));

        public override void Write(ReadOnlySpan<byte> buffer)
        {
            budget.Reserve(Math.Max(0, checked(Position + buffer.Length) - Length));
            stream.Write(buffer);
        }
    }
}
