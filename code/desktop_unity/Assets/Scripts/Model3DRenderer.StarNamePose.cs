#if UNITY_EDITOR || FX_DAILY
using System;
using System.Globalization;
using System.IO;
using FuXuanPet.Core.M0;
using FuXuanPet.StarArray;
using UnityEngine;
using H = UnityEngine.HumanBodyBones;

public partial class Model3DRenderer
{
    sealed partial class StarArrayHost
    {
#if FX_DAILY && UNITY_STANDALONE_WIN && !UNITY_EDITOR
        Vector3 headRestAxis, neckRestAxis, leftRestAxis, rightRestAxis;
        float support, follow, focus;
        Vector3 gazePoint, gazeVelocity;
        bool gazeValid;
        readonly H[] blended = {
            H.Chest, H.Neck, H.Head, H.LeftEye, H.RightEye, H.LeftShoulder, H.LeftUpperArm, H.LeftLowerArm, H.LeftHand,
            H.RightShoulder, H.RightUpperArm, H.RightLowerArm, H.RightHand
        };
        readonly Quaternion[] handoff = new Quaternion[13];
        float outgoing;
        bool haveVisible;

        // The selectable star can coexist with a conversation. Selection, the
        // actual palm, and even a fading pose keep priority until settled.
        public bool SharesConversation => ArrivalStar && !lifeRequested;
        public float NamePoseWeight => Mathf.Max(Mathf.Max(focus, support), outgoing);
        public bool AllowsListening => SharesConversation && support <= 0f && outgoing <= 0f &&
            engine.Phase == StarArrayPhase.Idle && !engine.ShowingName &&
            (nameRequest == null ? focus <= 0f : HoldingConversation && !pointed.Accepted);

        // Keep one pose seed, not two simultaneous gaze targets. A short reply
        // can finish before the old star fixation would have decayed naturally.
        static readonly H[] listeningBones = { H.Spine, H.Chest, H.Neck, H.Head, H.LeftEye, H.RightEye };
        readonly Quaternion[] listeningSeed = new Quaternion[listeningBones.Length];
        readonly Quaternion[] lastPose = new Quaternion[listeningBones.Length];
        PointedQuestion previousQuestion;
        int previousPoseFrame = -1;
        double previousPoseTime;
        bool previousListening;
        public float ListeningCarry { get; private set; }

        void BlendConversation(PoseFrame f, bool available)
        {
            // The first bridge poll can stall the player. Integrate actual adjacent
            // pose times, not the previous frame's Unity dt. Cap long stalls.
            double now = Time.realtimeSinceStartupAsDouble;
            float elapsed = Mathf.Clamp((float)(now - previousPoseTime), 0f, .04f);
            previousPoseTime = now;
            bool sameOwner = available && pointed != null && nameRequest != null &&
                !r._pet.isPaused && !r._desktopGrab && !r.ScreenOwnsPose && !ToolConfirmManager.HasPending &&
                r._screenAttention.CurrentControl.Epoch == nameRequest.epoch;
            bool listening = r._replyLook?.CommittedThisFrame == true;
            if (!sameOwner || previousQuestion != pointed || previousPoseFrame != Time.frameCount - 1)
                ListeningCarry = 0f;
            else if (listening != previousListening)
            {
                // No carry on interruption, loss of authority or a different turn.
                ListeningCarry = listening || pointed.Accepted ? 1f : 0f;
                if (ListeningCarry > 0f) Array.Copy(lastPose, listeningSeed, lastPose.Length);
                elapsed = 0f;
            }
            previousQuestion = sameOwner ? pointed : null;
            previousPoseFrame = Time.frameCount;
            previousListening = listening;
            if (!sameOwner) return;
            ListeningCarry = Mathf.MoveTowards(ListeningCarry, 0f, elapsed / .24f);
            float mix = Mathf.SmoothStep(0f, 1f, ListeningCarry);
            for (int i = 0; i < listeningBones.Length; i++)
            {
                H bone = listeningBones[i];
                if (!f.HasBone(bone)) continue;
                if (mix > 0f) f.SetRotation(bone, Quaternion.Slerp(f.GetRotation(bone), listeningSeed[i], mix));
                lastPose[i] = f.GetRotation(bone);
            }
        }

        void InitNamePose()
        {
            if (!nameMode) return;
            var reference = r._modelRoot.transform.TransformDirection(r._proceduralMotion.LocalCharacterForward);
            Vector3 Bind(H bone)
            {
                var t = r._animator.GetBoneTransform(bone);
                return t == null ? Vector3.zero : t.InverseTransformDirection(reference).normalized;
            }
            headRestAxis = Bind(H.Head);
            neckRestAxis = Bind(H.Neck);
            leftRestAxis = Bind(H.LeftEye);
            rightRestAxis = Bind(H.RightEye);
        }

