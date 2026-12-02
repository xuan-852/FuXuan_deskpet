using UnityEngine;

public partial class Model3DRenderer
{
    public void StartSnapshotBurst(string prefix, float durationSec, int fps)
    {
        if (!IsReady) return;
        string safePrefix = string.IsNullOrWhiteSpace(prefix) ? "burst" : prefix.Trim();
        float clampedDur = Mathf.Clamp(durationSec, 0.5f, 30f);
        int clampedFps = Mathf.Clamp(fps, 5, 30);
        StartCoroutine(RecordSnapshotBurstCoroutine(safePrefix, clampedDur, clampedFps));
    }

    private System.Collections.IEnumerator RecordSnapshotBurstCoroutine(string prefix, float durationSec, int fps)
    {
        string dir = System.IO.Path.Combine(DataPathConfig.DataRoot, "action_captures", prefix);
        System.IO.Directory.CreateDirectory(dir);
        float interval = 1f / fps;
        float startTime = Time.realtimeSinceStartup;
        float nextAt = startTime;
        int frameIndex = 0;

        Debug.Log($"[Model3DRenderer] 开始 3D 连拍录制: prefix={prefix}, dur={durationSec:F1}s, fps={fps}");
        while (Time.realtimeSinceStartup - startTime < durationSec)
        {
            yield return new WaitForEndOfFrame();
            float now = Time.realtimeSinceStartup;
            if (now + 0.002f < nextAt) continue;
            nextAt += interval;
            if (nextAt < now) nextAt = now + interval;

            byte[] png = CaptureModelSnapshot(cropToModelArea: false);
            if (png != null && png.Length > 0)
            {
                string path = System.IO.Path.Combine(dir, $"frame_{frameIndex:D4}.png");
                System.IO.File.WriteAllBytes(path, png);
                frameIndex++;
            }
        }
        Debug.Log($"[Model3DRenderer] 3D 连拍录制完成: prefix={prefix}, frames={frameIndex}, dir={dir}");
    }

    public byte[] CaptureModelSnapshot(bool cropToModelArea = true)
    {
        if (_overlayRT == null || !_overlayRT.IsCreated()) return null;
        RenderTexture saved = RenderTexture.active;
        Texture2D tex = null;
        try
        {
            int w = _overlayRT.width;
            int h = _overlayRT.height;
            RenderTexture.active = _overlayRT;
            tex = new Texture2D(w, h, TextureFormat.RGBA32, false);
            tex.ReadPixels(new Rect(0, 0, w, h), 0, 0, false);

            // The render target contains premultiplied RGB, while PNG readers expect straight alpha.
            var pixels = tex.GetRawTextureData<Color32>();
            for (int i = 0; i < pixels.Length; i++)
            {
                Color32 pixel = pixels[i];
                if (pixel.a == 0 || pixel.a == 255) continue;
                pixel.r = UnpremultiplyChannel(pixel.r, pixel.a);
                pixel.g = UnpremultiplyChannel(pixel.g, pixel.a);
                pixel.b = UnpremultiplyChannel(pixel.b, pixel.a);
                pixels[i] = pixel;
            }
            return tex.EncodeToPNG();
        }
        catch (System.Exception ex)
        {
            Debug.LogWarning($"[Model3DRenderer] 截图失败: {ex.Message}");
            return null;
        }
        finally
        {
            RenderTexture.active = saved;
            if (tex != null) Destroy(tex);
        }
    }

    private System.Collections.IEnumerator CaptureLookBackKeyframe(string scaleMode, string tag, float sampleTime)
    {
        yield return new WaitForEndOfFrame();
        if (!_overlayOwnerActive || scaleMode != _lookBackScaleMode) yield break;
        byte[] png = CaptureModelSnapshot(cropToModelArea: true);
        if (png == null || png.Length == 0) yield break;

        string dir = System.IO.Path.Combine(DataPathConfig.DataRoot, "action_captures");
        System.IO.Directory.CreateDirectory(dir);
        string file = System.IO.Path.Combine(dir, $"a1_lookback_{scaleMode}_{tag}.png");
        System.IO.File.WriteAllBytes(file, png);
        float rootYaw = Mathf.DeltaAngle(_frontFacingYaw, _modelRoot.transform.eulerAngles.y);
        bool clipped = _overlayDrawRect.yMax > Screen.height + 1f || _overlayDrawRect.yMin < -1f;
        Debug.Log($"[A1LookBack] captured tag={tag} file={file} bytes={png.Length} " +
                  $"sample={sampleTime:F3}s frame={Time.frameCount} eye_yaw={_lookAtController.CurrentEyeAnglesDeg.x:F1} " +
                  $"root_yaw={rootYaw:F1} scale_mode={scaleMode} modelScale={modelScale:F2} " +
                  $"res={Screen.width}x{Screen.height} dpi={Screen.dpi:F0} " +
                  $"draw_h={_overlayDrawRect.height:F1} clipped={clipped}");
    }

    private static byte UnpremultiplyChannel(byte channel, byte alpha)
    {
        return (byte)Mathf.Min(255, (channel * 255 + alpha / 2) / alpha);
    }
}
