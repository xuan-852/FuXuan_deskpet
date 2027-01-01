using System;
using System.IO;
using System.Linq;
using System.Reflection;
using Next.Contracts;
using Next.Runtime;

namespace Next.Tests;

internal static class WorldChecks
{
    private readonly record struct Frame(StageSense Sense, WorkResult Work, LocalContext Local,
        AttentionTarget Focus, ActivitySample Sample, ActivityDecision Decision, EvidenceStatus Receipt)
    {
        public ActivityInput Input => Sample.Input;
    }

    private static void Require(bool ok, string detail)
    {
        if (!ok) throw new InvalidOperationException(detail);
    }

    internal static void Run(Action<string, Action> test, Assembly[] plugins, string profiles)
    {
        var profile = Profile.Parse(File.ReadAllText(Path.Combine(profiles, "desktop.yaml")));
        var libraries = plugins.Append(typeof(WorldChecks).Assembly).ToArray();
        Frame[] Play(string name, int count = 12)
        {
            var source = profile.Components.Single(n => n.Type == "scene.desktop");
            var replace = name switch
            {
                "moving" => source,
                "frozen" => source with { Type = "scene.stationary" },
                _ => source with { Type = "checks.desktop", Name = name }
            };
            var nodes = profile.Components.Select(n => n == source ? replace : n).ToArray();
            using var graph = RuntimeGraph.Compile(profile with { Components = nodes }, libraries);
            var output = new Frame[count];
            for (int step = 0; step < count; step++)
            {
                graph.Step();
                var current = graph.LastPublications();
                T Get<T>() => current.Select(p => p.Value).OfType<T>().Single();
                output[step] = new Frame(Get<StageSense>(), Get<WorkResult>(), Get<LocalContext>(),
                    Get<AttentionTarget>(), Get<ActivitySample>(), Get<ActivityDecision>(), Get<ActivityFrame>().Prior.Status);
                var f = output[step];
                Require(f.Work.Key == f.Sense.Key && f.Focus.Key == f.Work.Key && f.Local.Key == f.Work.Key &&
                    f.Sample.Resident == f.Work.Key.Resident && f.Input.Epoch == f.Work.Key.Epoch &&
                    f.Input.Now == f.Work.Key.Now, $"Mixed observations at {name} {step}.");
                Require(f.Input.CanObserve == (f.Input.Target > 0) && f.Input.Target == f.Focus.Id,
                    $"Unusable target at {name} {step}.");
                Require(!f.Input.Revoked || !f.Decision.Choice.Active, "Revoked selection.");
            }
            return output;
        }

        test("Window association keeps movement and rechecked identity separate", () =>
        {
            var geometry = Profile.Parse(File.ReadAllText(Path.Combine(profiles, "geometry.yaml")));
            using var graph = RuntimeGraph.Compile(geometry, libraries);
            var timeline = Enumerable.Range(0, 15).Select(_ =>
            {
                graph.Step();
                var row = graph.LastPublications().Select(p => p.Value).ToArray();
                return (Sense: row.OfType<StageSense>().Single(), Focus: row.OfType<AttentionTarget>().Single(),
                    Raw: row.OfType<DesktopFacts>().Single(), Input: row.OfType<ActivitySample>().Single().Input);
            }).ToArray();
            var a = timeline;
            Require(a[0].Focus.Id == 0 && a[1].Focus.Id == 0 && a[2].Focus.Id > 0 &&
                a[2].Focus.X == 10f / 64, "Jitter was a change or cumulative movement was lost.");
            Require(!a[3].Sense.PulseMatches && a[3].Raw.PulseX == 52f / 64 && a[3].Focus.X == 12f / 64 &&
                a[3].Input.Target == a[2].Input.Target && a[4].Focus.Id == a[2].Focus.Id,
                "Stronger window stole another subject's identity.");
            Require(a[5].Input.Target == 0 && a[6].Input.Target > 0 && a[6].Input.Target != a[2].Input.Target,
                "Gone rectangle was continued.");
            Require(a[9].Focus.Kind == SubjectKind.Region && !a[9].Raw.HasWindowPulse &&
                a[10].Input.Target == a[9].Input.Target, "Content-only change lost.");
            Require(a[11].Input.Target == 0 && a[12].Input.Target == 0 && a[13].Input.Target > 0,
                "Permission renewal fabricated a moving rectangle.");
        });

        test("A proposal, movement, settling and actual clearance are distinct", () =>
        {
            var a = Play("moving", 48);
            var b = Play("frozen", 48);
            int first = Array.FindIndex(a, f => f.Work.RequestPixels != 0);
            Require(first == 10 && a.Take(first + 1).SequenceEqual(b.Take(first + 1)), "Early difference.");
            Require(a[11].Work.State == ExitState.Moving && a[12].Work.State == ExitState.Settling &&
                a[13].Work.State == ExitState.Settling && a[14].Work is { State: ExitState.Cleared, ClearForWork: true },
                "Never observed clearance after leaving.");
            Require(b[10..24].All(f => f.Work.Covered && !f.Work.ClearForWork && !f.Input.CanObserve &&
                !f.Input.QuietClear51 && f.Work.State != ExitState.Cleared), "Claimed success without displacement.");
            Require(a[11..14].All(f => f.Input.Target == 0 && !f.Input.HandsFree), "Busy movement leaked.");
            Require(a[14].Focus.Kind == SubjectKind.Caret && a[14].Input.CanObserve && !a[14].Input.Allowed,
                "Work locus never admitted.");
            Require(a[14].Decision.Choice.Target == a[14].Focus.Id && a[15].Receipt == EvidenceStatus.Accepted &&
                a[15].Input.Target == a[14].Input.Target, "First presentation invalidated its own receipt.");
            Require(a[20..24].All(f => !f.Input.CanObserve && f.Input.QuietClear51),
                "Sustained typing kept restarting the same look.");
            Require(a[26].Focus.Kind == SubjectKind.Region && a[27].Input.Target == a[26].Input.Target &&
                a[27].Receipt == EvidenceStatus.Accepted, "Visual cooldown consumed the current presentation.");
            Require(a[35].Input.Walking && a[35].Local.Private && a[36].Local.Private &&
                a[35].Decision.Choice.Ticket == a[34].Decision.Choice.Ticket && a[35].Input.Target == 0,
                "Private trip broke its lease or imported a remote target.");
            Require(a[39].Input.Revoked && a[40].Decision.Choice.Ticket == 0, "Control switch leaked.");
        });

        foreach (string name in new[] { "wrong_time", "denied", "miss", "body_gap", "duplicate", "rollback",
            "wrong_seed", "not_finite", "off_grid", "not_grounded" })
            test($"Stage cancels and forgets on {name}", () =>
            {
                var a = Play(name, 3);
                Require(a[0].Decision.Choice.Active && a[1].Input.Revoked && a[1].Work.Brake &&
                    !a[1].Sense.Work.Valid && a[1].Focus.Id == 0 && !a[2].Input.Revoked && a[2].Focus.Id == 0,
                    "Lost input retained a track or poisoned recovery.");
            });
        foreach (string name in new[] { "busy", "cancel", "call", "manual", "interrupted" })
            test($"No unsolicited target or work on {name}", () =>
            {
                var a = Play(name, 2);
                Require(!a[0].Input.Allowed && !a[0].Input.CanObserve && !a[0].Input.HandsFree &&
                    a[1].Input.Target == 0, "Bypassed host authority or revived interrupted target.");
            });
        foreach (string name in new[] { "epoch", "resident" })
            test($"A new {name} cannot inherit even an explicitly continued box", () =>
            {
                var a = Play(name, 2);
                Require(a[0].Input.Target > 0 && a[1].Input.Target > 0 && a[0].Input.Target != a[1].Input.Target,
                    "Recycled a target.");
            });
        test("Rechecked box expires without engagement and cannot resurrect", () =>
        {
            var a = Play("window");
            Require(a[0].Input.Target > 0 && a[8].Input.Target == a[0].Input.Target &&
                !a[9].Input.CanObserve && Play("gone", 3)[2].Input.Target == 0, "Invalid tracking interval.");
        });
        test("Input clock alone implies work but never pointer motion", () =>
        {
            var a = Play("stationary");
            Require(a[1].Input.Flow && !a[1].Sense.Flow && a[3].Sense.Flow &&
                a.All(f => f.Sense.Pointer == 0 && f.Focus.Id == 0), "Manufactured motion.");
        });
        test("An actual pointer displacement can displace a retained box", () =>
        {
            var a = Play("pointer");
            Require(a[1].Focus.Kind == SubjectKind.Pointer && a[1].Focus.Id > 1L << 32 &&
                a[1].Focus.Id == a[2].Focus.Id && a[5].Focus.Kind == SubjectKind.Window, "No pointer expiry.");
        });
        test("Remote pointer and editing on stage are independent", () =>
        {
            var a = Play("cross", 4);
            Require(a[0].Sense.Away && !a[1].Sense.Away && a[1].Sense.Work.Keys == 1 &&
                a[2].Sense.Work.Keys == 2 && a[3].Work.RequestPixels != 0 &&
                a.All(f => f.Sense.Pointer == 0 && f.Sense.Subject == default), "Remote stage projection.");
            foreach (var name in new[] { "clock_only", "cell_only" })
                Require(Play(name).All(f => f.Sense.Away && !f.Sense.Work.Valid), "One signal became local work.");
        });
        test("Private stage retains space without importing remote targets", () =>
        {
            Require(Play("far").All(f => f.Local.Private && f.Input.CanCreate && f.Input.CanMove &&
                !f.Input.CanObserve && !f.Input.Flow && !f.Sense.Work.Valid), "Private activity lost.");
            Require(Play("no_private").All(f => !f.Input.Allowed && !f.Input.CanCreate), "Invented private permission.");
            Require(Play("unowned")[1..].All(f => !f.Local.Private && !f.Input.Allowed),
                "Unowned walk inherited a private trip.");
            Require(Play("stay").All(f => !f.Input.CanMove && f.Input.CanCreate), "Ignored stay-nearby.");
        });
        test("Editing loci require evidence, admission and actual room", () =>
        {
            var a = Play("typing");
            Require(a.Take(8).All(f => f.Focus.Id == 0) && a[8].Focus.Kind == SubjectKind.Caret &&
                a[9].Focus.Id == a[8].Focus.Id, "Lost warmup or consumed an unpresented preview.");
            Require(Play("mixed")[9].Focus.Kind == SubjectKind.Caret, "Weak pulse displaced the work locus.");
            foreach (var name in new[] { "local_no_permission", "blocked", "not_ready" })
                Require(Play(name).All(f => !f.Input.CanObserve), "Ungated work glance.");
            Require(Play("command").All(f => f.Work.RequestPixels == 0), "Competing motion issued.");
        });
        test("Region, window and ambient permissions stay distinct", () =>
        {
            Require(Play("inside")[8].Focus.Kind == SubjectKind.Region, "No within-window change.");
            Require(Play("hidden").Concat(Play("no_windows")).All(f => f.Sense.Subject == default &&
                f.Focus.Id == 0), "Unauthorized hotspot crossed the join.");
            var a = Play("revoked");
            Require(a[8].Focus.Id > 0 && a[9..].All(f => f.Focus.Id == 0), "Reactivated revoked track.");
            Require(Play("ambient")[8].Focus.Kind == SubjectKind.Ambient, "Ambient grant ignored.");
        });
        test("Only the matching window may preview during work", () =>
        {
            var a = Play("different");
            Require(a[0].Focus.Kind == SubjectKind.Window && a[8].Focus.Id == 0 &&
                Play("matched")[8].Focus.Kind == SubjectKind.Window, "Wrong window given the pulse.");
        });
        test("Pending motion and measured room reach the unmodified selector", () =>
        {
            Require(Play("pending").All(f => f.Sample.GoalPending && !f.Input.HandsFree),
                "Pending motion released hands.");
            var a = Play("edge", 3);
            Require(a[0].Input.WorkshopStep > 0 && a[0].Input.SpaceNeed == 1 &&
                a[1].Input.SpaceNeed == .18f && a[2].Input.WorkshopStep == 0 && !a[2].Input.CanCreate,
                "Room calculation or hide-light lost.");
        });
    }
}
