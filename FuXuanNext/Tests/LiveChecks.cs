using System;
using System.Linq;
using System.Reflection;
using Next.Runtime;
using Next.Contracts;
using Next.Host;

namespace Next.Tests;

[Export("check.fail_feed")]
public sealed class FailFeed : Component
{
    public override void Tick(long tick)
    {
        if (tick == 1) throw new TimeoutException();
    }
}

internal static class LiveChecks
{
    private static void Check(bool ok, string why)
    {
        if (!ok) throw new InvalidOperationException(why);
    }

    private static ResidentObservation Sample(double time, long who = 1, long epoch = 1) => new()
    {
        Key = new ObservationKey(who, 47, epoch, time), Valid = true, OnGround = true, Free = true,
        Stable = true, CanUseHands = true, Curiosity = .8f, Target = 55, Attentive = true, Salience = .96f
    };

    private static MotorObservation Seen(ResidentPermit prior) => new()
    {
        Target = prior.Decision.Choice.Target, Epoch = prior.Key.Epoch, Ticket = prior.Decision.Choice.Ticket,
        Result = new ActivityReceipt { Ticket = prior.Decision.Choice.Ticket, Progress = .4f, Information = .2f },
        Admitted = true, Witnessed = true, Requested = 5, Published = 5
    };

    internal static void Run(Action<string, Action> test, Assembly[] libs, Profile sample)
    {
        var p = ResidentProfile.Create("live.facts", "live.project", "live.evidence", "planner.continuous51",
            "live.submit", sample.Components.Where(c => c.Type.StartsWith("ability.", StringComparison.Ordinal)).Select(c => c.Type));
        test("Host source has one owner, one type and no stale value reuse", () =>
        {
            using var g = RuntimeGraph.Compile(p, libs);
            static bool Rejected(Action act) { try { act(); return false; } catch (ArgumentException) { return true; } catch (InvalidOperationException) { return true; } }
            Check(Rejected(() => g.BindSource<int>("/host/observed", _ => 0)), "wrong type");
            Check(Rejected(() => g.BindSource<ActivitySample>("/local/activity", _ => default)), "spoofed source");
            g.BindSource<ResidentObservation>("/host/observed", t => t == 0 ? Sample(0) : null);
            Check(Rejected(() => g.BindSource<ResidentObservation>("/host/observed", t => Sample(t))), "two owners");
            g.Step();
            Check(g.LastPublications().Any(x => x.Value is ResidentPermit), "missing proposal");
            g.Step();
            Check(!g.LastPublications().Any(), "stale publication");
        });

        foreach (var name in new[] { "seen", "unseen", "pending", "foreign", "worker", "lost", "failed", "veto", "stale" })
            test($"Live evidence {name} applies only to the acknowledged interval", () =>
            {
                using var driver = new ResidentController(p, 47, libs);
                var first = driver.Step(Sample(5))!.Value;
                Check(first.Decision.Choice is { Active: true, Target: 55 }, "wrong first decision");
                var f = Sample(5.25);
                f.Motor = Seen(first);
                switch (name)
                {
                    case "unseen": f.Motor.Witnessed = false; break;
                    case "pending": f.GoalPending = true; break;
                    case "foreign": f.Motor.Ticket++; break;
                    case "worker": f.Motor.Published--; break;
                    case "lost": f.Target++; break;
                    case "failed": f.Motor.Result.Failed = true; break;
                    case "veto": f.Motor.Result.Status = ReceiptStatus.Withheld; break;
                    case "stale": f.Key = f.Key with { Now = 6 }; break;
                }
                var second = driver.Step(f)!.Value.Frame.Prior;
                Check((second.Status == EvidenceStatus.Accepted) == (name == "seen"), "accepted wrong evidence");
                Check(second.Receipt.Information == (name == "seen" ? .2f : 0), "unearned benefit");
                if (name == "pending") Check(second.Status == EvidenceStatus.Pending, "lost pending");
            });

        test("Stale samples, duplicates and cold control changes cannot share authorizations", () =>
        {
            using var driver = new ResidentController(p, 47, libs);
            Check(driver.Step(Sample(2))!.Value.Decision.Choice.Active, "no choice");
            Check(driver.Step(Sample(2)) == null && driver.Step(Sample(2.1, 2)) == null, "duplicate");
            Check(!driver.Step(Sample(2, 1, 2))!.Value.Decision.Choice.Active, "same-time epoch lost");
            Check(driver.Step(Sample(2.25)) == null, "old owner admitted");
            var good = Sample(2.5, 1, 2);
            good.Facing = float.NaN;
            Check(driver.Step(good)!.Value.Frame.Sample.Input.Revoked, "invalid measurement");
        });

        test("Failed feed bounded recovery: cooldown, empty first frame, fresh identity, terminal stop", () =>
        {
            var bad = p with { Components = p.Components.Append(new NodeSpec("check.fail_feed","bad",1) { Domain = "feed" }).ToList() };
            using var driver = new ResidentController(bad, 47, libs.Append(typeof(FailFeed).Assembly).ToArray());
            Check(driver.Step(Sample(2)).HasValue, "initial");
            Check(driver.Step(Sample(2.25)) == null && driver.Status == "fault", "fault");
            Check(driver.Step(Sample(2.5)) == null && driver.Status == "cooldown", "retry storm");
            Check(driver.Step(Sample(3.5)) == null && driver.Status == "reset" && driver.Incarnation == 2, "unsafe warm restart");
            Check(driver.Step(Sample(3.6)) == null && driver.Status == "stale", "old identity");
            driver.Step(Sample(4, 2));
            driver.Step(Sample(6.25, 2));
            driver.Step(Sample(7, 3));
            Check(driver.Locked && driver.Restarts == 2 && driver.Step(Sample(120, 3)) == null, "unbounded restart");
        });

        test("Two hours of decisions at 4 Hz recover from repeated interruptions and stale motor reports", () =>
        {
            using var driver = new ResidentController(p, 47, libs);
            int recovered = 0;
            for (int t = 0; t < 28800; t++)
            {
                var f = Sample(t / 4d);
                int phase = t % 120;
                f.Target += t / 120;
                f.Cancel = phase is >= 32 and < 39;
                f.GoalPending = phase is >= 59 and < 70;
                f.Blocked = phase is >= 76 and < 85;
                f.Revoked = phase is >= 90 and < 109;
                var permit = driver.Step(f)!.Value;
                if (f.Cancel || f.Blocked || f.Revoked) Check(!permit.Decision.Choice.Active, "unsafe activity");
                if (phase == 110 && permit.Decision.Choice.Active) recovered++;
            }
            Check(recovered == 240 && driver.Restarts == 0, "silent starvation");
        });
    }
}
