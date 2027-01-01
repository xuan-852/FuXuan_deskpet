using System;
using System.IO;
using System.Linq;
using System.Text.Json;
using Next.Contracts;
using Next.Runtime;

namespace Next.Compare;

// Exists only in the comparison executable. Replay begins after the host mapped observations.
// Recorded prior receipts have already passed the Unity-side presentation checks.
[Export("check.capture")]
public sealed class Capture : Component
{
    private readonly Output<ActivityFrame> _frame;
    private StreamReader? _reader;

    public Capture()
    {
        _frame = Out<ActivityFrame>("frame", "/activities/frame");
    }

    private static T ReadComplete<T>(JsonElement row, string key) where T : struct
    {
        var data = row.GetProperty(key);
        var members = typeof(T).GetFields();
        if (data.EnumerateObject().Count() != members.Length || members.Any(m => !data.TryGetProperty(m.Name, out _)))
            throw new InvalidDataException($"Incomplete or unknown fields in {key}.");
        return data.Deserialize<T>(Program.Format);
    }

    public override void Start() => _reader = File.OpenText(Program.CapturePath());
    public override void Stop() => _reader?.Dispose();

    public override void Tick(long tick)
    {
        using var row = JsonDocument.Parse(_reader!.ReadLine() ?? throw new EndOfStreamException());
        var frame = row.RootElement;
        if (frame.GetProperty("seq").GetInt64() != tick + 1 || !frame.GetProperty("spaced").GetBoolean())
            throw new InvalidDataException($"Invalid capture sequence or mode on tick {tick}.");
        var input = ReadComplete<ActivityInput>(frame, "input");
        var receipt = ReadComplete<ActivityReceipt>(frame, "receipt");
        // The archive has no before-step GoalPending bit. Never infer it from a later pose or choice.
        _frame.Write(new ActivityFrame(new ActivitySample(1, frame.GetProperty("seed").GetInt32(), input),
            new CheckedReceipt(receipt, EvidenceStatus.Recorded)));
    }
}

// Deterministic fuzz inputs for identical calls to the two selectors.
// Vary free space, resource use, time, identities, permissions and acknowledgement outcomes.
[Export("check.generated")]
public sealed class Generated : Component
{
    internal const int Residents = 16, Steps = 1024;
    private readonly Output<ActivityFrame> _frame;
    private readonly Input<ActivityDecision> _last;
    private Random _random = new(0);
    private long _work;

    public Generated()
    {
        _frame = Out<ActivityFrame>("frame", "/activities/frame");
        _last = In<ActivityDecision>("last", "/activities/decision", 1, optional: true,
            previous: true, requireSource: true);
    }

    public override void Tick(long tick)
    {
        int turn = (int)(tick % Steps), seed = 31 + 17 * (int)(tick / Steps);
        bool Chance(float p) => _random.NextSingle() < p;
        float Unit() => _random.NextSingle();
        ActivityReceipt receipt = default;
        if (turn == 0) { _work = 0; _random = new Random(seed); }
        else if (_last.TryRead(out var last) && last.Choice.Active)
        {
            _work = last.Workshop;
            var p = _random.Next(100);
            receipt = new ActivityReceipt
            {
                Ticket = last.Choice.Ticket + (Chance(.03f) ? 1 : 0),
                Status = p < 4 ? ReceiptStatus.Pending : p < 7 ? ReceiptStatus.Withheld :
                    p < 10 ? ReceiptStatus.Interrupted : ReceiptStatus.Measured,
                Progress = Unit(), Recovery = Unit() * .004f, Relief = Unit() * .012f,
                Information = Unit() * .01f, Finished = p > 91, Failed = p == 19
            };
        }
        if (Chance(.06f)) _work = 0;
        bool flow = Chance(.18f), free = Chance(.95f), visible = Chance(.4f);
        bool walking = Chance(.08f);
        var input = new ActivityInput
        {
            Now = turn * .25, Epoch = 1 + turn / 191, Target = visible ? 1 + turn / 12 : 0,
            WorkshopId = _work, WorkshopStep = Chance(.11f) ? .45f : 0,
            Allowed = free && !flow, Revoked = Chance(.015f), Stable = !walking && Chance(.96f),
            HandsFree = free && Chance(.84f), CanMove = free && Chance(.6f), CanCreate = free && Chance(.32f),
            CanObserve = free && visible, Flow = flow, Walking = walking, PostureBlocked = Chance(.16f),
            QuietClear51 = free && flow && !visible && !walking, Curiosity = Unit(), RestDrive = Unit(),
            Absorption = Unit(), Load = Unit(), Salience = Unit(), SpaceNeed = Unit()
        };
        _frame.Write(new ActivityFrame(new ActivitySample(1 + tick / Steps, seed, input),
            new CheckedReceipt(receipt, EvidenceStatus.Recorded)));
    }
}
