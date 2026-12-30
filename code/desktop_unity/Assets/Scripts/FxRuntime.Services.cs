using System;
using System.Collections.Generic;

// Async work never calls the graph. Drain bounded, redacted receipts in order
// on Unity's thread, independently from the five-second diagnostics snapshot.
public static partial class FxRuntime
{
    public readonly struct ServiceReceipt
    {
        public readonly string Service, Status;
        public readonly long Sequence;
        public ServiceReceipt(string service,string status,long sequence)
        { Service=service; Status=status; Sequence=sequence; }
    }

    public static readonly FxPort<ServiceReceipt> ServiceFeed = new FxPort<ServiceReceipt>("services/receipt");
    static readonly Queue<ServiceReceipt> serviceQueue = new Queue<ServiceReceipt>(128);
    static long serviceSequence, serviceDrops;

    [FxExport("services.feed")]
    static FxUnit Feed() => FxUnit.Ingress("services.feed",FxDomain.ServiceResult,ServiceFeed,
        input => input.Source<ServiceReceipt>());

    // Only bounded service outcomes enter this feed. No desktop content, user
    // messages, model output, task parameters, or motor telemetry.
    static void EnqueueService(string id,string status)
    {
        switch (id)
        {
            case "bridge": case "chat": case "emotion": case "tools":
            case "memory": case "trajectory": break;
            default: return;
        }
        if (serviceQueue.Count == 128) { serviceQueue.Dequeue(); serviceDrops++; }
        serviceQueue.Enqueue(new ServiceReceipt(id,status,++serviceSequence));
    }

    static void ResetServices()
    {
        lock (sync)
        {
            serviceQueue.Clear();
            serviceSequence=serviceDrops=0;
        }
    }

    static void DrainServices()
    {
        for (int i=0;i<128;i++)
        {
            ServiceReceipt receipt;
            lock (sync)
            {
                if (serviceQueue.Count == 0) return;
                receipt = serviceQueue.Dequeue();
            }
            graph.Run(FxDomain.ServiceResult,receipt);
        }
    }
}
