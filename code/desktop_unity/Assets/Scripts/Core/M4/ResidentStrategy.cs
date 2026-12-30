#if UNITY_EDITOR || FX_DAILY
using System;

namespace FuXuanPet.Core.M4
{
    // Only the compatibility mode determines which built-in supporting services
    // are needed. The actual decision function is bound once per resident.
    public sealed class ResidentStrategy
    {
        public ResidentPolicy Services { get; }
        readonly Func<CompanionRuntime, Func<M18Input,M18Plan>> create;

        public ResidentStrategy(ResidentPolicy services, Func<CompanionRuntime,Func<M18Input,M18Plan>> create)
        {
            if (!Enum.IsDefined(typeof(ResidentPolicy),services)) throw new ArgumentOutOfRangeException(nameof(services));
            this.create = create ?? throw new ArgumentNullException(nameof(create));
            Services = services;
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
