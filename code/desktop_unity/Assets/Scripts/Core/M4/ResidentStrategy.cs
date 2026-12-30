#if UNITY_EDITOR || FX_DAILY
using System;
using FuXuanPet.Soul;
using FuXuanPet.Core.Autonomy;

namespace FuXuanPet.Core.M4
{
    // Only the compatibility mode determines which built-in supporting services
    // are needed. The actual decision function is bound once per resident.
    public sealed class ResidentStrategy
    {
        public ResidentPolicy Services { get; }
        readonly Func<CompanionRuntime, Func<M18Input,M18Plan>> create;

        internal readonly Func<MindSeed,IMindPlanner> CreatePlanner;

        internal ResidentStrategy(Func<MindSeed,IMindPlanner> create)
        {
            CreatePlanner = create ?? throw new ArgumentNullException(nameof(create));
            Services = ResidentPolicy.A;
        }

        public ResidentStrategy(ResidentPolicy services, Func<CompanionRuntime,Func<M18Input,M18Plan>> create)
        {
            if (!Enum.IsDefined(typeof(ResidentPolicy),services)) throw new ArgumentOutOfRangeException(nameof(services));
            this.create = create ?? throw new ArgumentNullException(nameof(create));
            Services = services;
        }

        // The strategy constructs its per-resident state exactly once. The
        // hybrid and the renderer see the same execution helper.
        internal void CreateState(int seed,bool shadow,out M18Mind mind,out SoulBrain soul)
        {
            mind = new M18Mind(seed, true) { Reading = new AstralField() };
            // No profile, identity, file path, voice, external actions or
            // learned credit for a hypothetical action. No exposed brain.
            soul = null;
            if (shadow || Services != ResidentPolicy.A)
                soul = new SoulBrain(seed, new SoulLedger(), new SoulWorldModel())
                {
                    FreezeLearning = true, ObserverOnly = Services == ResidentPolicy.A,
                    RequireVisibleCue = true
                };
        }

        internal Func<M18Input,M18Plan> Bind(CompanionRuntime resident) =>
            create(resident) ?? throw new InvalidOperationException("Missing resident planner");

        public static readonly ResidentStrategy M18 = new ResidentStrategy(ResidentPolicy.A,r => r.PlanM18);
        public static readonly ResidentStrategy Soul = new ResidentStrategy(ResidentPolicy.B,r => r.PlanSoul);
        public static readonly ResidentStrategy Hybrid = new ResidentStrategy(ResidentPolicy.C,r => r.PlanSoul);

        internal static ResidentStrategy Legacy(ResidentPolicy policy) => policy == ResidentPolicy.A ? M18 :
            policy == ResidentPolicy.B ? Soul : policy == ResidentPolicy.C ? Hybrid :
            throw new ArgumentOutOfRangeException(nameof(policy));
    }
}
#endif
