#if UNITY_EDITOR || FX_DAILY
using UnityEngine;

namespace FuXuanPet.Core.M4
{
    // Finger residual for the research player. SOMA provides the moving arm and
    // wrist, but no individual digit channels. All distances below are relative
    // to the current rig. An object in sight is NOT evidence of contact.
    public sealed class AstralHand
    {
        Vector3 _lastArm, _armVelocity;
        float _cup;
        bool _tracked;
        float _precision, _aperture, _gather, _engagement;
        Vector4 _fan, _extension, _curl;
        public float Roll { get; private set; }
        public float Bend { get; private set; }
        public float Engagement => _engagement;
        public float ThumbOpposition => 23f * _precision - 12f * _aperture + 8f * _gather + 11f * _cup;
        public float ThumbFlexion => 15f * _precision + 13f * _gather + 6f * _cup;

        public void Reset()
        {
            _tracked = false;
            _armVelocity = default;
            _cup = 0;
            Roll = Bend = _precision = _aperture = _gather = _engagement = 0;
            _fan = _extension = _curl = default;
        }

        static float Rise(float a, float b, float x) =>
            Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(a, b, x));

        // A palm and knuckle line are preferable to fixed local axes as the hand
        // rolls over. Work relative to the moving shoulder so desktop travel and
        // advancing towards the camera cannot be mistaken for reaching.
        public void Observe(bool left, M18Plan plan, Vector3 wrist, Vector3 shoulder, Vector3 elbow,
            Vector3 palm, Vector3 inward, Vector3 star, bool visible, float dt, bool life = false,
            Quaternion? torso = null, Vector3? oppositeWrist = null, Vector3? viewpoint = null)
        {
            Vector3 arm = wrist - shoulder;
            float span = Vector3.Distance(wrist, elbow) + Vector3.Distance(elbow, shoulder);
            float length = palm.magnitude;
            if (!(span > .01f && length > .001f && inward.sqrMagnitude > .5f && dt > 0f))
            {
                Reset();
                return;
            }

            // A change in torso orientation is not a sweep of either hand.
            // Keep both the derivative and its history in the same moving frame.
            Quaternion basis = torso ?? Quaternion.identity;
            Vector3 localArm = Quaternion.Inverse(basis) * arm;
            Vector3 delta = localArm - _lastArm;
            bool continuous = _tracked && dt <= .12f && delta.sqrMagnitude < span * span * .09f;
            _tracked = true;
            _lastArm = localArm;
            dt = Mathf.Min(dt, .1f);
            _armVelocity = continuous ? Vector3.Lerp(_armVelocity, Vector3.ClampMagnitude(delta / (dt * span), 3f),
                1f - Mathf.Exp(-dt * 16f)) : Vector3.zero;
            Vector3 velocity = basis * _armVelocity;

            int side = left ? 1 : -1;
            float cooperation = Mathf.Clamp01(plan.Pair);
            float share = plan.Side == side ? 1f : plan.Side == -side ? cooperation : 0f;
            float request = Rise(0, .72f, plan.Reach * share);
            float raised = Rise(.1f, .83f, 1f + arm.y / span);
            float rising = Mathf.Clamp01(velocity.y);
            float dropping = Mathf.Clamp01(-velocity.y);
            float sweep = Mathf.Clamp01(velocity.magnitude);
            float response = Mathf.Clamp01(.42f * request + (.72f + .24f * request) * raised);
            float risk = Mathf.Clamp01(left ? plan.LeftRisk : plan.RightRisk);
            float intent = response * (1f - .75f * risk);
            Vector3 toward = star - wrist;
            bool offering = life && plan.Motive == "remind" && plan.Side == side;
            bool targeted = !offering && visible && plan.Focus == M18Focus.Object && share > 0f &&
                            toward.sqrMagnitude > 1e-7f && toward.sqrMagnitude < span * span * 4f;
            float near = targeted ? 1f - Rise(1.55f, 3.8f, toward.magnitude / length) : 0f;
            float approaching = targeted ? Mathf.Clamp01(Vector3.Dot(velocity, toward.normalized)) : rising;

            Vector3 axis = palm / length;
            Vector3 forearm = (wrist - elbow).normalized;
            Vector3 radialSide = Vector3.Cross(axis, inward).normalized * side;
            // Use the ray from the knuckles, not the wrist. Softening by a
            // fraction of palm length keeps it continuous through the target.
            Vector3 toFinger = toward - palm;
            Vector3 aim = targeted ? toFinger / Mathf.Max(.65f * length, toFinger.magnitude) : Vector3.zero;
            float radial = Vector3.Dot(aim, radialSide);
            float alignment = Mathf.Max(0f, Vector3.Dot(forearm, aim));
            float retreat = Mathf.Clamp01(Mathf.Max(dropping, -Vector3.Dot(velocity, forearm)));
            float release = Mathf.Max(retreat, Mathf.Clamp01(-Vector3.Dot(velocity, aim)));
            float guide = plan.Side == side ? 1f : 0f;
            float cradle = (1f - guide) * cooperation;
            // Independent roles even at full cooperation. The leading fingers
            // select a point while the other hand makes space for the object.
            float broad = Mathf.Clamp01(cooperation * (.95f - .47f * guide) +
                .42f * approaching + .25f * rising);
            float precise = intent * share * (1f - .85f * broad) * (.72f + .28f * near)
                          * (1f - .55f * release);
            float open = intent * Mathf.Clamp01(broad + .18f * (1f - share) + .23f * near)
                       * (1f - .85f * release);
            float gather = Mathf.Clamp01(.62f * release + .24f * sweep + risk * response +
                .24f * raised * (1f - share));
            // Palm-up presentation depends on how far the arm actually got.
            // A request with a low wrist cannot point at an absent object.
            float display = offering ? raised * (1f - risk) * (1f - .8f * release) : 0;
            if (life)
            {
                float loose = (1f - raised) * (1f - risk);
                gather *= 1f - .65f * Mathf.Max(display, loose);
                open = Mathf.Max(open, .13f * loose);
                // A small, precise mark calls for fingertip separation. Keep
                // the risk, retreat and measured elevation in control.
                if (plan.Motive=="recall" && plan.Side==side)
                {
                    float fine=intent*(1-.74f*release)*raised;
                    precise=Mathf.Max(precise,fine);
                    gather=Mathf.Lerp(gather,.48f,fine);
                    open*=1-.79f*fine;
                }
                if (plan.Look==M18Focus.Wing && plan.Side==side)
                {
                    // Leave the index free while folding its neighbours in.
                    precise = .86f*raised*(1-risk);
                    open = .14f*raised;
                    gather = .29f*raised;
                }
                if (plan.Brace > 0)
                {
                    float fold = plan.Brace * (plan.Side == side ? raised : .63f);
                    precise *= 1 - fold;
                    gather = Mathf.Lerp(gather,plan.Side == side ? 1.46f : .56f,fold);
                    open *= 1 - fold*.92f;
                }
                if (plan.Carrying)
                {
                    precise = 0;
                    gather = Mathf.Clamp01(.27f + .14f * cradle + .27f*sweep);
                    open = .04f * (1-risk);
                }
                if (plan.Motive == "stifle" && plan.Side == side)
                {
                    precise = 0;
                    open *= .22f;
                    gather = Mathf.Max(gather, .95f * raised);
                }
                if (offering)
                {
                    precise = 0;
                    open = Mathf.Max(.13f * loose, .55f * display);
                }
            }
            // A wrist gathered towards the body has no external point
            // to indicate. Ease the outer fingers in as the arm settles.
            float tuck = life && plan.Carrying && !targeted ?
                raised * share * (1-cooperation) * (1-.65f*rising) : 0;
            gather=Mathf.Lerp(gather,.84f-.26f*dropping,tuck);
            // Let the ulnar side round as the hands draw together or the
            // elbow folds. Proximity is a shaping cue only, never a grip.
            float cupping = 0f, soften = 0f, rest = 0f;
            Vector3 restNormal = Vector3.up;
            if (life)
            {
                float close = oppositeWrist.HasValue ?
                    1f - Rise(1.5f, 4.2f, Vector3.Distance(wrist, oppositeWrist.Value) / length) : 0;
                // In free space the hand can spread. Near her own body,
                // relax the tips and let the higher palm face the lower
                // one. A known destination keeps its own approach normal.
                if (!targeted && !offering && plan.Brace == 0)
                {
                    float folded = 1f - Rise(.48f, .89f, arm.magnitude / span);
                    float shared = plan.Carrying ? cooperation * share : 0;
                    // A single reaching hand still needs an independent index.
                    // Only soften that precision as the partner joins it.
                    float awayFromSide = Rise(.11f, .41f, 1 + arm.y / span);
                    rest = shared * awayFromSide * (1 - .35f * sweep);
                    soften = Mathf.Max(folded * cooperation * raised * (1 - .54f * sweep), rest);
                    if (oppositeWrist.HasValue && shared > 0)
                    {
                        Vector3 gap = oppositeWrist.Value - wrist;
                        float upper = Rise(-.9f, 1.25f, -gap.y / length);
                        Vector3 inside = gap / Mathf.Max(length, gap.magnitude) -
                            .72f * Vector3.ProjectOnPlane(arm,Vector3.up).normalized;
                        restNormal = Vector3.Lerp(restNormal, inside.normalized, .42f + .58f * upper);
                    }
                    gather = Mathf.Lerp(gather, .69f + .19f * cradle + .29f * rest, soften);
                    open *= 1 - .86f * soften;
                    precise *= 1 - .78f * soften;
                }
                float drawing = Rise(.09f, .9f, -Vector3.Dot(velocity, arm.normalized));
                cupping = raised * Mathf.Clamp01(close * (.69f + .31f * cradle) + .64f * drawing)
                    * (1f - .8f * Mathf.Clamp01(precise + open)) * (1f - risk);
            }
            _cup = Mathf.Lerp(_cup, cupping, 1f - Mathf.Exp(-dt * (cupping > _cup ? 13f : 5f)));
            float blend = 1f - Mathf.Exp(-dt * 11f);
            _engagement = Mathf.Lerp(_engagement, response, blend);
            _precision = Mathf.Lerp(_precision, precise, blend);
            _aperture = Mathf.Lerp(_aperture, open, blend);
            _gather = Mathf.Lerp(_gather, gather, blend);
            float extension = intent * Mathf.Max(share, .65f * raised) * (1f - .72f * release);
            if (life && plan.Motive == "stifle" && plan.Side == side)
                extension *= 1 - .78f*raised;
            if (life && plan.Brace>0) extension *= 1-plan.Brace*(plan.Side==side ? .83f : .48f);
            extension*=(1-.89f*tuck)*(1-.87f*soften);
            RefineDigits(dt, precise, open, gather, extension, radial, alignment, cradle);

            Vector3 normal = targeted ? toward.normalized : Vector3.up;
            // Projected torque goes continuously to zero for targets along
            // the arm, unlike a signed angle which can flip by 180 degrees.
            if (life && plan.Brace>0 && plan.Side==side)
            {
                // Face the palm inward toward the chin. The torque falls
                // off as the palm and the body-space normal align.
                Vector3 support = Vector3.up - Vector3.right*side + Vector3.forward*.77f;
                normal = Vector3.Lerp(normal,support.normalized,plan.Brace*raised);
            }
            normal=Vector3.Lerp(normal,restNormal,Mathf.Clamp01(1.35f*rest));
            normal=Vector3.Lerp(normal,-arm.normalized,tuck);
            // If this palm itself has become the focus, orient its visible
            // surface toward her eyes. A withdrawal smoothly loses that bias.
            if (life && viewpoint.HasValue && plan.Look==M18Focus.Hand &&
                plan.Focus==M18Focus.Hand && !plan.Carrying && plan.Brace==0 && !targeted)
            {
                Vector3 toEye = viewpoint.Value - wrist;
                float facing = raised * share * (1 - release) * (1 - risk);
                normal = Vector3.Lerp(normal,toEye / Mathf.Max(length,toEye.magnitude),facing);
            }
            float torque = Vector3.Dot(axis, Vector3.Cross(inward, normal));
            float roll = (48f + 17f*rest) * torque * Mathf.Max(intent,rest*(1-risk)) * (1f + .32f * display);
            float bend = intent * (17f * Vector3.Dot(axis, normal) - 10f * rising)
                       + 7f * dropping + 10f * _precision;
            // Use the available wrist flexion to turn the fingertips in.
            // Preserve a relaxed arc where the other wrist is out of reach.
            if (rest>0 && oppositeWrist.HasValue)
            {
                Vector3 across = oppositeWrist.Value - wrist;
                float towardPalm = Vector3.Dot(inward,across) / Mathf.Max(length,across.magnitude);
                bend = Mathf.Lerp(bend, 20f*towardPalm + 9f*cradle, rest*(1-risk));
            }
            Roll = Mathf.Lerp(Roll, roll, blend);
            Bend = Mathf.Lerp(Bend, Mathf.Clamp(bend, -18f, 21f), blend);
        }

