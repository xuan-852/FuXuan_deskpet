using System;
using System.Linq;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace FuXuanPet.Core.M0
{
    internal sealed class M0Trace
    {
        private readonly Action<string> _write;
        private int _sequence;

        public M0Trace(Action<string> write)
        {
            _write = write;
        }

        public string Record(string node, string stage, double time, long epoch, long readVersion,
            string reason, string[] parents, long? committedVersion = null, long? commandId = null,
            long? cancelledCommandId = null, string result = null, JObject sample = null)
        {
            string id = "e" + ++_sequence;
            var row = new JObject
            {
                ["eventId"] = id,
                ["parentEventIds"] = new JArray(parents.Where(parent => !string.IsNullOrEmpty(parent)).Distinct()),
                ["node"] = node,
                ["stage"] = stage,
                ["time"] = time,
                ["controlEpoch"] = epoch,
                ["readStateVersion"] = readVersion,
                ["reason"] = reason
            };
            if (committedVersion.HasValue)
                row["committedStateVersion"] = committedVersion.Value;
            if (commandId.HasValue)
                row["commandId"] = commandId.Value;
            if (cancelledCommandId.HasValue)
                row["cancelledCommandId"] = cancelledCommandId.Value;
            if (result != null)
                row["result"] = result;
            if (sample != null)
                row["sample"] = sample;
            _write(row.ToString(Formatting.None));
            return id;
        }
    }
}
