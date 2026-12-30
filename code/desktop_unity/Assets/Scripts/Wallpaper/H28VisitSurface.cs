using System;
using System.IO;

// Optional private operator preview. There is one frame slot, no seek history.
// A negative sequence brackets replacement. Consumers re-read before presenting.
internal sealed class H28VisitSurface : IDisposable
{
    readonly BinaryWriter writer;
    int counter;
    readonly bool interactive = H28VisitPermit.Interactive;
    public static bool Enabled => Environment.GetEnvironmentVariable("FX_H28_LIVE") == "1" &&
                                  H28VisitPermit.Active(out _);

    public H28VisitSurface(string folder)
    {
        if (!Enabled || !File.Exists(Path.Combine(folder, ".test_mode")) ||
            !File.Exists(Path.Combine(folder, "MANIFEST.json"))) throw new InvalidOperationException();
        writer = new BinaryWriter(new FileStream(Path.Combine(folder, "current.frame"),
            FileMode.CreateNew, FileAccess.Write, FileShare.ReadWrite, 4096, FileOptions.None));
    }

    public void Publish(byte[] pixels, int width, int height, long frame, long sequence, long revision)
    {
        int size = checked(width * height * 4);
        if (size > pixels.Length || width < 1 || height < 1 || width > 4096 || height > 2160)
            throw new InvalidDataException();
        var file = writer.BaseStream;
        file.Position = 0;
        writer.Write(-(++counter));
        writer.Write(width);
        writer.Write(height);
        if (interactive)
        {
            // The input route gets only a clock, never the target's coordinates.
            writer.Write(frame);
            writer.Write(sequence);
            writer.Write(revision);
            writer.Write(DateTime.UtcNow.ToFileTimeUtc());
        }
        writer.Write(pixels, 0, size);
        writer.Flush();
        file.Position = 0;
        writer.Write(counter);
        writer.Flush();
    }

    public void Dispose() => writer.Dispose();
}
