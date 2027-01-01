#nullable enable

using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Next.Contracts;
using Next.Runtime;
using static Next.Contracts.ExitState;

namespace Next.Tests;

internal static class WorkChecks
{
    private static void Require(bool ok, string message)
    {
        if (!ok) throw new InvalidOperationException(message);
    }

    internal static void Run(Action<string, Action> test, Assembly[] plugins, string profiles)
    {
        var libraries = plugins.Append(typeof(WorkChecks).Assembly).ToArray();

        // Exercise both channels and the production scheduler, including missing input ticks.
        WorkResult[] Play(string scenario, int count)
        {
            var profile = new Profile(4, [new("workcheck.reader", "audit", 1),
                new("workspace.priority37", "policy", 1), new("workcheck.source", scenario, 1)], []);
            using var graph = RuntimeGraph.Compile(profile, libraries);
            var results = new List<WorkResult>();
            for (int tick = 0; tick < count; tick++)
            {
                graph.Step();
                var frame = graph.LastPublications();
                if (scenario == "gap" && tick == 2)
                {
                    Require(frame.Length == 0, "Stale request or result replayed through a gap.");
                    continue;
                }
                var request = frame.Select(p => p.Value).OfType<WorkRequest>().Single();
                var response = (WorkResult)frame.Single(p => p.Port == "audit.seen").Value;
                Require(response.Key == request.Key, $"Lost observation identity on {scenario} tick {tick}.");
                Require(response.RequestPixels == 0 || response.Reserved && response.Covered && !response.ClearForWork,
                    $"Unreserved or already clear move on {scenario} tick {tick}.");
                results.Add(response);
            }
            var report = graph.Inspect();
            Require(report.Order.Select(n => n.Spec.Name).SequenceEqual(new[] { scenario, "policy", "audit" }) &&
                report.Order.Skip(1).All(n => n.Inputs.Single().Reads == results.Count &&
                    n.Skipped == count - results.Count), "Wrong ordering or stale input consumption.");
            return results.ToArray();
        }

        test("Workspace requires a settled body outside work, not just a request or an acknowledgement", () =>
        {
            var r = Play("settle", 6);
            Require(r[0] is { Covered: true, Reserved: false, RequestPixels: 0 } &&
                r[1] is { Reserved: true, RequestPixels: 132, Attempts: 0 }, "Unexpected admission threshold.");
            Require(r[2] is { State: Moving, Attempts: 1, Clearing: true, Brake: false } &&
                r[3] is { State: Settling, Covered: false, Brake: true } &&
                r[4].State == Settling, "Moving, braking and settling collapsed into one phase.");
            Require(r.Take(5).All(x => !x.ClearForWork) &&
                r[5] is { State: Cleared, ClearForWork: true, Attempts: 1 }, "Premature or missing clearance.");
        });

        test("Workspace needs fresh evidence and locomotor readiness independently", () =>
        {
            var r = Play("readiness", 4);
            Require(!r[1].Reserved && r[2].Reserved && r.Take(3).All(x => x.RequestPixels == 0) &&
                r[3].RequestPixels == 132, "Stale evidence or unavailable motor admitted.");
        });

        test("Workspace cannot join pointer and native caret evidence into one offer", () =>
        {
            foreach (string source in new[] { "to_caret", "to_pointer" })
            {
                var r = Play(source, 3);
                Require(!r[1].Reserved && r[1].RequestPixels == 0 && r[2].RequestPixels == 132,
                    $"First sample inherited a vote from the other source on {source}.");
            }
        });

        test("Workspace parked pointer fallback waits for renewed evidence", () =>
        {
            var r = Play("parked", 5);
            Require(r.Take(3).All(x => !x.Fallback && !x.Reserved) &&
                r[3] is { Fallback: true, Reserved: true, RequestPixels: 0 } &&
                r[4] is { Fallback: true, RequestPixels: 132 }, "Incorrect fallback or renewal threshold.");
            Require(Play("moved", 5).All(x => !x.Fallback && x.RequestPixels == 0),
                "Pointer movement counted as stationary typing.");
        });

        test("Workspace chooses a route without crossing another protected location", () =>
        {
            Require(Play("other_zone", 2)[1].RequestPixels == -132, "Walked into a parked pointer.");
            Require(Play("narrow", 2)[1] is { Reserved: true, RequestPixels: 0, Brake: true },
                "Invented a path outside measured walking limits.");
            var r = Play("crossing", 2);
            Require(r[0].Brake && !r[1].Brake, "A free endpoint concealed a crossing or blocked a safe path.");
        });

        test("Workspace rejects unsolicited and late acknowledgements", () =>
        {
            var stray = Play("stray", 2);
            var late = Play("late", 3);
            Require(stray[0].Attempts == 0 && stray[1] is { Attempts: 0, RequestPixels: 132 } &&
                late[1].RequestPixels == 132 && late[2] is { Attempts: 0, Brake: true, State: Idle },
                "An unrelated or late acknowledgement started a walk.");
        });

        test("Workspace caps retries while covered and resets only after quiet", () =>
        {
            var r = Play("retry", 17);
            Require(r[2] is { State: Recheck, Attempts: 1 } && r[3].RequestPixels == 0 &&
                r[4].RequestPixels == 132 && r[5] is { State: Blocked, Attempts: 2 }, "Wrong retry sequence.");
            Require(r.Skip(5).Take(9).All(x => x.State == Blocked && x.RequestPixels == 0) &&
                r[14] is { State: Idle, Attempts: 0 } && r[15].RequestPixels == 0 &&
                r[16].RequestPixels == 132 && r.All(x => !x.ClearForWork), "Backoff expired early or never reset.");
        });

        test("Workspace retry window expires without an accepted second walk", () =>
        {
            var r = Play("timeout", 11);
            Require(r[9].State == Recheck && r[10] is { State: Blocked, Attempts: 1, RequestPixels: 0 },
                "Timed out too early or counted a failed offer as a walk.");
        });

        test("Workspace cannot claim clearance from a vanished source or a return into overlap", () =>
        {
            Require(Play("lost", 4)[3] is { State: Lost, Brake: true, ClearForWork: false },
                "Lost caret credited as clearance.");
            Require(Play("returned", 5)[4] is { State: Blocked, Brake: true, ClearForWork: false },
                "Re-entering overlap while settling counted as success.");
        });

        test("Workspace revocation stops an accepted walk before settlement can claim success", () =>
        {
            var r = Play("stop_walking", 6);
            Require(r[2] is { State: Moving, Attempts: 1, Clearing: true } &&
                r[3] is { State: Idle, Attempts: 0, Brake: true, Clearing: false, ClearForWork: false } &&
                r[4].RequestPixels == 0 && r[5].RequestPixels == 132, "Walk or credit survived revocation.");
        });

        foreach (string scenario in new[] { "revoked", "resident", "epoch", "seed", "old_epoch", "duplicate",
            "backward", "bad_clock", "jump", "bad_body", "bad_sample", "gap" })
        {
            test($"Workspace discards previous authority and requires new evidence after {scenario}", () =>
            {
                var r = Play(scenario, scenario == "gap" ? 6 : 5);
                Require(r[1].RequestPixels == 132 &&
                    r[2] is { State: Idle, Brake: true, Reserved: false, ClearForWork: false,
                        Clearing: false, RequestPixels: 0, Attempts: 0 }, "Accepted obsolete movement or clearance.");
                Require(r[3] is { Attempts: 0, Reserved: false, RequestPixels: 0 } &&
                    r[4] is { Attempts: 0, Reserved: true, RequestPixels: 132 }, "Old counter survived interruption.");
            });
        }
    }
}

