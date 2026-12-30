using UnityEngine;

// The body defines what can enter the field. Only the eye ray from an
// actual committed pose can supply the central-detail part of the signal.
// Motion, memory, visibility checks and the right to look away are separate.
public static class H45Acuity
{
    public static bool Valid(Vector3 eyeRay) => Mathf.Abs(eyeRay.sqrMagnitude - 1) < .01f;

    public static float Detail(float centre, Vector3 eyeRay, Vector3 direction, bool retained)
    {
        // Match the existing peripheral floor. Preserve the unmodified
        // signal when evidence is missing or a target already owns the eyes.
        float direct = Mathf.Clamp01(centre);
        if (!retained && Valid(eyeRay) && Valid(direction))
            direct = Mathf.Min(direct, H37Gaze.Quality(Vector3.Angle(eyeRay, direction)));
        return .55f + .45f * direct;
    }
}
