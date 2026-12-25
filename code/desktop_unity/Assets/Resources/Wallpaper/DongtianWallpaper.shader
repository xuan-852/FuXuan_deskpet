Shader "FuXuan/DongtianWallpaper"
{
    Properties
    {
        _FarTex ("Far mountains and cloud sea", 2D) = "black" {}
        _RoomTex ("Near room and railing and floor", 2D) = "black" {}
        _Branch0 ("Spring branch", 2D) = "black" {}
        _Branch1 ("Summer branch", 2D) = "black" {}
        _Branch2 ("Autumn branch", 2D) = "black" {}
        _Branch3 ("Winter branch", 2D) = "black" {}
    }
    SubShader
    {
        Cull Off ZWrite Off ZTest Always
        Pass
        {
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma target 4.0
            #include "UnityCG.cginc"

            sampler2D _FarTex, _RoomTex, _Branch0, _Branch1, _Branch2, _Branch3;
            float _ScreenAspect, _TexAspect;
            float _DongTime;
            float4 _SeasonW;
            float _BranchAlpha;
            float _Hour, _DayFactor, _GoldenFactor, _DuskFactor, _StarAlpha;
            float3 _ZenithCol, _MidCol, _HorizonCol;
            float4 _SunPos, _MoonPos;
            float _LampPower;
            float _Wind, _Rain, _Snow, _Mist, _Cloud, _Lightning;
            float _Rays, _LampGlow, _Reflect, _Dapple, _Motes, _Dim, _Exposure;
            float2 _Parallax;

            struct appdata { float4 vertex : POSITION; float2 uv : TEXCOORD0; };
            struct v2f { float4 pos : SV_POSITION; float2 uv : TEXCOORD0; };

            v2f vert(appdata v)
            {
                v2f o;
                o.pos = UnityObjectToClipPos(v.vertex);
                o.uv = v.uv;
                return o;
            }

            float hash11(float p) { p = frac(p * .1031); p *= p + 33.33; p *= p + p; return frac(p); }
            float hash21(float2 p) { float3 p3 = frac(p.xyx * .1031); p3 += dot(p3, p3.yzx + 33.33); return frac((p3.x + p3.y) * p3.z); }
            float2 hash22(float2 p)
            {
                float3 p3 = frac(p.xyx * float3(.1031, .1030, .0973));
                p3 += dot(p3, p3.yzx + 33.33);
                return frac((p3.xx + p3.yz) * p3.zy);
            }
            float vnoise(float2 p)
            {
                float2 i = floor(p), f = frac(p);
                f = f * f * (3.0 - 2.0 * f);
                return lerp(lerp(hash21(i), hash21(i + float2(1,0)), f.x),
                            lerp(hash21(i + float2(0,1)), hash21(i + float2(1,1)), f.x), f.y);
            }
            float fbm(float2 p)
            {
                float v = 0.0, a = 0.5;
                for (int i = 0; i < 4; i++) { v += a * vnoise(p); p = p * 2.03 + float2(17.1, 9.3); a *= 0.5; }
                return v;
            }
            float2 tspace(float2 uv) { return float2((uv.x - 0.5) * 1.7768, uv.y - 0.5); }

            // 天空：渐变 + 银河 + 星野 + 太阳/月亮（贴图 UV 空间，圆形按像素宽高比校正）
            float3 skyLayer(float2 tuv)
            {
                float gy = saturate((tuv.y - 0.58) / 0.42);
                float3 col = lerp(_HorizonCol, _MidCol, smoothstep(0.0, 0.42, gy));
                col = lerp(col, _ZenithCol, smoothstep(0.34, 1.0, gy));

                float windT = _DongTime * (0.12 + abs(_Wind) * 0.35);
                float wisp = fbm(tuv * float2(7.0, 17.0) + float2(windT * 0.7, 0.03 * _DongTime));
                float wispFine = fbm(tuv * float2(19.0, 42.0) + float2(windT * 1.3, 0.0));

                // 银河带（斜贯夜空，随星辉出现）
                float bandAxis = (tuv.x * 0.72 + tuv.y * 0.62 - 0.92) + (wisp - 0.5) * 0.16;
                float band = exp(-bandAxis * bandAxis * 28.0);
                float dustLane = smoothstep(0.25, 0.75, fbm(tuv * float2(28, 46)));
                float mw = band * (0.45 + 0.55 * dustLane) * _StarAlpha * (1.0 - _Cloud * 0.75);
                col += float3(0.24, 0.23, 0.40) * mw * 1.35;

                // 星星两层 + 亮星十字芒
                if (_StarAlpha > 0.01)
                {
                    for (int L = 0; L < 2; L++)
                    {
                        float scale = L == 0 ? 165.0 : 290.0;
                        float2 sp = tuv * float2(1.7768, 1.0) * scale;
                        float2 cell = floor(sp);
                        float2 gv = frac(sp) - 0.5;
                        float h = hash21(cell + L * 71.7);
                        float on = step(L == 0 ? 0.955 : 0.94, h);
                        float2 jitter = (hash22(cell + 13.1) - 0.5) * 0.55;
                        float d = length(gv - jitter);
                        float tw = 0.62 + 0.38 * sin(_DongTime * (1.5 + h * 3.5) + h * 90.0);
                        float star = on * exp(-d * d * (L == 0 ? 360.0 : 680.0)) * tw;
                        float3 sc = lerp(float3(0.78, 0.88, 1.0), float3(1.0, 0.88, 0.72), hash21(cell + 7.7));
                        col += sc * star * _StarAlpha * (1.0 - _Cloud * 0.85) * (L == 0 ? 1.75 : 1.05);
                    }
                    // 稀疏散落的十字星芒主星
                    float2 bp = tuv * float2(1.7768, 1.0) * 52.0;
                    float2 bc = floor(bp), bg = frac(bp) - 0.5;
                    float bh = hash21(bc + 91.3);
                    if (bh > 0.80)
                    {
                        float2 j = (hash22(bc + 4.7) - 0.5) * 0.5;
                        float2 q = bg - j;
                        float core = exp(-dot(q, q) * 900.0);
                        float cross = exp(-abs(q.x) * 85.0 - abs(q.y) * 14.0) + exp(-abs(q.y) * 85.0 - abs(q.x) * 14.0);
                        float tw2 = 0.72 + 0.28 * sin(_DongTime * 2.1 + bh * 50.0);
                        col += float3(0.90, 0.94, 1.0) * (core * 1.4 + cross * 0.32) * tw2 * _StarAlpha * (1.0 - _Cloud * 0.85);
                    }
                }

                // 高空流云丝缕（有体积感地飘过月亮前后）
                float cl = smoothstep(0.52, 0.82, wisp * 0.72 + wispFine * 0.28);
                float3 cloudTint = lerp(_MidCol * 1.22 + float3(0.05,0.04,0.08), _HorizonCol * 1.18 + float3(0.08,0.03,0.02), _GoldenFactor + _DuskFactor * 0.6);
                cloudTint = lerp(cloudTint, float3(0.78, 0.86, 0.98), _Lightning * 0.8);
                col = lerp(col, cloudTint, cl * (0.16 + _Cloud * 0.38));

                // 太阳
                if (_SunPos.w > 0.001)
                {
                    float d = length((tuv - _SunPos.xy) * float2(1.7768, 1.0));
                    float disc = smoothstep(_SunPos.z, _SunPos.z * 0.88, d);
                    float glow = exp(-d * 11.0) * 0.50 + exp(-d * 34.0) * 0.42;
                    float3 sunCol = lerp(float3(1.0, 0.88, 0.66), float3(1.0, 0.62, 0.38), _GoldenFactor);
                    col += sunCol * (glow * _SunPos.w * (1.0 - _Cloud * 0.65));
                    col = lerp(col, sunCol * 1.18, disc * _SunPos.w * (1.0 - _Cloud * 0.85));
                }

                // 月亮（含月海纹理与冷暖月晕）
                if (_MoonPos.w > 0.001)
                {
                    float2 duv = (tuv - _MoonPos.xy) * float2(1.7768, 1.0);
                    float d = length(duv);
                    float r = _MoonPos.z;
                    float disc = smoothstep(r, r * 0.97, d);
                    float2 muv = duv / r;
                    float maria = fbm(muv * 2.4 + 4.2) * 0.6 + fbm(muv * 6.0 + 1.7) * 0.4;
                    float3 moonSurf = lerp(float3(0.74, 0.76, 0.84), float3(1.0, 0.985, 0.95), smoothstep(0.30, 0.70, maria));
                    float limb = saturate(1.0 - pow(saturate(d / r), 2.0) * 0.24);
                    float halo = exp(-d * 8.5) * 0.26 + exp(-d * 28.0) * 0.36 + exp(-d * 2.8) * 0.08;
                    float3 moonGlowCol = float3(0.76, 0.82, 1.0);
                    col += moonGlowCol * halo * _MoonPos.w * (1.0 - _Cloud * 0.48);
                    col = lerp(col, moonSurf * limb, disc * _MoonPos.w * (1.0 - _Cloud * 0.55));
                }

                col += float3(0.62, 0.70, 1.0) * _Lightning * (0.45 + 0.55 * gy);
                return col;
            }

            // 远景调色与山谷流动云雾
            float3 farLayer(float2 tuv, float3 skyBehind, float raysMask, out float3 mistGlow)
            {
                float4 f = tex2D(_FarTex, tuv);
                float lum = dot(f.rgb, float3(0.299, 0.587, 0.114));
                float night = 1.0 - _DayFactor;

                float3 nightMul = float3(0.36, 0.41, 0.72);
                float3 dayMul = float3(1.06, 1.12, 1.15);
                float3 col = f.rgb * lerp(nightMul, dayMul, _DayFactor);

                // 白昼远景空气透视（让宫殿远山更清亮通透）
                col += float3(0.10, 0.15, 0.18) * _DayFactor * lum;
                // 夜间远处宫殿灯火微暖（捕捉偏暖亮像素）
                float warmPix = saturate((f.r - f.b) * 4.0) * smoothstep(0.3, 0.65, lum);
                col += float3(0.55, 0.28, 0.06) * warmPix * night * 0.65;

                // 晨昏染金 / 绯霞染霞
                col = lerp(col, col * float3(1.28, 0.94, 0.78) + float3(0.12, 0.04, 0.01), _GoldenFactor * 0.75);
                col = lerp(col, col * float3(1.12, 0.80, 1.08) + float3(0.08, 0.01, 0.06), _DuskFactor * 0.6);

                // 四季季节调色（与四季模块解耦）
                float wS = _SeasonW.x, wU = _SeasonW.y, wA = _SeasonW.z, wW = _SeasonW.w;
                col = lerp(col, col * float3(1.07, 1.03, 1.09) + float3(0.035, 0.01, 0.025), wS * 0.75);
                col = lerp(col, col * float3(0.92, 1.10, 1.03), wU * 0.8);
                col = lerp(col, float3(lum * 1.32, lum * 0.92, lum * 0.58), wA * 0.42);
                col = lerp(col, lerp(lum * float3(0.80, 0.92, 1.12), float3(0.86, 0.93, 1.06), smoothstep(0.3, 0.85, lum) * 0.55), wW * 0.62);

                // 雨雪与云层压暗去饱和
                col *= 1.0 - _Cloud * 0.14;
                col = lerp(col, lum * float3(0.66, 0.74, 0.90), _Rain * 0.46);

                // 山谷与云海间流动的雾带（风驱动）
                float drift = _DongTime * (0.018 + abs(_Wind) * 0.045) * ( _Wind >= 0.0 ? 1.0 : -1.0 );
                float band1 = fbm(tuv * float2(5.5, 18.0) + float2(-drift, _DongTime * 0.004));
                float band2 = fbm(tuv * float2(11.0, 26.0) + float2(drift * 1.5 + 7.0, -_DongTime * 0.006));
                float mistBand = smoothstep(0.46, 0.82, band1 * 0.65 + band2 * 0.35);
                float altMask = smoothstep(0.34, 0.43, tuv.y) * (1.0 - smoothstep(0.58, 0.68, tuv.y));
                float mistA = mistBand * altMask * (0.18 + _Mist * 0.55 + wW * 0.12);
                float3 mistCol = lerp(_HorizonCol * 1.12 + float3(0.08, 0.07, 0.12), float3(0.86, 0.88, 0.96), _DayFactor * 0.5 + _Snow * 0.3);
                mistCol = lerp(mistCol, mistCol * float3(0.55, 0.62, 0.80), night * 0.45);
                mistCol += float3(0.4, 0.45, 0.7) * _Lightning * 0.5;
                col = lerp(col, mistCol, saturate(mistA));
                mistGlow = mistCol * mistA * f.a;

                // 瀑布水汽微光闪烁（左侧两处瀑布区域）
                float wf = exp(-pow((tuv.x - 0.355) / 0.008, 2.0)) * smoothstep(0.50, 0.56, tuv.y) * (1.0 - smoothstep(0.58, 0.62, tuv.y))
                         + exp(-pow((tuv.x - 0.378) / 0.009, 2.0)) * smoothstep(0.50, 0.56, tuv.y) * (1.0 - smoothstep(0.58, 0.62, tuv.y));
                col += float3(0.35, 0.52, 0.65) * wf * (0.08 + 0.06 * sin(_DongTime * 3.1 + tuv.y * 120.0)) * (0.5 + _DayFactor);

                // 与动态天空按 alpha 合成（天空只在山脊线上方露出）
                col = col * f.a + skyBehind * (1.0 - f.a);
                return col;
            }

            // 雨滴涟漪（透视椭圆扩散环，返回法线扰动与亮环强度）
            void rainRipples(float2 tuv, float time, out float2 grad, out float rim)
            {
                grad = float2(0, 0);
                rim = 0;
                float2 p = tuv * float2(72.0, 26.0);
                float2 baseCell = floor(p);
                for (int j = -1; j <= 1; j++)
                for (int i = -1; i <= 1; i++)
                {
                    float2 cell = baseCell + float2(i, j);
                    float2 rnd = hash22(cell);
                    float ph = frac(time * (0.8 + rnd.x * 0.6) + rnd.y * 7.0);
                    float2 center = cell + 0.2 + 0.6 * rnd;
                    float2 d = (p - center) * float2(1.0, 0.52);
                    float r = length(d);
                    float radius = ph * 0.40;
                    float ring = exp(-pow((r - radius) * 52.0, 2.0)) * (1.0 - ph) * (1.0 - ph);
                    rim += ring;
                    grad += (r > 1e-4 ? d / r : 0.0) * ring * ((r - radius) * 40.0);
                }
            }

            // 季节性飘落物：春樱瓣 / 夏流萤 / 秋银杏叶
            float3 seasonalParticles(float2 suv, float time, float3 baseCol, float lampProx)
            {
                float wS = _SeasonW.x * _BranchAlpha;
                float wU = _SeasonW.y * _BranchAlpha * saturate(0.25 + (1.0 - _DayFactor) * 1.1);
                float wA = _SeasonW.z * _BranchAlpha;
                float aspect = _ScreenAspect;
                float wind = _Wind;

                // 春：旋转樱瓣（预乘 alpha 前向叠加）
                if (wS > 0.003)
                {
                    float3 accP = float3(0, 0, 0);
                    float accA = 0;
                    for (int i = 0; i < 36; i++)
                    {
                        float fi = (float)i;
                        float h1 = hash11(fi * 13.7 + 1.1), h2 = hash11(fi * 7.3 + 5.2), h3 = hash11(fi * 3.9 + 9.4);
                        float speed = 0.042 + h2 * 0.045 + abs(wind) * 0.03;
                        float py = 0.62 - frac(h1 + time * speed) * 0.76;
                        float driftX = -wind * time * (0.06 + h3 * 0.05) + sin(time * (0.6 + h2) + fi) * 0.065;
                        float px = frac(h2 + driftX / max(1.0, aspect) + 100.0);
                        float2 pos = float2((px - 0.5) * aspect, py - 0.5);
                        float2 q = suv - pos;
                        float ang = time * (1.2 + h3 * 2.2) + fi * 2.3;
                        float ca = cos(ang), sa = sin(ang);
                        q = mul(float2x2(ca, -sa, sa, ca), q);
                        q.x *= 1.0 + 0.45 * abs(sin(time * (2.0 + h2 * 2.0) + fi));
                        float size = 0.010 + h3 * 0.007;
                        float d = length(q * float2(1.0, 1.42)) / size;
                        float a = (1.0 - smoothstep(0.82, 1.08, d)) * 0.88;
                        a *= 1.0 - 0.45 * (1.0 - smoothstep(0.0, 0.22, abs(q.x) / size)) * smoothstep(0.2, size * 0.7, q.y);
                        float3 pc = lerp(float3(0.98, 0.62, 0.73), float3(1.0, 0.91, 0.94), smoothstep(0.1, 0.85, d));
                        pc *= lerp(float3(0.66, 0.70, 0.98), float3(1.02, 1.0, 1.0), _DayFactor) + float3(0.12, 0.05, 0.02) * _GoldenFactor;
                        accP += (1.0 - accA) * pc * a;
                        accA += (1.0 - accA) * a;
                    }
                    baseCol = baseCol * (1.0 - accA * wS) + accP * wS;
                }

                // 夏：流萤微光
                if (wU > 0.003)
                {
                    float glow = 0;
                    for (int i = 0; i < 18; i++)
                    {
                        float fi = (float)i;
                        float h1 = hash11(fi * 5.13 + 2.1), h2 = hash11(fi * 9.71 + 8.3);
                        float px = (0.18 + 0.78 * h1) + sin(time * (0.21 + h2 * 0.25) + fi * 1.7) * 0.08 + sin(time * 0.13 + fi) * 0.04 - wind * 0.03 * sin(time * 0.2);
                        float py = (0.14 + 0.42 * h2) + cos(time * (0.17 + h1 * 0.2) + fi * 2.3) * 0.06;
                        float2 pos = float2((px - 0.5) * aspect, py - 0.5);
                        float d = length(suv - pos);
                        float pulse = pow(0.5 + 0.5 * sin(time * (1.4 + h2 * 1.8) + h1 * 40.0), 3.0);
                        glow += pulse * (exp(-d * 190.0) * 0.9 + exp(-d * 42.0) * 0.16);
                    }
                    baseCol += float3(0.78, 1.0, 0.38) * glow * wU;
                }

                // 秋：银杏扇叶与红枫旋转飘落（预乘 alpha 前向叠加）
                if (wA > 0.003)
                {
                    float3 accP = float3(0, 0, 0);
                    float accA = 0;
                    for (int i = 0; i < 30; i++)
                    {
                        float fi = (float)i;
                        float h1 = hash11(fi * 11.3 + 3.7), h2 = hash11(fi * 4.7 + 6.9), h3 = hash11(fi * 17.9 + 0.3);
                        float speed = 0.05 + h2 * 0.055 + abs(wind) * 0.055;
                        float py = 0.64 - frac(h1 + time * speed * 0.8) * 0.78;
                        float driftX = -wind * time * (0.09 + h3 * 0.07) + sin(time * (0.8 + h2) + fi * 1.9) * 0.085;
                        float px = frac(h2 + driftX / max(1.0, aspect) + 100.0);
                        float2 pos = float2((px - 0.5) * aspect, py - 0.5);
                        float2 q = suv - pos;
                        float ang = time * (1.6 + h3 * 2.8) + fi;
                        float ca = cos(ang), sa = sin(ang);
                        q = mul(float2x2(ca, -sa, sa, ca), q);
                        q.x *= 0.55 + 0.45 * abs(cos(time * (1.8 + h1 * 2.0) + fi));
                        float size = 0.012 + h3 * 0.008;
                        float d = length(q * float2(1.0, 1.2)) / size;
                        float theta = atan2(q.y, q.x);
                        float fan = 0.85 + 0.15 * cos(theta * 5.0);
                        float shape = 1.0 - smoothstep(fan * 0.8, fan, d);
                        float a = shape * 0.9;
                        float3 lc = lerp(float3(0.98, 0.74, 0.16), float3(0.88, 0.30, 0.15), step(0.74, h2));
                        lc = lerp(lc, float3(1.0, 0.86, 0.38), h3 * 0.4);
                        lc *= lerp(float3(0.58, 0.62, 0.92), float3(1.04, 1.0, 0.96), _DayFactor) + float3(0.12, 0.05, 0.0) * _GoldenFactor;
                        accP += (1.0 - accA) * lc * a;
                        accA += (1.0 - accA) * a;
                    }
                    baseCol = baseCol * (1.0 - accA * wA) + accP * wA;
                }

                return baseCol;
            }

            // 雨雪层（O(1) 网格雨丝 + 三层雪片，风雪共用风向，靠近灯笼的雪花被暖光染金）
            float3 precipLayer(float2 suv, float3 col, float raysHere, float lampWarm, float time_)
            {
                float aspect = _ScreenAspect;
                // 雨丝：两层速度视差
                if (_Rain > 0.01)
                {
                    for (int L = 0; L < 2; L++)
                    {
                        float slant = -_Wind * (L == 0 ? 0.48 : 0.62);
                        float2 dir = normalize(float2(slant, -1.0));
                        float2 perp = float2(-dir.y, dir.x);
                        float uPerp = dot(suv, perp) * (L == 0 ? 68.0 : 38.0);
                        float uPara = dot(suv, dir);
                        float colId = floor(uPerp);
                        float fx = frac(uPerp) - 0.5;
                        float h = hash11(colId * 1.73 + L * 31.1);
                        float speed = L == 0 ? 2.5 : 3.6;
                        float streakLen = (L == 0 ? 0.32 : 0.44) * (0.7 + h * 0.6);
                        float ph = frac(uPara * (L == 0 ? 0.85 : 0.62) - time_ * speed + h * 19.0);
                        float streakLine = (1.0 - smoothstep(0.02, L == 0 ? 0.11 : 0.16, abs(fx))) * step(1.0 - streakLen, ph);
                        float fadeTop = 0.55 + 0.45 * smoothstep(0.0, 0.5, suv.y);
                        float a = streakLine * _Rain * (L == 0 ? 0.13 : 0.20) * fadeTop;
                        float3 rc = lerp(float3(0.62, 0.72, 0.95), float3(0.95, 0.98, 1.0), saturate(raysHere * 0.7 + _Lightning));
                        rc = lerp(rc, float3(1.0, 0.80, 0.52), saturate(lampWarm * 0.8));
                        col = lerp(col, rc, saturate(a));
                    }
                }

                // 雪片：三层景深 + 风摆 + 灯下染金
                float snowAmt = _Snow;
                if (snowAmt > 0.01)
                {
                    float3 snowAdd = float3(0, 0, 0);
                    for (int L = 0; L < 3; L++)
                    {
                        float scale = L == 0 ? 42.0 : (L == 1 ? 26.0 : 14.0);
                        float fall = L == 0 ? 0.11 : (L == 1 ? 0.075 : 0.048);
                        float2 p = suv * scale;
                        p.y += time_ * fall * scale;
                        p.x += time_ * _Wind * (L == 0 ? 0.16 : (L == 1 ? 0.11 : 0.07)) * scale;
                        float2 cell = floor(p);
                        float2 gv = frac(p) - 0.5;
                        float2 rnd = hash22(cell + L * 53.3);
                        gv -= (rnd - 0.5) * 0.6;
                        gv.x -= sin(time_ * (0.8 + rnd.x) + rnd.y * 20.0) * 0.16;
                        float r = length(gv * float2(1.0, 1.0));
                        float size = (L == 0 ? 0.07 : (L == 1 ? 0.095 : 0.13)) * (0.6 + rnd.x * 0.8);
                        float flake = exp(-r * r / (size * size) * 2.2) * step(1.0 - snowAmt * 0.92, rnd.y * 0.35 + rnd.x * 0.65);
                        float alpha = flake * (L == 0 ? 0.38 : (L == 1 ? 0.58 : 0.80)) * snowAmt;
                        float3 sc = lerp(float3(0.76, 0.86, 1.0), float3(1.0, 0.90, 0.70), saturate(lampWarm));
                        sc *= 0.8 + 0.35 * _DayFactor + lampWarm * 0.4;
                        snowAdd = lerp(snowAdd, sc, saturate(alpha));
                        col = col * (1.0 - saturate(alpha)) + sc * saturate(alpha);
                    }
                }
                return col;
            }

            fixed4 frag(v2f i) : SV_Target
            {
                float t = _DongTime;
                float2 uv = i.uv;

                // 建筑层等比 cover 映射（不拉伸，绝不动地板）
                float fitS = min(1.0, _ScreenAspect / _TexAspect);
                float fitV = min(1.0, _TexAspect / _ScreenAspect);
                float2 tuvBase = (uv - 0.5) * float2(fitS, fitV) + 0.5;

                float2 par = _Parallax;
                float2 skyUV = tuvBase + par * float2(0.004, 0.003);
                float2 farUV = clamp(tuvBase + par * float2(0.005, 0.004), 0.001, 0.999);
                float2 roomUV = clamp(tuvBase + par * float2(0.011, 0.009), 0.001, 0.999);

                float3 sky = skyLayer(skyUV);
                float3 mistGlow;
                float3 scene = farLayer(farUV, sky, 0, mistGlow);

                // 光束强度估计（用于雨丝在光束里发亮）。虚拟光源放在画框外上方，形成斜射平行光帘而非头顶放射线。
                float2 rayOrigin = (_DayFactor > 0.35)
                    ? float2(lerp(0.22, 0.85, saturate(_SunPos.x)), 1.42)
                    : float2(1.06, 1.38);
                float rayCloudDim = saturate(1.0 - _Cloud * 0.78 - _Rain * 0.60);
                float rayStrength = _Rays * rayCloudDim;

                // 沿斜射方向投影的宽柔光帘（用低频平滑 fbm，边缘自然羽化）
                float2 vRay = farUV - rayOrigin;
                float axisCoord = vRay.x * 0.86 + vRay.y * 0.42;
                float shaftNoise = fbm(float2(axisCoord * 15.0 + t * 0.025, t * 0.018));
                float shaftFine = fbm(float2(axisCoord * 34.0 - t * 0.02, 3.7));
                float shafts = smoothstep(0.34, 0.78, shaftNoise * 0.72 + shaftFine * 0.28);
                float rayDist = exp(-length(vRay) * 0.95);
                float openingMask = smoothstep(0.19, 0.23, farUV.x) * (1.0 - smoothstep(0.94, 0.97, farUV.x));
                float raysHere = shafts * rayDist * openingMask * (0.55 + 0.45 * smoothstep(0.05, 0.55, farUV.y));

                // 灯笼位置与暖光邻近度（供粒子与雨丝染色）
                float2 lampUV = float2(0.062, 0.447);
                float lampProx = exp(-length((tuvBase - lampUV) * float2(1.4, 1.0)) * 6.5);

                // 近景室内与地板
                float4 r = tex2D(_RoomTex, roomUV);
                float lumR = dot(r.rgb, float3(0.299, 0.587, 0.114));
                float night = 1.0 - _DayFactor;
                float cloudDim = 1.0 - _Cloud * 0.25 - _Rain * 0.18;

                float3 roomLight = lerp(float3(0.62, 0.66, 0.94), float3(1.18, 1.17, 1.12), _DayFactor * cloudDim);
                roomLight = lerp(roomLight, roomLight * float3(1.14, 0.95, 0.88), _GoldenFactor * 0.55);
                roomLight = lerp(roomLight, roomLight * float3(1.06, 0.86, 1.0), _DuskFactor * 0.45);
                float3 roomCol = r.rgb * roomLight;
                // 白昼室内漫射补光（避免夜景底图在正午显得像黑夜）
                roomCol += float3(0.22, 0.21, 0.19) * lumR * _DayFactor * cloudDim + float3(0.018, 0.02, 0.028) * _DayFactor;

                // 地板区域处理：镜面天空反射 + 月光染金/染霞 + 雨滴涟漪 + 光影斑驳
                float floorMask = 1.0 - smoothstep(0.318, 0.332, roomUV.y);
                if (floorMask > 0.001)
                {
                    float wet = saturate(_Rain * 0.85 + _Snow * 0.35);
                    // 涟漪扰动 UV（靠近露台栏杆一侧雨更密）
                    float2 rgrad; float rrim;
                    float rainReach = saturate(0.35 + abs(_Wind) * 0.55 + _Mist * 0.2);
                    float rippleZone = floorMask * rainReach * smoothstep(0.22, 0.30, tuvBase.x);
                    rainRipples(roomUV, t, rgrad, rrim);
                    rrim *= rippleZone * _Rain;
                    rgrad *= rippleZone * _Rain;

                    // 地板天空镜面反射（菲涅尔：越靠近栏杆地平线反射越强）
                    float fres = pow(saturate((roomUV.y - 0.02) / 0.31), 1.8);
                    float3 reflSky = lerp(_MidCol, _HorizonCol, 0.55) * lerp(0.55, 1.05, _DayFactor);
                    float reflAmt = floorMask * _Reflect * (0.12 + 0.25 * fres + 0.28 * wet) * (0.4 + 0.6 * (1.0 - _Cloud * 0.5));
                    float2 reflUV = clamp(float2(roomUV.x + rgrad.x * 0.012, 0.62 - roomUV.y * 0.55 + rgrad.y * 0.01), 0.01, 0.99);
                    float3 skyMirror = lerp(reflSky, skyLayer(reflUV) * 0.85, 0.45);
                    roomCol = lerp(roomCol, roomCol * 0.65 + skyMirror * 0.5, saturate(reflAmt));

                    // 雨天加深湿润漆色并加涟漪高光
                    roomCol *= 1.0 - wet * 0.16 * floorMask;
                    roomCol += float3(0.65, 0.76, 1.0) * rrim * (0.045 + 0.05 * night + 0.08 * _LampPower * lampProx);

                    // 白昼时柔化底图原有的蓝色月光带，改为阳光暖调
                    float blueStreak = saturate((r.b - r.r) * 3.0) * floorMask * smoothstep(0.55, 0.75, roomUV.x);
                    roomCol = lerp(roomCol, roomCol * float3(1.16, 1.06, 0.86), blueStreak * _DayFactor * 0.85);

                    // 竹影/枝影斑驳（随风轻移）
                    float2 shUV = roomUV * float2(13.0, 24.0) + float2(t * (0.06 + _Wind * 0.28), sin(t * 0.4) * 0.35);
                    float sh = smoothstep(0.46, 0.74, fbm(shUV));
                    float patchMask = exp(-pow((roomUV.x - (rayOrigin.x > 0.6 ? 0.66 : 0.52)) / 0.24, 2.0));
                    float lightOnFloor = _Dapple * (rayStrength * 0.85 + night * _MoonPos.w * 0.25);
                    roomCol *= 1.0 - sh * patchMask * floorMask * lightOnFloor * 0.42;
                    // 光束落在地板上的暖斑/银斑
                    float floorBeam = exp(-pow((roomUV.x - (rayOrigin.x * 0.35 + 0.45)) / 0.17, 2.0)) * patchMask * floorMask;
                    float3 beamCol = lerp(float3(0.72, 0.84, 1.0), lerp(float3(1.0, 0.90, 0.68), float3(1.0, 0.66, 0.40), _GoldenFactor), _DayFactor);
                    roomCol += beamCol * floorBeam * (1.0 - sh * 0.75) * rayStrength * 0.28;
                }

                // 灯笼暖光光池（黄昏与夜晚亮起，呼吸摇曳）
                float flick = 1.0 + 0.045 * sin(t * 2.1) + 0.025 * sin(t * 5.3 + 1.2) + 0.02 * sin(t * 0.7);
                float lampEnh = max(_LampGlow, 0.45);
                float lampPower = _LampPower * lampEnh * flick;
                float lampPool = exp(-length((roomUV - lampUV) * float2(1.35, 1.0)) * 4.2);
                float lampFloorStreak = exp(-pow((roomUV.x - 0.085) / 0.075, 2.0)) * exp(-roomUV.y * 5.2) * floorMask;
                float3 lampWarmCol = float3(1.0, 0.58, 0.22);
                roomCol += lampWarmCol * (lampPool * 0.22 + lampFloorStreak * 0.12) * lampPower;

                // 合成近景层
                scene = lerp(scene, roomCol, r.a);

                // 室内与山谷整体体积光束（在房间之上、枝桠与天气之下）
                float3 rayCol = lerp(float3(0.64, 0.78, 1.0), lerp(float3(1.0, 0.88, 0.62), float3(1.0, 0.64, 0.38), _GoldenFactor), _DayFactor);
                float rayGain = lerp(0.11, 0.14, _DayFactor);
                scene += rayCol * raysHere * rayGain * (0.75 + 0.25 * fbm(tuvBase * 16.0 + t * 0.1));

                // 雾霭弥散（穿过长廊的低雾，风大时流动更快）
                float lowFog = fbm(tuvBase * float2(3.5, 7.0) + float2(t * (0.02 + abs(_Wind) * 0.05) * (_Wind >= 0 ? 1 : -1), t * 0.005));
                float fogBand = smoothstep(0.36, 0.85, lowFog) * smoothstep(0.62, 0.42, tuvBase.y) * smoothstep(0.18, 0.24, tuvBase.x);
                float3 fogCol = lerp(_HorizonCol * 1.15, float3(0.82, 0.86, 0.95), _DayFactor * 0.6);
                fogCol = lerp(fogCol, fogCol * float3(0.5, 0.56, 0.78), night * 0.5);
                scene = lerp(scene, fogCol, fogBand * (_Mist * 0.52 + _Snow * 0.10));

                // 四季前景枝桠（风摆 + 叶尖颤动 + 四季受光）
                float2 branchUV = tuvBase + par * float2(0.016, 0.013);
                float2 pivot = float2(1.04, 1.02);
                float distFromPivot = length((branchUV - pivot) * float2(1.2, 1.0));
                float swayW = smoothstep(0.04, 0.48, distFromPivot);
                float swayPhase = branchUV.x * 7.0 - branchUV.y * 4.0;
                float swayX = -(sin(t * 1.15 + swayPhase) * 0.0045 + sin(t * 0.47) * 0.008) * (_Wind * 2.4 + 0.18 * sign(_Wind)) * swayW;
                float swayY = cos(t * 0.93 + branchUV.x * 6.0) * 0.0035 * abs(_Wind) * swayW;
                float flutter = sin(t * 5.4 + branchUV.x * 52.0 + branchUV.y * 38.0) * 0.0011 * abs(_Wind) * swayW;
                float2 swayUV = branchUV - float2(swayX, swayY) + float2(flutter, -flutter * 0.5);

                float4 b0 = float4(0,0,0,0), b1 = float4(0,0,0,0), b2 = float4(0,0,0,0), b3 = float4(0,0,0,0);
                if (_SeasonW.x > 0.001) { float4 t0 = tex2D(_Branch0, swayUV); b0 = float4(t0.rgb * t0.a * _SeasonW.x, t0.a * _SeasonW.x); }
                if (_SeasonW.y > 0.001) { float4 t1 = tex2D(_Branch1, swayUV); b1 = float4(t1.rgb * t1.a * _SeasonW.y, t1.a * _SeasonW.y); }
                if (_SeasonW.z > 0.001) { float4 t2 = tex2D(_Branch2, swayUV); b2 = float4(t2.rgb * t2.a * _SeasonW.z, t2.a * _SeasonW.z); }
                if (_SeasonW.w > 0.001) { float4 t3 = tex2D(_Branch3, swayUV); b3 = float4(t3.rgb * t3.a * _SeasonW.w, t3.a * _SeasonW.w); }
                float4 bSum = b0 + b1 + b2 + b3; // 预乘 alpha 加权混合
                if (_BranchAlpha > 0.001)
                {
                    float3 branchLight = lerp(float3(0.58, 0.64, 0.95), float3(1.05, 1.06, 1.03) * cloudDim, _DayFactor);
                    branchLight += float3(0.22, 0.09, 0.02) * _GoldenFactor;
                    // 雪枝高光在夜里保持霜雪清亮
                    float bLum = dot(bSum.rgb, float3(0.299,0.587,0.114)) / max(bSum.a, 1e-4);
                    float snowWhite = smoothstep(0.72, 0.96, bLum) * _SeasonW.w;
                    branchLight = lerp(branchLight, float3(0.88, 0.95, 1.12), snowWhite * night * 0.85);
                    // 月光/天光边缘色温
                    bSum.rgb *= branchLight;
                    scene = scene * (1.0 - saturate(bSum.a) * _BranchAlpha) + bSum.rgb * _BranchAlpha;
                }

                // 闪电照亮全屋（窗外强光反照）
                if (_Lightning > 0.001)
                {
                    float lightningFall = saturate(1.25 - tuvBase.x * 0.65);
                    scene += float3(0.55, 0.62, 0.95) * _Lightning * lightningFall * 0.45 * (0.4 + 0.6 * r.a);
                }

                // 光尘浮动（光束中的微尘/夜间微光尘）
                if (_Motes > 0.01)
                {
                    float2 mp = tuvBase * float2(26.0, 14.0) + float2(t * (_Wind * 0.5 + 0.12), -t * 0.09);
                    float2 mc = floor(mp), mg = frac(mp) - 0.5;
                    float2 mrnd = hash22(mc);
                    float md = length(mg - (mrnd - 0.5) * 0.5);
                    float spark = step(0.72, mrnd.x) * exp(-md * md * 160.0) * (0.5 + 0.5 * sin(t * 1.8 + mrnd.y * 30.0));
                    float moteVis = _Motes * (0.25 + raysHere * 2.2) * smoothstep(0.05, 0.25, tuvBase.y);
                    scene += lerp(float3(0.75, 0.88, 1.0), float3(1.0, 0.78, 0.42), _DayFactor) * spark * moteVis * 0.55;
                }

                // 季节飘落物 + 雨雪天气层（屏幕像素比例空间，粒子圆正）
                float2 suv = (uv - 0.5) * float2(_ScreenAspect, 1.0);
                scene = seasonalParticles(suv, t, scene, lampProx);
                scene = precipLayer(suv, scene, raysHere, lampProx * _LampPower, t);

                // 收尾曝光、轻柔和 vignette 与桌面图标可读性压暗
                scene *= _Exposure;
                float vig = 1.0 - 0.13 * saturate(dot((uv - 0.5) * float2(1.25, 1.0), (uv - 0.5) * float2(1.25, 1.0)) * 2.0);
                scene *= vig * (1.0 - _Dim);
                return fixed4(saturate(scene), 1.0);
            }
            ENDCG
        }
    }
}
