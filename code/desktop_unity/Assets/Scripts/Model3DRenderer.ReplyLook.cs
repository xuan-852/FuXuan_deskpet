#if UNITY_EDITOR || FX_DAILY
using System;
using System.Globalization;
using System.IO;
using FuXuanPet.Core.M0;
using UnityEngine;
using H = UnityEngine.HumanBodyBones;

public partial class Model3DRenderer
{
    private ReplyLook _replyLook;

    // One signal: the native bridge has an active turn and its ChatManager is
    // actually waiting. No message, status text, screen or cursor is sampled.
    // Opt-in per isolated account. A name star shares only unclaimed frames.
    private sealed class ReplyLook : IPoseLayer, IDisposable
    {
        readonly Model3DRenderer r;
        readonly PeripheralLook look;
        readonly StreamWriter log;
        readonly Transform head;
        bool hadAim;
        int frame = -1;
        long epoch, bridgeEpoch;
        BridgeRuntime sourceBridge;
        bool OwnsTurn(BridgeRuntime bridge) =>
            bridge != null && bridge == sourceBridge && bridge.Online && bridge.Epoch == bridgeEpoch;
        bool bridgeTurn, waiting, allowed;

        public static ReplyLook Open(Model3DRenderer r)
        {
            if (!DailyMotion.ArrivalReview || !LifeReview.Enabled || LifeReview.Empty ||
                Application.isEditor ||
                ((r._starArray != null || Environment.GetEnvironmentVariable("FX_STAR_NAME") == "1") &&
                    r._starArray?.SharesConversation != true) ||
                !File.Exists(Path.Combine(DataPathConfig.DataRoot,"reply-look.enabled"))) return null;
            try { return new ReplyLook(r); }
            catch (IOException) { return null; }
            catch (UnauthorizedAccessException) { return null; }
        }

        ReplyLook(Model3DRenderer renderer)
        {
            r = renderer;
            head = r._animator.GetBoneTransform(H.Head);
            look = new PeripheralLook(r._bodyPoseCommit,r._motion,r._frontFacingYaw);
            log = new StreamWriter(File.Open(Path.Combine(DataPathConfig.DataRoot,"reply-look.csv"),
                FileMode.CreateNew, FileAccess.Write, FileShare.Read));
            log.WriteLine("wall,frame,turn,waiting,allowed,aim,m17,locomotion,authority,palm,weight,chestWeight," +
                "eyeX,eyeY,baseHeadX,baseHeadY,headX,headY,baseChestX,baseChestY,chestX,chestY," +
                "headDx,headDy,headDz,ik,armChange,layer,starPose,starFree,carry");
            r._bodyPoseCommit.RegisterLayer(this, FxPose.Role.Reply);
            r._bodyPoseCommit.PoseCommitted += Observe;
        }

        public bool CommittedThisFrame => hadAim && frame == Time.frameCount &&
            look.SampleFrame == frame;
        public int Order => look.Order;
        bool StarFree => r._starArray == null || r._starArray.AllowsListening;

        public void ApplyPose(PoseFrame pose)
        {
            // A reply, stop or direct call can arrive between gaze arbitration
            // and the final pose commit. Never apply the previous owner's aim.
            if (hadAim && (frame != Time.frameCount || !StarFree || r._screenAttention == null ||
                !OwnsTurn(BridgeRuntime.Instance) ||
                epoch != r._screenAttention.CurrentControl.Epoch ||
                r._screenAttention.CurrentControl.Authority != ControlAuthority.Autonomous ||
                r.ScreenOwnsPose || r._desktopGrab || r._pet.isDragging || r._pet.isPaused ||
                ToolConfirmManager.HasPending))
                Revoke();
            look.ApplyPose(pose);
        }

        public void Revoke()
        {
            hadAim = allowed = false;
            sourceBridge = null;
            // Keep this frame's observed turn flags even on a rejected request.
            // The authorization and pose state are invalidated immediately.
            look.Release();
        }

