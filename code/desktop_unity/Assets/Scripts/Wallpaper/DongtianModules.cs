using System;
using UnityEngine;

namespace FuXuan.Wallpaper
{
    public enum SeasonKind { Auto = 0, Spring = 1, Summer = 2, Autumn = 3, Winter = 4 }
    public enum DayNightMode { FixedHour = 0, SystemClock = 1, Cycle = 2 }
    public enum WeatherPreset { Clear = 0, Breeze = 1, Rain = 2, Storm = 3, Snow = 4, Mist = 5, Custom = 6 }
    public enum LightingStyle { Full = 0, Soft = 1, Dramatic = 2 }

    /// <summary>
    /// 四季模块：独立开关与模式，输出平滑季节权重与枝桠权重。
    /// 关闭模块时所有季节权重归零（无季节性枝桠、无季节调色、无季节飘落物）。
    /// </summary>
    public sealed class SeasonModule
    {
        public bool Enabled = true;
        public SeasonKind Mode = SeasonKind.Spring;
        // Auto 模式下每个季节的持续时间（秒）
        public float AutoSeasonSeconds = 90f;
        public float AutoStartSeason = 0f; // 0=春, 1=夏, 2=秋, 3=冬 相位起点

        public Vector4 Weights { get; private set; } = new Vector4(1, 0, 0, 0);
        public float TransitionRate = 1.35f;

        public void SetImmediate(SeasonKind mode)
        {
            Mode = mode;
            TickImmediate(0f);
        }

        public void TickImmediate(float simTime)
        {
            Weights = TargetWeights(simTime);
        }

        public Vector4 TargetWeights(float simTime)
        {
            if (!Enabled) return Vector4.zero;
            switch (Mode)
            {
                case SeasonKind.Spring: return new Vector4(1, 0, 0, 0);
                case SeasonKind.Summer: return new Vector4(0, 1, 0, 0);
                case SeasonKind.Autumn: return new Vector4(0, 0, 1, 0);
                case SeasonKind.Winter: return new Vector4(0, 0, 0, 1);
                default:
                {
                    // 连续四相位三角波平滑权重，四季循环无跳变
                    float phase = Mathf.Repeat(AutoStartSeason + simTime / Mathf.Max(10f, AutoSeasonSeconds), 4f);
                    float w0 = Mathf.Max(0f, 1f - Mathf.Abs(phase - 0f));
                    float w3 = Mathf.Max(0f, 1f - Mathf.Abs(phase - 4f));
                    float spring = w0 + w3;
                    float summer = Mathf.Max(0f, 1f - Mathf.Abs(phase - 1f));
                    float autumn = Mathf.Max(0f, 1f - Mathf.Abs(phase - 2f));
                    float winter = Mathf.Max(0f, 1f - Mathf.Abs(phase - 3f));
                    float sum = Mathf.Max(1e-4f, spring + summer + autumn + winter);
                    return new Vector4(spring / sum, summer / sum, autumn / sum, winter / sum);
                }
            }
        }

        public void Tick(float dt, float simTime)
        {
            Vector4 target = TargetWeights(simTime);
            float k = 1f - Mathf.Exp(-Mathf.Max(0f, dt) * TransitionRate);
            Weights = Vector4.Lerp(Weights, target, k);
        }
    }

    /// <summary>
    /// 昼夜模块：支持固定时刻、系统实时时钟、加速昼夜流转三种模式。
    /// 关闭模块时锁定在参考时刻（默认 21.6 月夜基准），不受其他模块影响。
    /// </summary>
    public sealed class DayNightModule
    {
        public bool Enabled = true;
        public DayNightMode Mode = DayNightMode.FixedHour;
        public float Hour = 21.6f;
        public float ReferenceHour = 21.6f;
        public float CycleSecondsPerDay = 180f;

        public float EffectiveHour { get; private set; } = 21.6f;

        public void Tick(float dt)
        {
            if (!Enabled)
            {
                EffectiveHour = Mathf.Repeat(ReferenceHour, 24f);
                return;
            }
            switch (Mode)
            {
                case DayNightMode.SystemClock:
                {
                    var now = DateTime.Now;
                    Hour = now.Hour + now.Minute / 60f + now.Second / 3600f;
                    EffectiveHour = Hour;
                    break;
                }
                case DayNightMode.Cycle:
                    Hour = Mathf.Repeat(Hour + Mathf.Max(0f, dt) * 24f / Mathf.Max(5f, CycleSecondsPerDay), 24f);
                    EffectiveHour = Hour;
                    break;
                default:
                    Hour = Mathf.Repeat(Hour, 24f);
                    EffectiveHour = Hour;
                    break;
            }
        }

