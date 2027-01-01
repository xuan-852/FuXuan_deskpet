using System;
using System.Linq;
using System.Reflection;
using Next.Contracts;
using Next.Runtime;
using static Next.Contracts.EvidenceStatus;

namespace Next.Tests;

internal static class EvidenceChecks
{
    public static void Run(Action<string, Action> test, Assembly[] plugins)
    {
        RuntimeGraph Compile(string name, string? omit = null)
        {
            var links = new[] { "decision", "witness" }.Where(p => p != omit)
                .Select(p => new LinkSpec($"{name}.{p}", $"gate.{p}")).ToArray();
            var profile = new Profile(4, [new("evidence.witnessed", "gate", 1),
                new("checks.evidence", name, 1)], links);
            return RuntimeGraph.Compile(profile, plugins.Append(typeof(EvidenceChecks).Assembly).ToArray());
        }

        foreach (var port in new[] { "decision", "witness" })
            test($"Evidence requires a producer for {port}", () =>
            {
                try { using var graph = Compile("normal", port); }
                catch (ArgumentException ex) when (ex.Message.Contains($"gate.{port}", StringComparison.Ordinal))
                { return; }
                throw new InvalidOperationException($"Missing {port} compiled.");
            });

        void Case(string name, params EvidenceStatus[] expected) => test($"Evidence {name}", () =>
        {
            using var graph = Compile(name);
            ActivityReceipt previous = default;
            foreach (var status in expected.Prepend(Absent))
            {
                graph.Step();
                var frame = graph.LastPublications();
                var actual = frame.Select(p => p.Value).OfType<ActivityFrame>().Single().Prior;
                ActivityReceipt payload = status switch
                {
                    Accepted => previous,
                    Pending => new() { Ticket = previous.Ticket, Status = ReceiptStatus.Pending },
                    Control => new() { Ticket = previous.Ticket, Status = previous.Status },
                    _ => default
                };
                if (actual != new CheckedReceipt(payload, status))
                    throw new InvalidOperationException($"Tick {graph.NextTick - 1} expected {status}, got {actual.Status}, ticket {actual.Receipt.Ticket}.");
                previous = frame.Select(p => p.Value).OfType<ActivityWitness>().SingleOrDefault().Receipt;
            }
        });

        Case("normal", Accepted, Accepted);
        Case("witness_gap", Accepted, Absent, Accepted);
        Case("decision_gap", Accepted, Absent, Accepted);
        Case("old_ticket", TicketMismatch);
        Case("inactive", TicketMismatch);
        Case("revoked", Revoked);
        Case("resident", Accepted, OwnerMismatch, Accepted);
        Case("epoch", Accepted, OwnerMismatch, Accepted);
        Case("foreign_witness", OwnerMismatch);
        Case("gone", TargetGone);
        Case("changed", TargetGone);
        Case("forged_target", TargetGone);
        Case("lost_work", WorkshopGone);
        Case("changed_work", WorkshopGone);
        Case("forged_work", WorkshopGone);
        Case("completed_work", Accepted);
        Case("repeat_gain", Accepted, EvidenceStatus.Duplicate, Accepted);
        Case("rollback", Accepted, Accepted, OldGeneration, Accepted);
        Case("catchup", Unseen, Accepted);
        Case("poison", Invalid, Accepted);
        Case("stale_cancel", Accepted, OldGeneration, Accepted);
        Case("no_pose", Unseen);
        Case("wrong_dispatch", Unseen);
        Case("wrong_publish", Unseen);
        Case("pending", Pending, Accepted);
        Case("unpublished", Pending, Accepted);
        Case("interrupted", Control);
        Case("withheld", Control);
        foreach (var name in new[] { "before", "future", "expired", "no_clock", "same_time" })
            Case(name, OutOfOrder);
        foreach (var name in new[] { "nan", "overflow", "negative", "infinite", "contradiction", "unknown" })
            Case(name, Invalid);
    }
}

// Output events belong to this interval. Only the following sample can consume them.
[Export("checks.evidence")]
public sealed class EvidenceSource : Component
{
    private readonly Output<ActivitySample> _sample;
    private readonly Output<ActivityDecision> _prior;
    private readonly Output<ActivityWitness> _witness;

