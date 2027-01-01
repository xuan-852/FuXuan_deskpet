#if UNITY_EDITOR || FX_DAILY
using FuXuanPet.Soul;
using UnityEngine;
using Id = FuXuanPet.Soul.Activity47Ids;

namespace FuXuanPet.Core.M4
{
    /// <summary>本拍的候选动作和截至本拍观测到的效果。位移单位为投影身高。</summary>
    public struct Skill47Result
    {
        public M18Plan Plan;
        public float Travel;
        public Activity47Receipt Receipt;
    }

    /// <summary>只执行当前活动票。身体与工作区仍可拒绝任何提案。</summary>
    public sealed class Skill47
    {
        public long Ticket { get; private set; }
        // Optional feedback controller, never a producer of activity tickets.
        public IExtensionPolicy Extension { get; set; }
        public int Side { get; private set; }
        public bool Supported { get; private set; }
        public float Breath { get; private set; }
        public float Unwind { get; private set; }

        string id;
        long epoch;
        double last, advanced;
        float progress, credit, need, bias, space, lift, spread, previousHeight, unstable;
        float originLeft, originRight, request, moved, initialLow;
        bool corrected, releasing, walked, closed;
        // 观测属于已经发出的上一拍，同一份测量只能消费一次。
        bool faceSeen, extensionSeen;
        Vector2 face;
        float extension;

        /// <summary>撤权、计划被替换或离开本组件时丢弃尚未兑现的请求。</summary>
        public void Reset()
        {
            if (id == Id.Stretch) Extension?.Reset();
            Ticket = 0;
            Side = 0;
            id = null;
            Supported = faceSeen = extensionSeen = false;
            Breath = Unwind = 0;
            corrected = releasing = walked = closed = false;
            progress = credit = unstable = moved = request = 0;
        }

        /// <summary>解剖左右手的屏幕位置减各自口颊目标。向下为正，按投影身高归一化。</summary>
        public void ObserveFace(Vector2 leftDelta, Vector2 rightDelta)
        {
            face = Side > 0 ? leftDelta : rightDelta;
            faceSeen = Side != 0 && face.sqrMagnitude < 4f;
        }

        /// <summary>沿用 R37 的肩腕高度差除以臂长、肘夹角（度）和脊柱方向。腕高饱和不能证明伸展。</summary>
        public void ObserveExtension(float leftRise, float rightRise, float leftElbow, float rightElbow, float spineUp)
        {
            extensionSeen = id == Id.Stretch && Mathf.Abs(leftRise) <= 1.01f && Mathf.Abs(rightRise) <= 1.01f &&
                leftElbow >= 0 && leftElbow <= 180 && rightElbow >= 0 && rightElbow <= 180 && Mathf.Abs(spineUp) <= 1.01f;
            if (!extensionSeen) return;
            Extension?.Observe(leftRise,rightRise,leftElbow,rightElbow,spineUp);
            extension = Mathf.Min(Mathf.InverseLerp(.48f, .78f, Mathf.Min(leftRise, rightRise)),
                Mathf.Min(Mathf.InverseLerp(120, 149, Mathf.Min(leftElbow, rightElbow)), Mathf.InverseLerp(.77f, .93f, spineUp)));
        }

        static M18Plan Still(string motive) => new M18Plan { Motive = motive, HoldTravel = true, Result = "none" };

        Skill47Result End(bool success, float relief = 0)
        {
            closed = true;
            Side = 0;
            Supported = false;
            Breath = Unwind = 0;
            return new Skill47Result
            {
                Plan = Still("quiet"),
                Receipt = new Activity47Receipt
                {
                    Ticket = Ticket, Progress = success ? 1 : progress, Finished = success, Failed = !success,
                    Relief = success ? relief : 0
                }
            };
        }

        Skill47Result Offer(M18Plan plan, float earned = 0, float recovery = 0, float travel = 0)
        {
            if (earned > progress + .006f || recovery > 0) advanced = last;
            progress = Mathf.Max(progress, Mathf.Clamp01(earned));
            return new Skill47Result
            {
                Plan = plan, Travel = travel,
                Receipt = new Activity47Receipt { Ticket = Ticket, Progress = progress, Recovery = recovery }
            };
        }