[Export("workcheck.reader")]
public sealed class WorkReader : Component
{
    private readonly Input<WorkResult> _result;
    private readonly Output<WorkResult> _seen;
    public WorkReader()
    {
        _result = In<WorkResult>("result", "/world/work-result");
        _seen = Out<WorkResult>("seen");
    }
    public override void Tick(long tick) => _seen.Write(_result.Read());
}

[Export("workcheck.source")]
public sealed class WorkSource : Component
{
    private readonly Output<WorkRequest> _request;
    public WorkSource() => _request = Out<WorkRequest>("request", "/world/work-request");

    public override void Tick(long tick)
    {
        if (Instance == "gap" && tick == 2) return;
        var key = new ObservationKey(1, 17, 8, 10 + (double)tick / TickHz);
        int center = 800, min = 172, max = 1428, walking = 0, proposed = 0;
        bool allowed = true, ready = true, settled = true, accepted = false;
        var sample = new WorkSample(.1f, .1f, 1300, 4, 0, true, .5f, .8f);

        switch (Instance)
        {
            case "settle":
            case "returned":
            case "lost":
                accepted = tick == 2;
                walking = tick is 2 or 3 ? 1 : 0;
                settled = tick < 2 || tick >= 5;
                if (tick >= 3) center = 920;
                if (Instance == "returned" && tick == 4) { center = 800; settled = true; }
                if (Instance == "lost" && tick == 3) sample = new WorkSample(.1f, .1f, 1300, 4, 0, true);
                break;
            case "stop_walking":
                accepted = tick == 2;
                walking = tick is 2 or 3 ? 1 : 0;
                allowed = tick != 3;
                if (!allowed) center = 920;
                break;
            case "readiness":
                ready = tick != 2;
                if (tick == 1) sample = new WorkSample(.1f, .1f, 1300, 4, 0, true, .5f, .8f, false);
                break;
            case "to_caret":
            case "to_pointer":
                if ((tick == 0) == (Instance == "to_caret")) sample = new WorkSample(.5f, .8f, 1300, 4, 0, true);
                break;
            case "parked":
            case "moved":
                sample = new WorkSample(.5f, .8f, 12001, 4, Instance == "moved" ? 1 : 0, true,
                    freshInput: tick != 1);
                break;
            case "other_zone":
                sample = new WorkSample(.6f, .8f, 1300, 4, 0, true, .5f, .8f);
                break;
            case "narrow":
                min = 700;
                max = 900;
                break;
            case "crossing":
                sample = new WorkSample(.6f, .8f, 200, 0, 0, false);
                proposed = tick == 0 ? 300 : -300;
                break;
            case "stray":
                accepted = true;
                break;
            case "late":
                if (tick == 2)
                {
                    key = key with { Now = key.Now + .01 };
                    accepted = true;
                    walking = 1;
                }
                break;
            case "retry":
            case "timeout":
                accepted = tick == 2 || Instance == "retry" && tick == 5;
                ready = Instance != "timeout" || tick <= 2;
                if (Instance == "retry" && tick is >= 7 and <= 14)
                    sample = new WorkSample(.5f, .8f, 1300, 0, 0, false);
                break;
            default:
                // A delayed accept and a seemingly safe endpoint arrive at the ownership boundary.
                accepted = tick == (Instance == "gap" ? 3 : 2);
                if (accepted) center = 920;
                if (tick >= 2)
                    switch (Instance)
                    {
                        case "resident": key = key with { Resident = 2 }; break;
                        case "seed": key = key with { Seed = 18 }; break;
                        case "epoch": key = key with { Epoch = 9 }; break;
                        case "jump": key = key with { Now = key.Now + 1 }; break;
                        case "revoked" when tick == 2: allowed = false; break;
                        case "old_epoch" when tick == 2: key = key with { Epoch = 7 }; break;
                        case "duplicate" when tick == 2: key = key with { Now = 10.25 }; break;
                        case "backward" when tick == 2: key = key with { Now = 10 }; break;
                        case "bad_clock" when tick == 2: key = key with { Now = double.NaN }; break;
                        case "bad_body" when tick == 2: max = 900; break;
                        case "bad_sample" when tick == 2: sample = default; break;
                    }
                break;
        }

        var body = new StageLayout(1600, 900, center, min, max, 560, 860, 75, 200);
        _request.Write(new WorkRequest(key, sample, body, allowed, ready, walking, proposed, settled, accepted));
    }
}