    public EvidenceSource()
    {
        _sample = Out<ActivitySample>("sample", "/local/activity");
        _prior = Out<ActivityDecision>("decision");
        _witness = Out<ActivityWitness>("witness");
    }

    public override void Tick(long tick)
    {
        double now = 10 + (double)tick / TickHz;
        bool switched = tick >= 2 && Instance is "resident" or "epoch";
        long resident = switched && Instance == "resident" ? 2 : 1;
        long epoch = switched && Instance == "epoch" ? 9 : 8;
        long work = Instance.EndsWith("_work", StringComparison.Ordinal) ? 42 : 0;
        long target = work == 0 ? 12 : 0;
        var input = new ActivityInput { Now = now, Epoch = epoch, Allowed = true,
            CanObserve = target > 0, Target = target, WorkshopId = work };
        if (tick == 1)
            switch (Instance)
            {
                case "revoked": input.Revoked = true; break;
                case "gone": input.CanObserve = false; break;
                case "changed": input.Target++; break;
                case "lost_work": input.WorkshopId = 0; break;
                case "changed_work": input.WorkshopId++; break;
                case "expired": input.Now += .01; break;
                case "same_time": input.Now -= .25; break;
            }
        _sample.Write(new ActivitySample(resident, 17, input, tick == 1 && Instance == "unpublished"));
        var choice = new ActivityChoice { Active = Instance != "inactive", Authoritative = true,
            Continuous = true, Ticket = 7, Target = target, Id = work == 0 ? "observe" : "starlight" };
        if (Instance != "decision_gap" || tick != 1)
            _prior.Write(new ActivityDecision(resident, epoch, now, work, choice, default, default));
        if (Instance == "witness_gap" && tick == 1) return;

        int generation = switched ? 1 : Instance == "rollback" && tick % 2 == 1 ? 5 : 4;
        long sequence = switched ? tick - 1 : Instance == "repeat_gain" && tick == 1 ? 1 : tick + 1;
        var receipt = new ActivityReceipt { Ticket = 7, Progress = .5f, Information = .1f };
        if (tick == 0)
            switch (Instance)
            {
                case "old_ticket": receipt.Ticket--; break;
                case "foreign_witness": resident++; break;
                case "forged_target": target++; break;
                case "forged_work": work++; break;
                case "completed_work": receipt.Progress = 1; receipt.Finished = true; break;
                case "before": now -= .01; break;
                case "future": now += .26; break;
                case "no_clock": now = double.NaN; break;
                case "nan": receipt.Progress = float.NaN; break;
                case "overflow": receipt.Information = 1.01f; break;
                case "negative": receipt.Recovery = -.01f; break;
                case "infinite": receipt.Relief = float.PositiveInfinity; break;
                case "contradiction": receipt.Failed = receipt.Finished = true; break;
                case "unknown": receipt.Status = (ReceiptStatus)77; break;
                case "pending": receipt.Status = ReceiptStatus.Pending; break;
                case "interrupted": receipt.Status = ReceiptStatus.Interrupted; break;
                case "withheld": receipt.Status = ReceiptStatus.Withheld; break;
            }
        if (Instance == "poison" && tick == 0)
        {
            receipt.Progress = float.NaN;
            generation = 999;
            sequence = 999;
        }
        if (Instance == "stale_cancel" && tick == 1)
        {
            receipt.Status = ReceiptStatus.Interrupted;
            generation = 3;
        }
        if (receipt.Status != ReceiptStatus.Measured) receipt.Finished = receipt.Failed = true;
        bool lag = tick == 0 && Instance is "catchup" or "pending" or "unpublished";
        bool shown = !lag && Instance is not ("interrupted" or "withheld" or "no_pose");
        _witness.Write(new ActivityWitness(resident, epoch, sequence, target, work, now,
            Instance == "wrong_dispatch" ? generation - 1 : generation, generation,
            lag || Instance == "wrong_publish" ? generation - 1 : generation, shown, receipt));
    }
}