        /// <summary>接收一次有时钟的实际观测。不选择活动，不反复发送行走请求。</summary>
        public Skill47Result Step(Activity47Choice choice, M18Input body, float leftRoom, float rightRoom,
            bool canTravel, Activity47State state = default, float leftward = 0)
        {
            bool fresh = Ticket != choice.Ticket || Ticket == 0;
            bool near = !fresh && faceSeen;
            bool measured = !fresh && extensionSeen;
            faceSeen = extensionSeen = false;
            var view = body.Desktop;
            if (!choice.Active || choice.Ticket <= 0)
            {
                Reset();
                return default;
            }
            if (fresh)
            {
                Reset();
                Ticket = choice.Ticket;
                id = choice.Id;
                epoch = view.Control;
                last = advanced = view.Now;
            }
            if (closed) return default;
            if (!choice.Authoritative) return End(false);
            float dt = (float)(view.Now - last);
            if (!(dt >= 0 && dt <= .8f) || view.Control != epoch || choice.Id != id ||
                !view.Valid || !view.OnGround || !body.Free || body.Cancel || body.Revoked || body.Away ||
                body.Sense.Call || view.Declined) return End(false);
            if (!fresh && dt == 0) return default;
            last = view.Now;
            if (id == Id.Quiet) return Offer(Still("quiet"));
            if (!(leftRoom >= 0 && leftRoom < float.PositiveInfinity && rightRoom >= 0 && rightRoom < float.PositiveInfinity &&
                body.Height > .01f && body.Height < float.PositiveInfinity && body.Aspect > .1f && body.Aspect < float.PositiveInfinity &&
                body.ActorX >= 0 && body.ActorX <= 1 && body.ActorY >= 0 && body.ActorY <= 1 && Mathf.Abs(body.Facing) <= 1f &&
                body.LeftProgress >= 0 && body.LeftProgress <= 1 && body.RightProgress >= 0 && body.RightProgress <= 1))
                return End(false);

            if (id == Id.Move) return Move(body, leftRoom, rightRoom, fresh, canTravel, leftward);
            bool supportedAttention = id == Id.Support && !fresh && Supported;
            if (body.Walking || body.SupportSide != 0 && (fresh || body.SupportSide != Side) ||
                (!supportedAttention && (body.Sense.Flow || body.Sense.Strength > .02f))) return End(false);
            // 换重心的短时波动可以延续已有目标，但不能据此开始或记功。
            unstable = body.Stable ? 0 : unstable + dt;
            if (!body.Stable && (fresh || unstable > .5f || !(body.Speed >= 0 && body.Speed < .15f)))
                return End(false);
            float elapsed = !body.GoalPending && body.Stable ? dt : 0;
            if (fresh)
            {
                if (!(state.Fatigue >= 0 && state.Fatigue <= 1 && state.Energy >= 0 && state.Energy <= 1 &&
                    state.Sleepiness >= 0 && state.Sleepiness <= 1 && state.Stiffness >= 0 && state.Stiffness <= 1))
                    return End(false);
                need = Mathf.Max(state.Fatigue, 1 - state.Energy);
                if (id != Id.Rest && !Prepare(body, leftRoom, rightRoom, state)) return End(false);
            }
            if (Side != 0 && ((Side > 0 ? leftRoom : rightRoom) < .36f ||
                id == Id.Stretch && Mathf.Min(leftRoom, rightRoom) < .32f)) return End(false);
            switch (id)
            {
                case Id.Rest:
                    if (last - advanced > 4) return End(false);
                    // 双臂放松且稳定才恢复。让下游驻足层依实际重心安排手与肩。
                    float load = Mathf.Max(body.LeftProgress, body.RightProgress);
                    float gain = .018f * elapsed * (1 - Mathf.InverseLerp(.15f, .45f, load));
                    credit += gain;
                    float capacity = Mathf.Lerp(.07f, .28f, need);
                    if (credit >= capacity)
                    {
                        var done = End(true);
                        done.Receipt.Recovery = gain;
                        return done;
                    }
                    return Offer(Still("rest"), credit / capacity, gain);
                case Id.Stretch:
                    return Stretch(body, elapsed, measured);
                case Id.Cover:
                case Id.Support:
                    return NearFace(body, elapsed, near);
                default:
                    return End(false);
            }
        }