        private struct SkyKey
        {
            public float Hour;
            public Color Zenith, Mid, Horizon;
            public SkyKey(float h, string z, string m, string ho)
            {
                Hour = h;
                ColorUtility.TryParseHtmlString(z, out Zenith);
                ColorUtility.TryParseHtmlString(m, out Mid);
                ColorUtility.TryParseHtmlString(ho, out Horizon);
            }
        }

        // 古风国漫色板：子夜靛蓝、黎明粉紫、清晨碧金、正午青空、黄昏绯霞、入夜蓝紫
        private static readonly SkyKey[] Keys =
        {
            new SkyKey(0.0f,  "#0B1029", "#1A1F47", "#353569"),
            new SkyKey(4.6f,  "#101638", "#262852", "#4B4679"),
            new SkyKey(5.8f,  "#232F63", "#6B548C", "#C47D96"),
            new SkyKey(6.8f,  "#3D639E", "#B78BAE", "#F2B28B"),
            new SkyKey(9.0f,  "#2E69B8", "#78AEE0", "#D9E7F0"),
            new SkyKey(13.0f, "#2968C4", "#66A6DF", "#C8E2F2"),
            new SkyKey(16.5f, "#3464A8", "#88A0CF", "#EBC6A0"),
            new SkyKey(17.8f, "#3B3F7E", "#B06286", "#F5A36E"),
            new SkyKey(18.9f, "#232552", "#7A467C", "#E27A78"),
            new SkyKey(20.3f, "#12173B", "#2D2E5E", "#5E4978"),
            new SkyKey(24.0f, "#0B1029", "#1A1F47", "#353569"),
        };

        public void EvaluateSky(out Color zenith, out Color mid, out Color horizon)
        {
            float h = EffectiveHour;
            int idx = 0;
            for (int i = 0; i < Keys.Length - 1; i++)
            {
                if (h >= Keys[i].Hour && h <= Keys[i + 1].Hour) { idx = i; break; }
            }
            float t = Mathf.InverseLerp(Keys[idx].Hour, Keys[idx + 1].Hour, h);
            t = t * t * (3f - 2f * t);
            zenith = Color.Lerp(Keys[idx].Zenith, Keys[idx + 1].Zenith, t);
            mid = Color.Lerp(Keys[idx].Mid, Keys[idx + 1].Mid, t);
            horizon = Color.Lerp(Keys[idx].Horizon, Keys[idx + 1].Horizon, t);
        }

