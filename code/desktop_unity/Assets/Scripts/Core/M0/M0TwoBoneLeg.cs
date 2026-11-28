using UnityEngine;

namespace FuXuanPet.Core.M0
{
    internal sealed class M0TwoBoneLeg
    {
        private readonly Transform _thigh;
        private readonly Transform _shin;
        private readonly Transform _foot;
        private readonly float _thighLength;
        private readonly float _shinLength;

        public M0TwoBoneLeg(Transform thigh, Transform shin, Transform foot)
        {
            _thigh = thigh;
            _shin = shin;
            _foot = foot;
            _thighLength = Vector3.Distance(thigh.position, shin.position);
            _shinLength = Vector3.Distance(shin.position, foot.position);
        }

        public float Solve(Vector3 ankle, Vector3 forward, float weight, Quaternion? plantedRotation = null)
        {
            Vector3 hip = _thigh.position;
            Vector3 previousKnee = _shin.position;
            Vector3 previousAnkle = _foot.position;
            Quaternion footRotation = plantedRotation ?? _foot.rotation;
            Vector3 target = Vector3.Lerp(previousAnkle, ankle, weight);
            Vector3 line = target - hip;
            if (line.sqrMagnitude < 1e-8f || _thighLength < 0.001f || _shinLength < 0.001f)
                return Vector3.Distance(previousAnkle, ankle);

            Vector3 axis = line.normalized;
            Vector3 pole = Vector3.ProjectOnPlane(forward, axis);
            if (pole.sqrMagnitude < 1e-8f)
                pole = Vector3.ProjectOnPlane(Vector3.up, axis);
            float distance = Mathf.Clamp(line.magnitude, Mathf.Abs(_thighLength - _shinLength) + 0.0001f,
                _thighLength + _shinLength - 0.0001f);
            float along = (_thighLength * _thighLength + distance * distance - _shinLength * _shinLength) /
                (2f * distance);
            float away = Mathf.Sqrt(Mathf.Max(0f, _thighLength * _thighLength - along * along));
            Vector3 knee = hip + axis * along + pole.normalized * away;
            Vector3 solvedAnkle = hip + axis * distance;

            _thigh.rotation = Quaternion.FromToRotation(previousKnee - hip, knee - hip) * _thigh.rotation;
            Vector3 oldShin = _foot.position - _shin.position;
            _shin.SetPositionAndRotation(knee, Quaternion.FromToRotation(oldShin, solvedAnkle - knee) * _shin.rotation);
            _foot.SetPositionAndRotation(solvedAnkle, footRotation);
            return Vector3.Distance(solvedAnkle, ankle);
        }
    }
}