        bool Prepare(M18Input s, float left, float right, Activity47State state)
        {
            if (s.GoalPending || Mathf.Abs(s.Facing) >= .62f || Mathf.Max(s.LeftProgress, s.RightProgress) > .43f)
                return false;
            // 伸展给负荷较重的一臂多一点空间。掩嘴与托腮优先使用轻松的一侧。
            float load = s.LeftProgress - s.RightProgress;
            bias = Mathf.Clamp01(Mathf.Abs(load) * 3);
            float preference = (id == Id.Stretch ? load : -load) - .15f * s.Facing;
            Side = left < .41f ? -1 : right < .41f ? 1 :
                preference + .11f * Mathf.Clamp(left - right, -1, 1) > 0 ? 1 : -1;
            float room = Side > 0 ? left : right;
            if (room < .41f || id == Id.Stretch && Mathf.Min(left, right) < .36f) return false;
            space = Mathf.InverseLerp(.40f, .88f, room);
            initialLow = Mathf.Min(s.LeftProgress, s.RightProgress);
            previousHeight = Side > 0 ? s.LeftProgress : s.RightProgress;
            if (id == Id.Stretch) need = state.Stiffness;
            if (id == Id.Cover) need = state.Sleepiness;
            lift = id == Id.Cover ? (Side < 0 ? .27f : .36f) : .084f;
            spread = id == Id.Cover ? -.81f : -.485f;
            return true;
        }

        static void Horizon(ref M18Plan p, M18Input s, float x, float y)
        {
            p.Look = M18Focus.Horizon;
            p.FollowWithHead = true;
            p.X = Mathf.Clamp01(s.ActorX + x * s.Height / s.Aspect);
            p.Y = Mathf.Clamp01(s.ActorY + y * s.Height);
        }

        Skill47Result NearFace(M18Input s, float dt, bool observed)
        {
            bool cover = id == Id.Cover;
            float high = Side > 0 ? s.LeftProgress : s.RightProgress;
            float other = Side > 0 ? s.RightProgress : s.LeftProgress;
            float strength = cover ? Mathf.InverseLerp(.46f, .91f, high) :
                Mathf.InverseLerp(.61f, .82f, high) * Mathf.InverseLerp(.19f, .38f, other);
            bool visible = observed && dt > 0 && strength > .5f;
            float distance = visible ? face.magnitude : float.PositiveInfinity;
            bool arrived = distance < (cover ? .069f : .084f);
            // 最多一次修正，避免对正在上升的腕部追逐投影误差。
            if (!arrived && !corrected && distance < .163f && Mathf.Abs(high - previousHeight) < .075f)
            {
                corrected = true;
                lift = Mathf.Clamp(lift + face.y * (cover ? 5.8f : 4.7f), .08f, cover ? .57f : .235f);
                spread = Mathf.Clamp(spread - Side * face.x * 4.6f, cover ? -1 : -.65f, cover ? -.52f : -.35f);
            }
            previousHeight = high;
            if (last - advanced > (credit > 0 ? 1.25 : 3.5)) return End(false);
            Supported = arrived && !cover;
            Breath = arrived && cover ? strength : 0;
            float effort = arrived ? strength * dt : 0;
            credit += effort;
            float enough = cover ? 1.36f : Mathf.Lerp(5, 13, need);
            var plan = Still(cover ? "stifle" : "ponder");
            plan.Focus = M18Focus.Hand;
            plan.Side = Side;
            plan.Reach = cover ? .93f : .96f;
            plan.Pair = cover ? 0 : .98f;
            plan.Brace = cover ? 0 : 1;
            plan.Spread = spread;
            plan.Lift = lift;
            plan.Depth = cover ? -.98f : -.94f;
            plan.Incline = cover ? .26f : .34f + .4f * need;
            plan.Bend = cover ? .12f : .33f + .19f * need;
            if (!s.Sense.Flow && s.Sense.Strength <= .02f)
                Horizon(ref plan, s, cover ? -.14f * Side : Mathf.Clamp(.26f * Side + s.Facing * .5f, -.42f, .42f),
                    cover ? -.04f - .27f * Breath : -.17f + .05f * need);
            float recovery = cover ? 0 : .007f * effort;
            if (credit < enough)
                return Offer(plan, dt > 0 ? .24f * strength + .76f * credit / enough : progress, recovery);
            var done = End(true);
            done.Receipt.Recovery = recovery;
            return done;
        }