        public bool Present(bool available)
        {
            frame = Time.frameCount;
            var bridge = BridgeRuntime.Instance;
            var chat = bridge != null ? bridge.GetComponent<ChatManager>() : null;
            bridgeTurn = bridge != null && bridge.Online && bridge.ActiveTurn != null;
            waiting = chat != null && chat.IsWaiting;
            var token = r._screenAttention.CurrentControl;
            // The Bridge can stop a question without changing local locomotion authority.
            if (hadAim && (epoch != token.Epoch || !OwnsTurn(bridge))) Revoke();
            epoch = token.Epoch;
            allowed = available && token.Authority == ControlAuthority.Autonomous &&
                !r.ScreenOwnsPose && !r.DialogueActive && !r._desktopGrab && !r._pet.isPaused &&
                !r._motion.HasPhysicalControl && !r._motion.MaintainsPosture &&
                StarFree && r._reader == null && r._glance == null &&
                !r._bodyPoseCommit.PresentingSeed && !ToolConfirmManager.HasPending &&
                r._m18Plan.Reach <= .001f && r._m18Plan.Pair <= .001f &&
                chat != null && chat.Stage != ChatManager.RequestStage.RunningTool;
            if (!allowed)
            {
                Revoke();
                return false;
            }
            bool attend = bridgeTurn && waiting;
            if (attend)
            {
                sourceBridge = bridge;
                bridgeEpoch = bridge.Epoch;
            }
            if (!attend && (!hadAim || look.Response.TorsoWeight < .002f && look.Response.Weight < .002f))
            {
                if (hadAim) Revoke();
                return false;
            }

            // The orthographic camera defines the viewer-facing direction.
            // Neither the window position nor the user's location is inferred.
            look.FaceViewer(attend,head.position,-r._overlayCamera.transform.forward,
                r._lookAtController.CurrentEyeAnglesDeg,Time.realtimeSinceStartupAsDouble,
                epoch, Time.deltaTime);
            hadAim = true;
            r._m18Gaze = true;
            return true;
        }

        void Observe(IPoseSource source)
        {
            if (source != r._motion || r._m17 == null) return;
            look.Observe(r._animator);
            bool sampled = frame == Time.frameCount;
            if (hadAim && !sampled) Revoke();
            var delta = head.position - r._bodyPoseCommit.transform.position - look.MarkerOrigin;
            var eyes = r._lookAtController.CurrentEyeAnglesDeg;
            log.WriteLine(string.Format(CultureInfo.InvariantCulture,
                "{0:F6},{1},{2},{3},{4},{5},{6},{7},{8},{9},{10:F4},{11:F4},{12:F3},{13:F3}," +
                "{14:F3},{15:F3},{16:F3},{17:F3},{18:F3},{19:F3},{20:F3},{21:F3}," +
                "{22:F5},{23:F5},{24:F5},{25},{26:F3},{27},{28:F5},{29},{30:F4}",
                Time.realtimeSinceStartupAsDouble,Time.frameCount,sampled && bridgeTurn ? 1:0,
                sampled && waiting ? 1:0,sampled && allowed ? 1:0,sampled && hadAim ? 1:0,
                r.M17Active ? 1:0,r._motion.ActivePoseSourceId == PoseSourceId.Locomotion ? 1:0,
                r._screenAttention.CurrentControl.Authority,r._starArray != null ? 1:0,
                look.Response.Weight,look.Response.TorsoWeight,eyes.x,eyes.y,look.BaseHead.x,look.BaseHead.y,
                look.MeasuredHead.x,look.MeasuredHead.y,look.BaseChest.x,look.BaseChest.y,
                look.MeasuredChest.x,look.MeasuredChest.y,delta.x,delta.y,delta.z,r._m17.Balance.LegSolves,
                look.ElbowTurn + look.WristTurn + look.RightElbowTurn + look.RightWristTurn,
                look.SampleFrame == Time.frameCount ? 1:0,
                r._starArray?.NamePoseWeight ?? 0f, StarFree ? 1:0, r._starArray?.ListeningCarry ?? 0f));
            if (Time.frameCount % 12 == 0) log.Flush();
        }

        public void Dispose()
        {
            if (r._bodyPoseCommit != null)
            {
                r._bodyPoseCommit.PoseCommitted -= Observe;
                r._bodyPoseCommit.UnregisterLayer(this);
            }
            log.Dispose();
        }
    }
}
#endif