        // Aim using the avatar's own neutral face axes, after the parent rotations.
        // The position remains fixed; all updates go through the shared PoseFrame.
        static void AimNameBone(PoseFrame f, H id, Vector3 axis, Vector3 point, float gain, float limit)
        {
            if (axis.sqrMagnitude < .1f || !f.HasBone(id)) return;
            var world = f.WorldMatrix(id);
            var delta = Quaternion.FromToRotation(world.rotation * axis, point - (Vector3)world.GetColumn(3));
            delta.ToAngleAxis(out float angle, out Vector3 turn);
            if (angle > 180f) angle -= 360f;
            if (Mathf.Abs(angle) > .001f)
                f.AddWorldRotation(id, turn, Mathf.Clamp(angle * gain, -limit, limit));
        }

        bool ApplyNamePose(PoseFrame f, bool available, ControlAuthority owner, float dt)
        {
            if (!nameMode) return false;
            if (r._replyLook?.CommittedThisFrame == true && HoldingConversation && !pointed.Accepted)
                focus = 0f;
            bool applied = ApplyStarPose(f, available, owner, dt);
            if (r._replyLook != null) BlendConversation(f, available);
            return applied;
        }

        int cradleSolvedFrame = -1;

        bool ApplyStarPose(PoseFrame f, bool available, ControlAuthority owner, float dt)
        {
            cradleSolvedFrame = -1;
            bool attending = engine.ShowingName && nameRequest != null;
            bool looking = nameRequest != null && (!HoldingConversation ||
                (pointed.Accepted && view.NameStar.HasValue && ReadingOwnAnswer()));
            if (!available)
            {
                support = follow = focus = 0;
                gazeValid = false;
                // The incoming direct call owns the new target immediately. Decay only
                // the previous visible joint offsets, never continue the old goal.
                if (owner == ControlAuthority.UserDirectCall && r.M17Active && !r._pet.isDragging &&
                    !r._pet.isPaused && !r._motion.HasPhysicalControl && !SystemTrayManager.LifeHidden)
                {
                    if (haveVisible) outgoing = 1f;
                    haveVisible = false;
                    if (outgoing > .001f)
                    {
                        // Ease from the last applied pose. The face is free to turn to
                        // the caller before the heavier forearm has finished settling.
                        outgoing = Mathf.MoveTowards(outgoing, 0f, dt * 1.85f);
                        float arms = Mathf.SmoothStep(0, 1, outgoing);
                        float face = Mathf.SmoothStep(0, 1, (outgoing-.35f)/.65f);
                        for (int i = 0; i < blended.Length; i++)
                            if (f.HasBone(blended[i]))
                            {
                                H bone = blended[i];
                                bool head = bone == H.Head || bone == H.Neck || bone == H.LeftEye || bone == H.RightEye;
                                f.SetRotation(bone, Quaternion.Slerp(f.GetRotation(bone), handoff[i], head ? face : arms));
                            }
                    }
                }
                else { haveVisible = false; outgoing = 0f; }
                return true;
            }
            outgoing = 0f;
            support = Mathf.MoveTowards(support, attending ? 1f : 0f, dt * 1.57f);
            focus = Mathf.MoveTowards(focus, looking ? 1f : 0f, dt * 2.95f);
            follow = Mathf.MoveTowards(follow, attending ? engine.State.WeaveProgress : 0f, dt * 1.4f);
            if (focus <= 0 && support <= 0)
            {
                gazeValid = haveVisible = false;
                gazeVelocity = Vector3.zero;
                return true;
            }
            if (!f.HasBone(H.Head) || !f.HasBone(H.Chest) || !f.HasBone(H.LeftUpperArm) ||
                !f.HasBone(H.RightUpperArm) || !f.HasBone(H.LeftHand)) return true;
            Vector3 P(H bone) => f.WorldMatrix(bone).GetColumn(3);
            float lift = Mathf.SmoothStep(0, 1, support);
            float gaze = Mathf.SmoothStep(0, 1, focus);
            float read = Mathf.SmoothStep(0, 1, follow);
            Vector3 target = view.NameStar ?? (P(H.Head) + new Vector3(.48f,.12f,-.32f));
            if (attending)
            {
                var hand = MeasureHand(true);
                // Follow acquisition, the physical hand and finally the moving cloud.
                float lit = Mathf.SmoothStep(0, 1, Mathf.InverseLerp(.03f, .76f, engine.KindleCharge));
                target = Vector3.Lerp(target, hand.Palm + Vector3.up * .06f, lit);
                target = Vector3.Lerp(target, engine.FormationCenter, Mathf.Sqrt(read));
            }
            if (!gazeValid) { gazePoint = target; gazeValid = true; }
            if (looking) gazePoint = Vector3.SmoothDamp(gazePoint, target, ref gazeVelocity, .132f, 2.3f, dt);

            // The chest takes the first part of the turn. The head and eyes
            // compensate the remaining angle in their actual current frames.
            var aim = gazePoint - P(H.Head);
            float bodyYaw = Mathf.Clamp(Mathf.Atan2(-aim.x,-aim.z)*Mathf.Rad2Deg * .21f, -13f, 13f);
            f.AddWorldRotation(H.Chest,Vector3.up,bodyYaw * lift);
            f.AddWorldRotation(H.Chest,Vector3.forward,2.8f * lift);
            AimNameBone(f,H.Neck,neckRestAxis,gazePoint,.32f*gaze,13f*gaze);
            AimNameBone(f,H.Head,headRestAxis,gazePoint,.80f*gaze,30f*gaze);
            AimNameBone(f,H.LeftEye,leftRestAxis,gazePoint,gaze,12f*gaze);
            AimNameBone(f,H.RightEye,rightRestAxis,gazePoint,gaze,12f*gaze);

            var chest = P(H.Chest);
            var fromChest = engine.FormationCenter - chest;
            // One hand supports the weight. Its bearing follows the array, with a
            // little reserve at the elbow. The other remains near the sternum.
            float bearing = Mathf.Clamp(fromChest.x, .30f, .52f);
            float reach = Mathf.Lerp(.235f, bearing * .78f, read);
            float up = Mathf.Lerp(-.052f,.017f,read);
            f.AddWorldRotation(H.LeftShoulder, Vector3.forward, (4f + read * 4f) * lift);
            f.AddWorldRotation(H.RightShoulder, Vector3.forward, 3f * lift);
            var cradle = chest + new Vector3(reach,up,Mathf.Lerp(-.332f,-.269f,read));
            Vector3 palmDirection = new Vector3(.71f,.28f+.11f*read,-.55f+.13f*read).normalized;
            if (PalmCradle.TrySolve(f, cradle, palmDirection, engine.FormationCenter, lift*.95f, read))
                cradleSolvedFrame = Time.frameCount;
            else
                SolveArm(f,true,cradle,palmDirection,lift*.95f);
            Vector3 rest = chest + new Vector3(-.071f,-.08f,-.18f);
            Vector3 guide = Vector3.Lerp(chest + new Vector3(.09f,-.038f,-.24f), rest, read);
            Vector3 direction = Vector3.Lerp(new Vector3(.70f,.41f,-.49f),
                                              new Vector3(.62f,.66f,-.12f),read).normalized;
            SolveArm(f,false,guide,direction,lift * (.77f-.22f*read));
            for (int i=0;i<blended.Length;i++)
                if (f.HasBone(blended[i])) handoff[i]=f.GetRotation(blended[i]);
            haveVisible = true;
            return true;
        }