        public float ComputeDayFactor(float h)
        {
            // 6 点渐亮，8 点全亮；17 点开始收光，19.3 点入夜
            float morning = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(5.4f, 8.2f, h));
            float evening = 1f - Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(16.8f, 19.4f, h));
            return Mathf.Clamp01(morning * evening);
        }

        public void GetCelestials(out Vector4 sun, out Vector4 moon, out float starAlpha, out float golden, out float duskRose)
        {
            float h = EffectiveHour;
            float day = ComputeDayFactor(h);
            starAlpha = Mathf.Clamp01(1f - Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(5.0f, 6.8f, h)) +
                                      Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(19.2f, 20.8f, h)) - 1f + day * 0f);
            // 更直观的夜间星辉系数：h>=20.8 或 h<=4.8 为 1
            float nightUp = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(19.4f, 21.0f, h));
            float nightDown = 1f - Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(4.2f, 5.8f, h));
            starAlpha = Mathf.Clamp01(Mathf.Max(nightUp, nightDown));

            float goldMorning = Mathf.Exp(-Mathf.Pow((h - 6.5f) / 0.85f, 2f));
            float goldEvening = Mathf.Exp(-Mathf.Pow((h - 17.7f) / 0.95f, 2f));
            golden = Mathf.Clamp01(goldMorning + goldEvening);
            duskRose = Mathf.Clamp01(Mathf.Exp(-Mathf.Pow((h - 18.6f) / 0.9f, 2f)));

            // 太阳轨迹：6 点左升 (0.12, 0.48)，13 点中天偏上，18.3 点右落 (1.02, 0.44)
            float sunT = Mathf.Clamp01((h - 6f) / 12.3f);
            float sunX = Mathf.Lerp(0.06f, 1.04f, sunT);
            float sunY = Mathf.Lerp(0.40f, 0.94f, Mathf.Sin(sunT * Mathf.PI)) + 0.04f * Mathf.Sin(sunT * Mathf.PI);
            float sunAlpha = Mathf.Clamp01(Mathf.Sin(sunT * Mathf.PI) * 2.4f) * (h > 5.7f && h < 18.5f ? 1f : 0f);
            sun = new Vector4(sunX, sunY, 0.042f, sunAlpha);

            // 月亮轨迹：夜间在书阁「框景天窗」u∈[0.39,0.44], v∈[0.81,0.84] 缓移，
            // 该窗口经像素级校验对四季枝桠零重叠且月盘底部高于远山山脊线。
            float mPhase = Mathf.Repeat(h - 18f + 24f, 24f) / 12f; // 18 点升起 -> 6 点落下
            float moonX = Mathf.Lerp(0.44f, 0.39f, Mathf.Clamp01(mPhase));
            float moonY = Mathf.Lerp(0.81f, 0.84f, Mathf.Sin(Mathf.Clamp01(mPhase) * Mathf.PI));
            float moonAlpha = Mathf.Clamp01(Mathf.Sin(Mathf.Clamp01(mPhase) * Mathf.PI) * 1.8f) * (mPhase <= 1f ? 1f : 0f);
            moon = new Vector4(moonX, moonY, 0.082f, moonAlpha);
            if (day > 0.7f) moon = new Vector4(moon.x, moon.y, moon.z, moon.w * 0.25f);
        }
    }

    /// <summary>
    /// 风雨天气模块：预设只负责设定连续物理参数，实际输出全部走平滑连续量。
    /// 风（有方向与阵风）、雨、雪、雾、云量可单独手动细调并任意组合。
    /// </summary>
    public sealed class WeatherModule
    {
        public bool Enabled = true;
        public WeatherPreset Preset = WeatherPreset.Breeze;

        // 目标连续量
        public float WindTarget = 0.42f;      // -1(向右吹) .. 0 .. +1(向左吹入室内)
        public float RainTarget = 0f;         // 0..1
        public float SnowTarget = 0f;         // 0..1
        public float MistTarget = 0.12f;      // 0..1
        public float CloudTarget = 0.25f;     // 0..1

        // 平滑后的当前量
        public float Wind { get; private set; } = 0.42f;
        public float Rain { get; private set; } = 0f;
        public float Snow { get; private set; } = 0f;
        public float Mist { get; private set; } = 0.12f;
        public float Cloud { get; private set; } = 0.25f;
        public float GustWind { get; private set; } = 0.42f;
        public float Lightning { get; private set; } = 0f;

        public void ApplyPreset(WeatherPreset p)
        {
            Preset = p;
            switch (p)
            {
                case WeatherPreset.Clear:
                    WindTarget = 0.12f; RainTarget = 0f; SnowTarget = 0f; MistTarget = 0.05f; CloudTarget = 0.12f; break;
                case WeatherPreset.Breeze:
                    WindTarget = 0.45f; RainTarget = 0f; SnowTarget = 0f; MistTarget = 0.12f; CloudTarget = 0.26f; break;
                case WeatherPreset.Rain:
                    WindTarget = 0.32f; RainTarget = 0.68f; SnowTarget = 0f; MistTarget = 0.34f; CloudTarget = 0.74f; break;
                case WeatherPreset.Storm:
                    WindTarget = 0.80f; RainTarget = 1.0f; SnowTarget = 0f; MistTarget = 0.45f; CloudTarget = 0.96f; break;
                case WeatherPreset.Snow:
                    WindTarget = 0.26f; RainTarget = 0f; SnowTarget = 0.86f; MistTarget = 0.22f; CloudTarget = 0.64f; break;
                case WeatherPreset.Mist:
                    WindTarget = 0.08f; RainTarget = 0f; SnowTarget = 0f; MistTarget = 0.88f; CloudTarget = 0.44f; break;
            }
        }

        public void SetImmediate()
        {
            Tick(10f, 0f, true);
        }

        public void MarkCustom() { Preset = WeatherPreset.Custom; }

        public void Tick(float dt, float simTime, bool snap = false)
        {
            float tW = Enabled ? WindTarget : 0.1f;
            float tR = Enabled ? RainTarget : 0f;
            float tS = Enabled ? SnowTarget : 0f;
            float tM = Enabled ? MistTarget : 0f;
            float tC = Enabled ? CloudTarget : 0.2f;

            if (snap)
            {
                Wind = tW; Rain = tR; Snow = tS; Mist = tM; Cloud = tC;
            }
            else
            {
                float k = 1f - Mathf.Exp(-Mathf.Max(0f, dt) * 1.4f);
                Wind = Mathf.Lerp(Wind, tW, k);
                Rain = Mathf.Lerp(Rain, tR, k);
                Snow = Mathf.Lerp(Snow, tS, k);
                Mist = Mathf.Lerp(Mist, tM, k);
                Cloud = Mathf.Lerp(Cloud, tC, k);
            }

            float gustEnv = Mathf.Clamp01(Mathf.Abs(Wind) * 0.9f + Rain * 0.4f);
            float gustWave = (Mathf.Sin(simTime * 0.43f) * 0.6f + Mathf.Sin(simTime * 1.17f + 1.3f) * 0.4f) * 0.22f * gustEnv;
            GustWind = Wind + gustWave;

            // 雷雨闪电：每 4.8 秒一个候选窗口，按确定性哈希决定是否落雷与时刻，双脉冲包络
            float flash = 0f;
            if (Enabled && Preset == WeatherPreset.Storm)
            {
                float interval = 4.8f;
                int idx = Mathf.FloorToInt(simTime / interval);
                float h = Mathf.Abs(Mathf.Sin(idx * 127.1f + 311.7f) * 43758.5453f) % 1f;
                if (h > 0.24f)
                {
                    float strikeAt = idx * interval + 0.4f + h * (interval - 1.8f);
                    float since = simTime - strikeAt;
                    if (since >= 0f && since < 1.2f)
                    {
                        flash = Mathf.Exp(-since * 16f) + 0.65f * Mathf.Exp(-Mathf.Max(0f, since - 0.14f) * 20f) * (since >= 0.14f ? 1f : 0f);
                    }
                }
            }
            Lightning = Mathf.Clamp01(flash);
        }
    }

    /// <summary>
    /// 光影模块：体积光、灯笼暖光、漆面反射、叶影斑驳、光尘流萤、视差与可读性压暗独立可调。
    /// 关闭模块时仅保留基础可见度，所有增强光影项归零。
    /// </summary>
    public sealed class LightingModule
    {
        public bool Enabled = true;
        public LightingStyle Style = LightingStyle.Full;

        public float GodRays = 0.72f;
        public float LampGlow = 1.0f;
        public float Reflection = 0.65f;
        public float Dapple = 0.55f;
        public float Motes = 0.65f;
        public float Parallax = 1.0f;
        public float Dim = 0.10f;      // 桌面图标可读性压暗
        public float Exposure = 1.0f;  // 曝光增益

        public void ApplyStyle(LightingStyle s)
        {
            Style = s;
            switch (s)
            {
                case LightingStyle.Soft:
                    GodRays = 0.38f; LampGlow = 0.85f; Reflection = 0.45f; Dapple = 0.35f; Motes = 0.45f; Exposure = 0.96f; break;
                case LightingStyle.Dramatic:
                    GodRays = 1.0f; LampGlow = 1.25f; Reflection = 0.92f; Dapple = 0.85f; Motes = 0.9f; Exposure = 1.05f; break;
                default:
                    GodRays = 0.72f; LampGlow = 1.0f; Reflection = 0.65f; Dapple = 0.55f; Motes = 0.65f; Exposure = 1.0f; break;
            }
        }
    }

    /// <summary>
    /// 合成后的一帧纯数据快照：既驱动材质，也供 EditMode 单元测试验证解耦与物理联动。
    /// </summary>
    public struct WallpaperFrame
    {
        public Vector4 SeasonWeights;
        public float BranchAlpha;
        public float Hour;
        public Color Zenith, Mid, Horizon;
        public float DayFactor, GoldenFactor, DuskFactor, StarAlpha;
        public Vector4 SunPos, MoonPos;
        public float LampPower;
        public float Wind, Rain, Snow, Mist, Cloud, Lightning;
        public float Rays, LampGlow, Reflect, Dapple, Motes, ParallaxStrength, Dim, Exposure;
        public Vector2 ParallaxOffset;
        public float ScreenAspect;

        public void ApplyTo(Material m, float timeSec)
        {
            m.SetFloat("_ScreenAspect", ScreenAspect);
            m.SetFloat("_DongTime", timeSec);
            m.SetVector("_SeasonW", SeasonWeights);
            m.SetFloat("_BranchAlpha", BranchAlpha);
            m.SetFloat("_Hour", Hour);
            m.SetColor("_ZenithCol", Zenith);
            m.SetColor("_MidCol", Mid);
            m.SetColor("_HorizonCol", Horizon);
            m.SetFloat("_DayFactor", DayFactor);
            m.SetFloat("_GoldenFactor", GoldenFactor);
            m.SetFloat("_DuskFactor", DuskFactor);
            m.SetFloat("_StarAlpha", StarAlpha);
            m.SetVector("_SunPos", SunPos);
            m.SetVector("_MoonPos", MoonPos);
            m.SetFloat("_LampPower", LampPower);
            m.SetFloat("_Wind", Wind);
            m.SetFloat("_Rain", Rain);
            m.SetFloat("_Snow", Snow);
            m.SetFloat("_Mist", Mist);
            m.SetFloat("_Cloud", Cloud);
            m.SetFloat("_Lightning", Lightning);
            m.SetFloat("_Rays", Rays);
            m.SetFloat("_LampGlow", LampGlow);
            m.SetFloat("_Reflect", Reflect);
            m.SetFloat("_Dapple", Dapple);
            m.SetFloat("_Motes", Motes);
            m.SetVector("_Parallax", ParallaxOffset);
            m.SetFloat("_Dim", Dim);
            m.SetFloat("_Exposure", Exposure);
        }
    }

    public static class WallpaperComposer
    {
        public static WallpaperFrame Compose(
            SeasonModule season, DayNightModule dayNight,
            WeatherModule weather, LightingModule lighting,
            float simTime, Vector2 cursorParallax)
        {
            var f = new WallpaperFrame();
            f.SeasonWeights = season.Enabled ? season.Weights : Vector4.zero;
            f.BranchAlpha = season.Enabled ? Mathf.Clamp01(season.Weights.magnitude * 1.35f) : 0f;

            f.Hour = dayNight.EffectiveHour;
            dayNight.EvaluateSky(out f.Zenith, out f.Mid, out f.Horizon);
            dayNight.GetCelestials(out f.SunPos, out f.MoonPos, out f.StarAlpha, out f.GoldenFactor, out f.DuskFactor);
            f.DayFactor = dayNight.ComputeDayFactor(f.Hour);

            float nightness = 1f - f.DayFactor;
            f.LampPower = Mathf.Lerp(0.22f, 1.0f, nightness);
            f.Zenith = ApplyCloudDim(f.Zenith, weather.Cloud, weather.Rain);
            f.Mid = ApplyCloudDim(f.Mid, weather.Cloud * 0.8f, weather.Rain * 0.8f);
            f.Horizon = ApplyCloudDim(f.Horizon, weather.Cloud * 0.55f, weather.Rain * 0.55f);

            f.Wind = weather.GustWind;
            f.Rain = weather.Rain;
            f.Snow = weather.Snow;
            f.Mist = weather.Mist;
            f.Cloud = weather.Cloud;
            f.Lightning = weather.Lightning;

            bool le = lighting.Enabled;
            f.Rays = le ? lighting.GodRays : 0f;
            f.LampGlow = le ? lighting.LampGlow : 0f;
            f.Reflect = le ? lighting.Reflection : 0f;
            f.Dapple = le ? lighting.Dapple : 0f;
            f.Motes = le ? lighting.Motes : 0f;
            f.ParallaxStrength = le ? lighting.Parallax : 0f;
            f.Dim = le ? lighting.Dim : 0f;
            f.Exposure = le ? lighting.Exposure : 1f;
            f.ParallaxOffset = le ? cursorParallax * lighting.Parallax : Vector2.zero;
            f.ScreenAspect = 16f / 9f;
            return f;
        }

        private static Color ApplyCloudDim(Color c, float cloud, float rain)
        {
            float k = Mathf.Clamp01(cloud * 0.28f + rain * 0.22f);
            Color grey = new Color(c.grayscale * 0.78f, c.grayscale * 0.82f, c.grayscale * 0.92f, 1f);
            return Color.Lerp(c, grey, k);
        }
    }

    public sealed class MoodPreset
    {
        public string Id;
        public string Name;
        public string Desc;
        public SeasonKind Season;
        public float Hour;
        public WeatherPreset Weather;
        public LightingStyle Light;
        public float WindOverride = -999f;
        public float Dim = 0.10f;
    }

    /// <summary>
    /// 意境组合预设：只是给四个模块赋值的组合配方，不含任何时间轴剧本。
    /// </summary>
    public static class MoodLibrary
    {
        public static readonly MoodPreset[] All =
        {
            new MoodPreset { Id="spring-dawn", Name="春晓 · 桃花信风", Desc="黎明粉金 + 微风落樱 + 薄雾晨光", Season=SeasonKind.Spring, Hour=6.5f, Weather=WeatherPreset.Breeze, Light=LightingStyle.Full, Dim=0.06f },
            new MoodPreset { Id="spring-night", Name="春夜 · 月华落樱", Desc="满月星河 + 轻风樱瓣 + 月色光束", Season=SeasonKind.Spring, Hour=21.8f, Weather=WeatherPreset.Breeze, Light=LightingStyle.Full, Dim=0.08f },
            new MoodPreset { Id="summer-rain", Name="盛夏 · 竹雨清昼", Desc="白昼清雨 + 湿漆涟漪 + 雾锁远山", Season=SeasonKind.Summer, Hour=13.2f, Weather=WeatherPreset.Rain, Light=LightingStyle.Soft, Dim=0.12f },
            new MoodPreset { Id="summer-storm", Name="夏暮 · 雷雨惊鸿", Desc="绯霞暮云 + 狂风骤雨 + 远雷闪白", Season=SeasonKind.Summer, Hour=18.2f, Weather=WeatherPreset.Storm, Light=LightingStyle.Dramatic, Dim=0.08f },
            new MoodPreset { Id="summer-firefly", Name="夏夜 · 流萤星河", Desc="子夜银河 + 流萤微光 + 暖灯书案", Season=SeasonKind.Summer, Hour=22.8f, Weather=WeatherPreset.Clear, Light=LightingStyle.Full, Dim=0.08f },
            new MoodPreset { Id="autumn-dusk", Name="秋暮 · 金风云海", Desc="金橙落日 + 强风银杏 + 长光斜照", Season=SeasonKind.Autumn, Hour=17.5f, Weather=WeatherPreset.Breeze, Light=LightingStyle.Dramatic, WindOverride=0.68f, Dim=0.06f },
            new MoodPreset { Id="winter-snow", Name="冬雪 · 寒灯映雪", Desc="雪夜北风 + 寒灯暖雪 + 冷月冰蓝", Season=SeasonKind.Winter, Hour=20.6f, Weather=WeatherPreset.Snow, Light=LightingStyle.Full, Dim=0.08f },
            new MoodPreset { Id="clear-night", Name="子夜 · 深空观星", Desc="无季节枝桠纯净书房 + 万里星河", Season=SeasonKind.Spring, Hour=0.4f, Weather=WeatherPreset.Clear, Light=LightingStyle.Soft, Dim=0.06f },
        };

        public static MoodPreset Find(string id)
        {
            foreach (var m in All) if (string.Equals(m.Id, id, StringComparison.OrdinalIgnoreCase)) return m;
            return null;
        }

        public static void Apply(MoodPreset p, SeasonModule s, DayNightModule d, WeatherModule w, LightingModule l)
        {
            s.Enabled = p.Id != "clear-night";
            s.SetImmediate(p.Season);
            d.Enabled = true;
            d.Mode = DayNightMode.FixedHour;
            d.Hour = p.Hour;
            d.Tick(0f);
            w.Enabled = true;
            w.ApplyPreset(p.Weather);
            if (p.WindOverride > -900f) { w.WindTarget = p.WindOverride; w.MarkCustom(); }
            w.SetImmediate();
            l.Enabled = true;
            l.ApplyStyle(p.Light);
            l.Dim = p.Dim;
        }
    }
}