        void RefineDigits(float dt, float precise, float open, float gather, float extension,
            float radial, float alignment, float cradle)
        {
            // Shift the fine reach from the index toward the middle when the
            // object lies beyond the palm's centre. Ring and little follow
            // gradually as a coupled pair instead of releasing on the same tick.
            float towardMiddle = Rise(.06f, .86f, -radial) * (1f - .5f * alignment);
            for (int i = 0; i < 4; i++)
            {
                float u = i / 3f;
                float spread = 1f - 2f * u;
                float select = Mathf.Clamp01(1f - Mathf.Abs(i - .78f * towardMiddle));
                float flex = (10f + 13f * u) * gather + (7f + 6f * cradle) * u * open +
                    precise * (19f * u + 19f * (1f - select)) +
                    _cup * (2f + 13f * u);
                float fan = spread * (3f * extension + 15f * open) +
                    Mathf.Max(0, spread) * (9f + 4f * radial) * precise;

                // Opening propagates radially outwards. On withdrawal the
                // ulnar pair gathers first and is last to relax. No pose clock.
                float openingRate = 15f - 9f * u;
                float closingRate = 10f + 6f * u;
                float curlRate = flex > _curl[i] ? closingRate : openingRate;
                float fanRate = Mathf.Abs(fan) > Mathf.Abs(_fan[i]) ? openingRate : closingRate;
                _curl[i] = Mathf.Lerp(_curl[i], flex, 1f - Mathf.Exp(-dt * curlRate));
                _fan[i] = Mathf.Lerp(_fan[i], fan, 1f - Mathf.Exp(-dt * fanRate));
                _extension[i] = Mathf.Lerp(_extension[i], extension, 1f - Mathf.Exp(-dt *
                    (extension > _extension[i] ? openingRate : closingRate)));
            }
        }

        public float Fan(int digit) => _fan[digit];

        // Cap the activity-level curl before adding moving fingertip detail.
        // Resting hands should not inherit a chin support or sleeve grip.
        public float FreeCurl(int digit, float requested, float relaxed) =>
            Curl(digit, Mathf.Min(requested, relaxed * Mathf.Lerp(.43f, .88f, _engagement)));

        // A pre-flexed source pose already supplies part of the arc. Only
        // relax existing positive flexion, never straighten past the palm.
        public static float FreeJoint(float request, float flexionSine, float free)
        {
            float preflexion = Mathf.Asin(Mathf.Clamp01(flexionSine)) * Mathf.Rad2Deg;
            return request - .78f * Mathf.Clamp01(free) * preflexion;
        }

        public float Curl(int digit, float relaxed) =>
            Mathf.Clamp(relaxed * (1f - .68f * _extension[digit]) + _curl[digit], 0f, 46f);
    }
}
#endif
