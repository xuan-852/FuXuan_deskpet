using System;
using System.Globalization;
using System.IO;
using UnityEditor.SceneManagement;
using UnityEngine;

public static class JointPlanarContactAudit
{
    [Serializable] private class Frame { public Vector3[] points; }
    [Serializable] private class Clip { public string id; public Frame[] frames; }
    [Serializable] private class Batch { public Clip[] clips; public float floor_y; }

    public static void Run()
    {
        string directory = Environment.GetEnvironmentVariable("FU_XUAN_PLANAR_AUDIT");
        var batch = JsonUtility.FromJson<Batch>(File.ReadAllText(Path.Combine(directory, "sole-probes.json")));
        EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
        var floor = new GameObject("Audit floor").AddComponent<BoxCollider>();
        floor.size = new Vector3(20f, 1f, 20f);
        floor.transform.position = Vector3.up * (batch.floor_y - .5f);
        var probe = new GameObject("Sole probe").AddComponent<SphereCollider>();
        probe.radius = .01f;
        probe.isTrigger = true;
        probe.transform.position = Vector3.up * 10f;
        Physics.SyncTransforms();
        bool Contact(Vector3 point, out Vector3 normal, out float depth) =>
            Physics.ComputePenetration(probe, point, Quaternion.identity, floor, floor.transform.position,
                floor.transform.rotation, out normal, out depth);
        if (!Contact(Vector3.up * (batch.floor_y + .005f), out var up, out float overlap) ||
            up.y < .99f || Mathf.Abs(overlap - .005f) > .0001f ||
            Contact(Vector3.up * (batch.floor_y + .02f), out _, out _))
            throw new InvalidDataException("Sole probe controls failed");

        using var output = new StreamWriter(Path.Combine(directory, "sole-physx.csv"));
        output.WriteLine("clip,frame,side,point,contact,point_x,point_y,point_z,nx,ny,nz,depth_m,tangential_speed_mps,load");
        foreach (var clip in batch.clips)
        {
            var previous = new Vector3[4];
            var wasTouching = new bool[4];
            for (int i = 0; i < clip.frames.Length; i++)
            {
                var frame = clip.frames[i];
                for (int point = 0; point < 4; point++)
                {
                    Vector3 center = frame.points[point];
                    bool touching = Contact(center, out var normal, out float depth);
                    Vector3 hit = center - normal * (probe.radius - depth);
                    string speed = touching && wasTouching[point]
                        ? (Vector3.ProjectOnPlane(center - previous[point], normal).magnitude * 30f).ToString("R", CultureInfo.InvariantCulture)
                        : "";
                    string geometry = touching ? FormattableString.Invariant($"{hit.x:R},{hit.y:R},{hit.z:R},{normal.x:R},{normal.y:R},{normal.z:R},{depth:R}") : ",,,,,,";
                    output.WriteLine($"{clip.id},{i},{point/2},{point%2},{touching},{geometry},{speed},");
                    previous[point] = center;
                    wasTouching[point] = touching;
                }
            }
        }
    }
}
