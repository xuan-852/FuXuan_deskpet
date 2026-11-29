using FuXuanPet.Core.M0;
using Newtonsoft.Json.Linq;

namespace FuXuanPet.Core.M2
{
    public sealed partial class ScreenAttention
    {
        // A repeat recall replaces presentation within the existing UserDirectCall lease.
        internal bool TryBeginIdleDialogue(double now, string source)
        {
            if (_control.Current.Authority == ControlAuthority.UserDirectCall) return true;
            if (Busy || !_control.TryTakeControl(ControlAuthority.UserDirectCall)) return false;

            string input = Log("UserInput", "user_call", now, source, _lastCommit);
            _controlEvent = Log("Arbiter", "dialogue_call_acquired", now, "UserDirectCall acquired control", input, _lastCommit);
            _responding = true;
            BeginReturn(now, _controlEvent);
            return true;
        }

        internal string RecordDialogue(string stage, double now, string reason, long turn, string priorDialogue)
        {
            return _trace.Record("Dialogue", stage, now, _control.Current.Epoch, _version, reason,
                new[] { priorDialogue, _controlEvent, _lastCommit },
                sample: new JObject { ["dialogueTurn"] = turn });
        }
    }
}
