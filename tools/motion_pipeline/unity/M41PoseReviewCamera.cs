using System;
using UnityEngine;

[RequireComponent(typeof(Camera))]
public sealed class M41PoseReviewCamera : MonoBehaviour
{
    private string _view;
    private Camera _camera;

    private void Awake()
    {
        _camera = GetComponent<Camera>();
        string[] arguments = Environment.GetCommandLineArgs();
        int index = Array.IndexOf(arguments, "-m41view");
        _view = index >= 0 && index + 1 < arguments.Length ? arguments[index + 1] : "";
    }

    private void LateUpdate()
    {
        if (_view == "front")
            Frame(1.05f, .51f, Vector3.forward);
        else if (_view == "side")
            Frame(.76f, .83f, new Vector3(1f, .065f, .24f));
        else if (_view == "hands")
            Frame(.73f, .31f, new Vector3(.87f, .055f, 1f));
    }

    private void Frame(float center, float halfHeight, Vector3 direction)
    {
        Vector3 target = Vector3.up * center;
        transform.position = target + direction.normalized * 3f;
        transform.LookAt(target);
        _camera.orthographic = true;
        _camera.orthographicSize = halfHeight;
    }
}
