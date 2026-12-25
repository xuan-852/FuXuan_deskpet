using NUnit.Framework;
using UnityEngine;
using FuXuan.Wallpaper;

public sealed class DongtianWallpaperTests
{
    private static SeasonModule MakeSeason(SeasonKind k)
    {
        var s = new SeasonModule { Enabled = true };
        s.SetImmediate(k);
        return s;
    }

    private static DayNightModule MakeDay(float hour)
    {
        var d = new DayNightModule { Enabled = true, Mode = DayNightMode.FixedHour, Hour = hour, ReferenceHour = 21.6f };
        d.Tick(0f);
        return d;
    }

    private static WeatherModule MakeWeather(WeatherPreset p)
    {
        var w = new WeatherModule { Enabled = true };
        w.ApplyPreset(p);
        w.SetImmediate();
        return w;
    }

    private static LightingModule MakeLight()
    {
        var l = new LightingModule { Enabled = true };
        l.ApplyStyle(LightingStyle.Full);
        return l;
    }

    private static bool IsFinite(float v) => !float.IsNaN(v) && !float.IsInfinity(v);

    [Test]
    public void Season_Disabled_ZerosSeasonOnly_DoesNotAffectWeatherOrDayNight()
    {
        var sOn = MakeSeason(SeasonKind.Autumn);
        var d = MakeDay(18.0f);
        var w = MakeWeather(WeatherPreset.Rain);
        var l = MakeLight();
        var fOn = WallpaperComposer.Compose(sOn, d, w, l, 10f, new Vector2(0.4f, 0.2f));

        sOn.Enabled = false;
        sOn.Tick(0.5f, 10f);
        var fOff = WallpaperComposer.Compose(sOn, d, w, l, 10f, new Vector2(0.4f, 0.2f));

        Assert.AreEqual(Vector4.zero, fOff.SeasonWeights);
        Assert.AreEqual(0f, fOff.BranchAlpha, 1e-5f);
        // 其他模块输出严格一致
        Assert.AreEqual(fOn.Hour, fOff.Hour, 1e-5f);
        Assert.AreEqual(fOn.Rain, fOff.Rain, 1e-5f);
        Assert.AreEqual(fOn.Wind, fOff.Wind, 1e-5f);
        Assert.AreEqual(fOn.Rays, fOff.Rays, 1e-5f);
        Assert.AreEqual(fOn.LampPower, fOff.LampPower, 1e-5f);
    }

    [Test]
    public void DayNight_Disabled_LocksReferenceHour_WeatherStillRuns()
    {
        var s = MakeSeason(SeasonKind.Spring);
        var d = MakeDay(13f);
        d.Mode = DayNightMode.Cycle;
        d.ReferenceHour = 9.25f;
        d.Enabled = false;
        d.Tick(10f);
        Assert.AreEqual(9.25f, d.EffectiveHour, 1e-4f);

        var w = MakeWeather(WeatherPreset.Storm);
        w.Tick(2f, 20f);
        var l = MakeLight();
        var f = WallpaperComposer.Compose(s, d, w, l, 20f, Vector2.zero);
        Assert.AreEqual(9.25f, f.Hour, 1e-4f);
        Assert.Greater(f.Rain, 0.9f, "昼夜关闭不应影响雨雪");
        Assert.AreEqual(0f, f.StarAlpha, 0.15f, "参考 09:15 上午不应有强烈星辉");
    }

    [Test]
    public void Weather_WindDirection_And_Decoupling()
    {
        var w = new WeatherModule { Enabled = true, WindTarget = 0.8f };
        w.Tick(3f, 1f);
        Assert.Greater(w.GustWind, 0.2f, "正风应吹向室内左侧");

        w.WindTarget = -0.8f;
        w.Tick(3f, 2f);
        Assert.Less(w.GustWind, -0.2f, "负风应向右吹");

        w.RainTarget = 0.7f; w.SnowTarget = 0.5f;
        w.Tick(3f, 3f);
        Assert.Greater(w.Rain, 0.65f);
        Assert.Greater(w.Snow, 0.45f, "雨与雪独立滑块允许组合（如冻雨夹雪）");

        w.Enabled = false;
        w.Tick(3f, 4f);
        // 平滑淡出（非瞬跳）：3 秒内残余小于 2%，随后 8 秒内收敛归零
        Assert.Less(w.Rain, 0.02f);
        Assert.Less(w.Snow, 0.02f);
        Assert.AreEqual(0f, w.Lightning, 1e-5f);
        w.Tick(8f, 12f);
        Assert.AreEqual(0f, w.Rain, 1e-4f);
        Assert.AreEqual(0f, w.Snow, 1e-4f);
        Assert.AreEqual(0f, w.Mist, 1e-4f);
    }