        void ObserveNamePose(double now, StarHandState hand)
        {
            if (!nameMode || r._animator == null) return;
            var head = r._animator.GetBoneTransform(H.Head);
            var l = r._animator.GetBoneTransform(H.LeftEye);
            var h = r._animator.GetBoneTransform(H.RightEye);
            var right = r._animator.GetBoneTransform(H.RightHand);
            if (head == null || right == null) return;
            var eyes = l && h ? (l.position + h.position)*.5f : head.position;
            var forward = head.TransformDirection(headRestAxis);
            var sight = l && h ? (l.TransformDirection(leftRestAxis)+h.TransformDirection(rightRestAxis)).normalized : forward;
            bool selected = WaitingForAnswer && pointed.Accepted && view.NameStar.HasValue;
            var ray = (selected ? view.NameStar.Value : engine.FormationCenter) - eyes;
            var error = Vector3.Angle(sight,ray);
            // The overlay reads the last visible rig before this frame's
            // BodyPoseCommit. Never credit an older solve to a later frame.
            var wrist = r._animator.GetBoneTransform(H.LeftHand);
            var index = r._animator.GetBoneTransform(H.LeftIndexProximal);
            var middle = r._animator.GetBoneTransform(H.LeftMiddleProximal);
            var little = r._animator.GetBoneTransform(H.LeftLittleProximal);
            string palmUp = "";
            if (wrist && index && middle && little &&
                PalmCradle.TryLeftNormal(middle.position - wrist.position, index.position - little.position, out var n))
                palmUp = n.y.ToString("F5", CultureInfo.InvariantCulture);
            bool solved = cradleSolvedFrame >= 0 && cradleSolvedFrame == Time.frameCount - 1;
            var row = FormattableString.Invariant($"{now:F4},{engine.Phase},{support:F3},{follow:F3},{(l && h ? 1 : 0)},{Vector3.Angle(forward,ray):F2},{error:F2},{forward.x:F3},{sight.x:F3},{ray.normalized.x:F3},{hand.Palm.x:F5},{hand.Palm.y:F5},{hand.Palm.z:F5},{right.position.x:F5},{right.position.y:F5},{right.position.z:F5},{(selected ? 1 : 0)},{focus:F3},{(solved ? 1 : 0)},{palmUp}\n");
            try { File.AppendAllText(Path.Combine(Path.GetDirectoryName(csvPath),"name-pose.csv"),row,utf8NoBom); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
#else
        public float ListeningCarry => 0f;
        public bool SharesConversation => false;
        public float NamePoseWeight => 0f;
        public bool AllowsListening => false;
        void InitNamePose() { }
        bool ApplyNamePose(PoseFrame f, bool available, ControlAuthority owner, float dt) => false;
#endif
    }
}
#endif