        Skill47Result Stretch(M18Input s, float dt, bool measured)
        {
            if (Extension != null)
            {
                // ArmProgress saturates at the shoulder. Credit comes only from
                // the measured elbow opening, signed rise and final lowering.
                Extension.Advance(dt,s.GoalPending,need);
                if (Extension.Finished)
                    return Extension.Fulfilled ? End(true,.35f) : End(false);
                var managed = Still("stretch");
                managed.Focus = M18Focus.Hand;
                managed.Side = Side;
                Extension.Shape(ref managed,space,need);
                Unwind = measured ? Extension.Progress : 0;
                return Offer(managed,.20f * Unwind + .70f * Mathf.Clamp01(Extension.Credit / 1.35f));
            }
            if (last - advanced > 3.8) return End(false);
            float low = Mathf.Min(s.LeftProgress, s.RightProgress);
            if (releasing)
            {
                if (dt > 0 && Mathf.Max(s.LeftProgress, s.RightProgress) < .30f)
                    return End(true, .35f);
                return Offer(Still("rest"));
            }
            Unwind = measured && dt > 0 ? extension : 0;
            if (Unwind > .55f && low > .90f) credit += dt * Unwind;
            if (credit >= 1.35f)
            {
                releasing = true;
                return Offer(Still("rest"), .92f);
            }
            var p = Still("stretch");
            p.Focus = M18Focus.Hand;
            p.Side = Side;
            float extent = .43f * space + .57f * need;
            p.Reach = .94f + .06f * extent;
            p.Lift = 1;
            p.Pair = 1 - .025f * bias;
            p.Spread = .92f + .08f * space;
            p.Offset = -(.045f + .045f * bias) * Side;
            p.Depth = -.98f;
            p.Incline = .055f + .03f * (1 - extent);
            Horizon(ref p, s, -.09f * Side, -.25f - .18f * low);
            return Offer(p, dt > 0 ? .20f * Mathf.InverseLerp(initialLow, 1, low) + .65f * credit / 1.35f : progress);
        }

        Skill47Result Move(M18Input s, float left, float right, bool fresh, bool canTravel, float leftward)
        {
            if (s.Sense.Flow || s.Sense.Strength > .02f || s.SupportSide != 0) return End(false);
            var p = Still("relocate");
            if (fresh)
            {
                if (!canTravel || s.Walking || !s.Stable || s.GoalPending) return End(false);
                if (!(leftward >= 0 && leftward < float.PositiveInfinity)) return End(false);
                float direction = leftward > 0 ? -1 : right - left + .38f * s.Facing;
                if (Mathf.Abs(direction) < .02f) return End(false);
                float available = (direction > 0 ? right : left) - .39f;
                if (available < .30f) return End(false);
                originLeft = left;
                originRight = right;
                request = Mathf.Sign(direction) * Mathf.Min(available, leftward > 0 ? Mathf.Max(.30f, leftward) : .36f + .31f * Mathf.Clamp01(Mathf.Abs(direction)));
                return Offer(p, travel: request);
            }
            // 只给行走中的同向位移记功。转身、边界变化或迟到的历史票不能替代位移。
            float fromLeft = left - originLeft, fromRight = originRight - right;
            if (Mathf.Abs(fromLeft - fromRight) > .09f || last - advanced > 3.4) return End(false);
            float distance = Mathf.Min(fromLeft * Mathf.Sign(request), fromRight * Mathf.Sign(request));
            if (!s.Walking && !walked && Mathf.Abs(distance) > .08f) return End(false);
            if (s.Walking || walked)
            {
                if (distance - moved > .42f || distance < moved - .10f) return End(false);
                moved = Mathf.Max(moved, distance);
                if (!s.Walking && s.Stable && !s.GoalPending)
                    return moved >= Mathf.Abs(request) * .5f
                        ? End(true, .15f * Mathf.Clamp01(moved / Mathf.Abs(request))) : End(false);
            }
            walked |= s.Walking;
            return Offer(p, .9f * Mathf.Clamp01(moved / Mathf.Abs(request)));
        }
    }
}
#endif
