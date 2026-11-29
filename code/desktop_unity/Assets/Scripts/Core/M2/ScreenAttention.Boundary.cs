using Newtonsoft.Json.Linq;

namespace FuXuanPet.Core.M2
{
    public sealed partial class ScreenAttention
    {
        internal string RecordStage(string stage, double now, string reason, string prior, JObject sample)
        {
            return _trace.Record("DesktopStageSpace", stage, now, _control.Current.Epoch, _version,
                reason, new[] { prior, _lastCommit, _controlEvent }, commandId: _active?.Sequence, sample: sample);
        }
    }
}
