using System;
using System.Collections.Generic;
using System.Linq;
using Next.Runtime;

namespace Next.Tests;

internal static class PhaseChecks
{
    private static void Require(bool condition)
    {
        if (!condition) throw new Exception("Unexpected host schedule");
    }

    private static void Reject(Action run)
    {
        try { run(); }
        catch (InvalidOperationException) { return; }
        throw new Exception("Invalid machine accepted");
    }

    internal static void Run(Action<string, Action> test)
    {
        PhasePort P(string name) => new(name,typeof(int));
        PhaseNode<string> N(string id, int phase, params PhasePort[] ports) => new(id,id,phase,ports,[P(id)]);
        PhaseExecutor<string> Build(params PhaseNode<string>[] nodes) =>
            new(nodes,1,_=>{},(_,_)=>throw new Exception("compile cannot execute a node"));
        test("phases: named typed binding, optional absence and stable order", () =>
        {
            var plan = Build(N("out",2,P("source"),new("debug",typeof(bool),true)),N("other",2),N("source",1));
            Require(plan.Order.Select(n=>n.Id).SequenceEqual(new[]{"source","out","other"}));
            Require(plan.Wires[0].Source=="source" && plan.Wires[1].Source==null);
        });
        test("phases: reject untyped, duplicate and absent connections", () =>
        {
            Reject(()=>Build(N("a",0),N("a",0)));
            Reject(()=>Build(N("a",0),N("b",1,P("a"),P("a"))));
            Reject(()=>Build(N("a",0),N("b",1,new PhasePort("a",typeof(float),true))));
            Reject(()=>Build(N("b",2,P("a"))));
            Reject(()=>Build(N("a",2),N("b",2) with { Outputs=[P("a")] }));
        });
        test("phases: dynamic clocks need snapshots and cycles are forbidden", () =>
        {
            Reject(()=>Build(N("a",0,P("b")),N("b",1)));
            Reject(()=>Build(N("a",2),N("b",3,P("a"))));
            Reject(()=>Build(N("a",2,P("b")),N("b",2,P("a"))));
        });
        test("phases: once mounted and no stale reads after failure", () =>
        {
            var set = new HashSet<string>();
            bool fail = true;
            var plan = new PhaseExecutor<string>([N("a",0),N("c",2,P("b")),N("b",2,P("a"))],1,
                n=>set.Remove(n),(n,s)=> { if(n=="c" && fail) throw new InvalidOperationException(); set.Add(n); });
            plan.Run(0,null);
            plan.Run(0,null);
            Reject(()=>plan.Run(2,null));
            Require(set.SetEquals(["a"]) && !plan.Running && plan.Pass(0)==1 && plan.Pass(2)==1);
            fail=false;
            plan.Run(2,null);
            Require(set.Count==3 && plan.Inspect()[1] is { Passes:2, Completed:1, LastFailed:"c", Faults:1 });
        });
        test("phases: no double startup even after partial installation", () =>
        {
            int n = 0;
            var plan = new PhaseExecutor<string>([N("a",0)],1,_=>{},(_,_)=>{ n++; throw new InvalidOperationException(); });
            Reject(()=>plan.Run(0,null));
            Reject(()=>plan.Run(0,null));
            Require(n==1 && !plan.Running);
        });
        test("phases: prevent nested actions and always leave the clock", () =>
        {
            PhaseExecutor<string>? plan = null;
            plan = new([N("a",2),N("b",3)],1,_=>{},(_,_)=>plan!.Run(3,null));
            Reject(()=>plan.Run(2,null));
            Require(!plan.Running && plan.Pass(3)==0);
        });
    }
}
