using System;
using System.Collections.Generic;
using System.Linq;
using Next.Runtime;

namespace Next.Host;

// The outer machine supplies the selected activity providers and graph roles.
// It is the single assembly description in the Player. No second list of IDs.
public static class ResidentProfile
{
    public static Profile Create(string observation, string projection, string feedback, string planner,
        string submit, IEnumerable<string> capabilities)
    {
        var nodes = new List<NodeSpec>
        {
            new(observation, "facts", 1) { Domain = "feed" },
            new(projection, "context", 1) { Domain = "projection" },
            new(feedback, "feedback", 1) { Domain = "mind" },
            new(planner, "planner", 1) { Domain = "mind" },
            new(submit, "body", 1) { Domain = "body" }
        };
        int index = 0;
        foreach (string type in capabilities.OrderBy(x => x, StringComparer.Ordinal))
            nodes.Add(new NodeSpec(type, "bid" + index++, 1) { Domain = "mind" });
        if (index == 0) throw new ArgumentException("No activity provider.");
        return new Profile(4, nodes.AsReadOnly(), Array.Empty<LinkSpec>());
    }
}
