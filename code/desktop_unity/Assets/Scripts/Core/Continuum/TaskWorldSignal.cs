using System;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace FuXuanPet.Core.Continuum
{
    /// <summary>
    /// Ambient palm-seal projection pushed by BridgeRuntime's /v1/runtime heartbeat.
    /// Pure visual scalars only; never carries command text or error bodies.
    /// </summary>
    public sealed class TaskWorldSignal
    {
        public const string IdleState = "idle";
        public string state = IdleState;
        public string taskId;
        public string approvalId;
        public string origin;
        public string tone = "off";
        public float level;
        public bool pulse;
        public float alpha;
        public bool residue;
        public bool awaitingApproval;
        public bool failed;
        public bool success;
        public bool stale;

        public static TaskWorldSignal Idle => new TaskWorldSignal();

        public static string NormalizeState(string raw)
        {
            switch (raw)
            {
                case "queued": return "queued";
                case "running": return "running";
                case "awaiting-approval": return "awaiting-approval";
                case "recorded": return "recorded";
                case "done": return "done";
                case "failed": return "failed";
                case "cancelled": return "cancelled";
                case "unknown": return "unknown";
                default: return IdleState;
            }
        }

        public static TaskWorldSignal FromJson(JObject obj)
        {
            if (obj == null) return Idle;
            return new TaskWorldSignal
            {
                state = NormalizeState(obj.Value<string>("state")),
                taskId = obj.Value<string>("taskId"),
                approvalId = obj.Value<string>("approvalId"),
                origin = obj.Value<string>("origin"),
                tone = obj.Value<string>("tone") ?? "off",
                level = Mathf.Clamp01(obj.Value<float?>("level") ?? 0f),
                pulse = obj.Value<bool?>("pulse") ?? false,
                alpha = Mathf.Clamp01(obj.Value<float?>("alpha") ?? 0f),
                residue = obj.Value<bool?>("residue") ?? false,
                awaitingApproval = obj.Value<bool?>("awaitingApproval") ?? false,
                failed = obj.Value<bool?>("failed") ?? false,
                success = obj.Value<bool?>("success") ?? false,
                stale = obj.Value<bool?>("stale") ?? false,
            };
        }

        /// <summary>
        /// Freshness gate: full alpha up to maxAgeSeconds - fadeWindowSeconds, then linear to zero.
        /// A stalled Bridge heartbeat must never leave a frozen approval seal glowing forever.
        /// </summary>
        public float FreshnessAlpha(float elapsedSinceHeartbeatSeconds,
            float maxAgeSeconds = 2.5f, float fadeWindowSeconds = 0.5f)
        {
            if (elapsedSinceHeartbeatSeconds < 0f) return 0f;
            float fadeStart = Mathf.Max(0f, maxAgeSeconds - Mathf.Max(0f, fadeWindowSeconds));
            if (elapsedSinceHeartbeatSeconds <= fadeStart) return alpha;
            if (elapsedSinceHeartbeatSeconds >= maxAgeSeconds) return 0f;
            float t = (elapsedSinceHeartbeatSeconds - fadeStart) / Mathf.Max(0.01f, maxAgeSeconds - fadeStart);
            return alpha * (1f - t);
        }

        /// <summary>State-first palette: failed can never become gold via a crafted tone string.</summary>
        public Color GlowColor() => ColorForState(state);

        public static Color ColorForState(string state)
        {
            switch (state)
            {
                case "awaiting-approval": return new Color(1.00f, 0.68f, 0.22f, 1f);
                case "running": return new Color(0.62f, 0.52f, 1.00f, 1f);
                case "queued": return new Color(1.00f, 0.84f, 0.60f, 1f);
                case "recorded": return new Color(1.00f, 0.89f, 0.56f, 1f);
                case "done": return new Color(1.00f, 0.86f, 0.38f, 1f);
                case "failed": return new Color(0.92f, 0.24f, 0.26f, 1f);
                case "cancelled": return new Color(0.70f, 0.78f, 0.90f, 1f);
                case "unknown": return new Color(0.58f, 0.64f, 0.76f, 1f);
                default: return new Color(0f, 0f, 0f, 0f);
            }
        }
    }
}