    [Test]
    public void Lighting_Disabled_NeutralizesLightingEnhancementsOnly()
    {
        var s = MakeSeason(SeasonKind.Summer);
        var d = MakeDay(22f);
        var w = MakeWeather(WeatherPreset.Breeze);
        var l = MakeLight();
        l.Dim = 0.2f;
        var fOn = WallpaperComposer.Compose(s, d, w, l, 5f, new Vector2(0.5f, 0.5f));
        Assert.Greater(fOn.Rays, 0f);

        l.Enabled = false;
        var fOff = WallpaperComposer.Compose(s, d, w, l, 5f, new Vector2(0.5f, 0.5f));
        Assert.AreEqual(0f, fOff.Rays);
        Assert.AreEqual(0f, fOff.Reflect);
        Assert.AreEqual(0f, fOff.Dapple);
        Assert.AreEqual(0f, fOff.Motes);
        Assert.AreEqual(Vector2.zero, fOff.ParallaxOffset);
        Assert.AreEqual(1f, fOff.Exposure, 1e-5f);
        Assert.AreEqual(0f, fOff.Dim, 1e-5f);
        // 昼夜与天气输出不受影响
        Assert.AreEqual(fOn.Hour, fOff.Hour, 1e-5f);
        Assert.AreEqual(fOn.Wind, fOff.Wind, 1e-5f);
        Assert.AreEqual(fOn.SeasonWeights, fOff.SeasonWeights);
    }

    [Test]
    public void DayNight_LampAndStars_FollowNightAndNoon()
    {
        var s = MakeSeason(SeasonKind.Spring);
        var w = MakeWeather(WeatherPreset.Clear);
        var l = MakeLight();
        var night = WallpaperComposer.Compose(s, MakeDay(22.5f), w, l, 5f, Vector2.zero);
        var noon = WallpaperComposer.Compose(s, MakeDay(12.5f), w, l, 5f, Vector2.zero);
        Assert.Greater(night.LampPower, 0.8f);
        Assert.Less(noon.LampPower, 0.4f);
        Assert.Greater(night.StarAlpha, 0.95f);
        Assert.Less(noon.StarAlpha, 0.02f);
        Assert.Greater(night.MoonPos.w, 0.5f);
        Assert.AreEqual(0f, noon.MoonPos.w, 0.05f);
    }

    [Test]
    public void SeasonAuto_WeightsAlwaysSumToOne_AndSmoothlyTransition()
    {
        var s = new SeasonModule { Enabled = true, Mode = SeasonKind.Auto, AutoSeasonSeconds = 50f };
        for (float t = 0; t < 250f; t += 3.7f)
        {
            s.Tick(3.7f, t);
            Vector4 w = s.Weights;
            float sum = w.x + w.y + w.z + w.w;
            Assert.AreEqual(1f, sum, 1e-3f, "t=" + t);
            Assert.GreaterOrEqual(w.x, -1e-4f);
            Assert.GreaterOrEqual(w.w, -1e-4f);
            Assert.IsTrue(IsFinite(w.x) && IsFinite(w.w));
        }
    }

    [Test]
    public void MoodPresets_AllProduceFiniteAndDistinctFrames()
    {
        var seenHours = new System.Collections.Generic.HashSet<int>();
        foreach (var m in MoodLibrary.All)
        {
            var s = new SeasonModule(); var d = new DayNightModule(); var w = new WeatherModule(); var l = new LightingModule();
            MoodLibrary.Apply(m, s, d, w, l);
            var f = WallpaperComposer.Compose(s, d, w, l, 12f, Vector2.zero);
            Assert.IsTrue(IsFinite(f.Hour) && IsFinite(f.Wind) && IsFinite(f.Rain) && IsFinite(f.Rays), m.Id);
            Assert.GreaterOrEqual(f.LampGlow, 0f);
            seenHours.Add(Mathf.RoundToInt(f.Hour * 10f));
        }
        Assert.GreaterOrEqual(seenHours.Count, 7, "意境组合应覆盖丰富的不同时刻而非雷同");
    }
}
