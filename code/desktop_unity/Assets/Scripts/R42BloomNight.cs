#if UNITY_EDITOR || FX_DAILY
using UnityEngine;
using static UnityEngine.Mathf;

internal sealed partial class R41Bloom
{
    // Keep the same painted addresses as the contact surface. Unlike a
    // contour drawing, this version carries light through the petal itself.
    const int NightWater = 0x82f9f2, NightHoney = 0xffae53, NightMilk = 0xfff6c9;
    static readonly int[] NightRoot = {0x221646, 0x392064, 0x6a2e68};
    static readonly int[] NightBody = {0x3654a5, 0x8050ae, 0xda627d};
    static readonly int[] NightGlass = {0x44c7ce, 0xb39fe8, 0xffbf84};
    static readonly int[] NightRay = {NightWater, 0xe0ccff, NightMilk};
    readonly float[] nightAlpha = new float[Samples];

    private void Night(bool[] lit, Vector3 light)
    {
        var eye = Quaternion.Inverse(facing)*Vector3.back;
        var reflection = (light+eye).normalized;
        // Worst case per petal: 160 patches, 40 lip segments, 47
        // two-quad points and six three-quad motes. Under 6500 with
        // stamens, companions, pendant and the 72-sample wake included.
        foreach (var blade in petals)
            NightPetal(blade,lit,light,eye,reflection);
        NightHeart(lit);
        NightSpray(lit,companions,12,0x79dedf);
        NightSpray(lit,companions+13,12,0xd9adff);
        NightSpray(lit,pendant,14,0x80aaff);
        for (int i=drop;i<drop+4;i++)
            if (lit[i])
                Glow(view[i],stroke*.73f,RGB(NightWater),.22f+.42f*Heat(view[i]),Brush.Pearl);
    }

    void NightPetal(Petal blade, bool[] lit, Vector3 light, Vector3 eye, Vector3 reflection)
    {
        int layer = blade.Layer;
        float seed = blade.Phase;
        var rim = RGB(NightRay[layer]);
        var honey = RGB(NightHoney);
        // Uneven translucency breaks up the outer silhouette. The contact
        // positions stay fixed even where the tips dissolve into the mist.
        float veil = layer==2 ? .09f : .69f*Pow(.5f+.5f*Cos(seed+.83f),2);
        float drive = (.65f+.35f*power)*(1-veil);
        int lip = Cos(seed)>.12f ? Columns : 0;
        for (int r=0;r<=Rows*2;r++)
        {
            float t = r/(Rows*2f);
            float wave = .5f+.5f*Sin(6*t-clock*.94f+seed);
            float roll = SmoothStep(0,1,InverseLerp(.22f,.97f,t));
            var pigment = Tint(NightRoot[layer],NightBody[layer],SmoothStep(0,1,t*1.76f));
            for (int c=0;c<=Columns*2;c++)
            {
                int n = Node(r,c);
                var p = silk[n] = facing*blade.Surface[n];
                var normal = blade.Normal[n];
                float v = c/(float)Columns-1;
                float hot = Heat(p);
                float side = Abs(Vector3.Dot(normal,eye));
                float diffuse = Abs(Vector3.Dot(normal,light));
                float gloss = Pow(Abs(Vector3.Dot(normal,reflection)),11);
                float fold = v*(lip==0 ? -1 : 1);
                float ridge = Max(0,fold)*Max(0,fold);
                float scatter = .5f+.25f*diffuse+.2f*ridge+.15f*wave-.22f*p.z;
                var shade = Color32.Lerp(pigment,RGB(NightGlass[layer]),roll*scatter);
                // The far side lives in shadow. A narrow reflection rolls
                // across the curved face as the object turns in the light.
                float caustic = (.31f*gloss+.13f*(1-side)+.19f*ridge*wave)*t;
                shade = Color32.Lerp(shade,rim,caustic*drive+.09f*wave*wave*(1-v*v)*t);
                float amber = layer==2 ? .44f*(1-t)*(.6f+.4f*diffuse) : 0;
                colour[n] = Color32.Lerp(shade,honey,amber+hot*.82f);
                float density = .30f+.18f*side+.10f*diffuse+.12f*roll
                    +.1f*ridge-.17f*p.z+.14f*gloss+.26f*hot;
                float fade = veil*SmoothStep(0,1,InverseLerp(.43f,.93f,t+.13f*fold));
                nightAlpha[n] = Clamp01(density*(1-fade*(1-hot)));
            }
        }

        for (int r=0;r<Rows;r++)
        for (int c=0;c<Columns;c++)
        {
            if (!lit[blade.Sample(r,c)] || !lit[blade.Sample(r,c+1)] ||
                !lit[blade.Sample(r+1,c)] || !lit[blade.Sample(r+1,c+1)]) continue;
            for (int u=2*r;u<2*r+2;u++)
            for (int v=2*c;v<2*c+2;v++)
            {
                int n = Node(u,v), m = Node(u+1,v);
                int start = count;
                Panel(n,n+1,m+1,m,1);
                if (count==start) continue;
                int index = start*4;
                colours[index].a = (byte)(255*opacity*nightAlpha[n]);
                colours[index+1].a = (byte)(255*opacity*nightAlpha[n+1]);
                colours[index+2].a = (byte)(255*opacity*nightAlpha[m+1]);
                colours[index+3].a = (byte)(255*opacity*nightAlpha[m]);
            }
        }
        for (int r=0;r<Rows*2;r++)
        {
            if (!lit[blade.Sample(r/2,lip)] || !lit[blade.Sample(r/2+1,lip)]) continue;
            int n = Node(r,lip*2);
            var p = silk[n];
            var q = silk[Node(r+1,lip*2)];
            float t = (r+.5f)/(Rows*2);
            float gleam = .5f+.5f*Sin(6.6f*t-seed-clock*.83f);
            float catchLight = SmoothStep(0,1,InverseLerp(.29f,.94f,t))*
                (.25f+.52f*gleam-.22f*p.z)*drive;
            Thread(p,q,stroke*(.24f+.44f*catchLight),rim,catchLight,-1);
            if (catchLight>.38f) Glow(p,.087f,rim,.24f*catchLight);
        }

        // Leave a visible seed for isolated painted points. The completed
        // flower keeps its neighbouring surfaces, not a dotted wireframe.
        for (int r=0;r<=Rows;r++)
        for (int c=0;c<=Columns;c++)
        {
            if ((r==0 || r==Rows) && c!=0) continue;
            int i = blade.Sample(r,c);
            if (!lit[i]) continue;
            var p = view[i];
            float hot = Heat(p);
            bool lone = (r>0 && !lit[blade.Sample(r-1,c)]) ||
                        (r<Rows && !lit[blade.Sample(r+1,c)]);
            float spark = r==Rows ? .21f+.34f*Sin(seed+clock*.74f) : 0;
            float shine = Max(lone ? .67f : spark*(1-veil),hot);
            if (shine<.04f) continue;
            Glow(p,.12f,rim,shine*.67f);
            Glow(p,stroke+.004f,RGB(NightMilk),shine,Brush.Pearl);
        }

        // Motes follow a painted rib, rise off it and fade before wrapping.
        for (int j=0;j<6;j++)
        {
            float a = seed*1.07f+j*2.36f;
            float u = Repeat(.38197f*j+seed+clock*(.146f+.047f*Cos(a)),1);
            float path = Rows*(.24f+.76f*u);
            int r = Min(Rows-1,(int)path);
            int c = (j*3+layer)%5;
            int i = blade.Sample(r,c), k = blade.Sample(r+1,c);
            if (!lit[i] || !lit[k]) continue;
            var basePoint = Vector3.Lerp(view[i],view[k],path-r);
            var drift = new Vector3(.044f*Sin(a+clock),.08f+.097f*u,.053f*Cos(a+clock));
            var p = basePoint+facing*drift*u*u;
            float pulse = Sin(PI*u)*(.57f+.43f*Cos(clock*1.7f+a));
            float glow = pulse*drive*(j==0 ? 1 : detail*.87f);
            Glow(p,.015f+stroke*.35f,rim,glow,Brush.Pearl);
            if (j==0)
            {
                Glow(p,.106f,rim,.61f*glow);
                Glow(p,.049f,RGB(NightMilk),glow*glow,Brush.Flare);
            }
        }
    }

    void NightHeart(bool[] lit)
    {
        var honey = RGB(NightHoney);
        var milk = RGB(NightMilk);
        for (int i=0;i<10;i++)
        {
            int endPoint = stamens+9*i+8;
            bool central = i==9;
            float phase = 2.44f*i;
            float pulse = .5f+.5f*Sin(1.55f*clock+phase);
            float strength = central ? 1 : .59f+.29f*Cos(phase);
            for (int j=0;j<9;j++)
            {
                int n = endPoint-8+j;
                if (!lit[n]) continue;
                var p = view[n];
                float t = j/8f;
                float hot = Heat(p);
                if (j>0 && lit[n-1])
                    Thread(view[n-1],p,stroke*(.19f+.29f*t),
                        Tint(0xd6668a,NightMilk,t),(.2f+.6f*t)*strength+hot);
                if (central && j>=2)
                {
                    // A warm haze emerging through the cup, brightest below
                    // the seed. No opaque outline around the source.
                    Glow(p,.37f,RGB(0xff763e),.25f+.08f*power);
                    Glow(p,.15f,honey,.28f+.11f*pulse);
                }
                if (j<8)
                {
                    if (hot>0 || j==0 || !lit[n-1])
                        Glow(p,stroke,milk,.53f+.45f*hot,Brush.Pearl);
                    continue;
                }
                float peak = strength*(.72f+.28f*pulse)+hot;
                Glow(p,central ? .30f : .11f,honey,.87f*peak);
                Glow(p,central ? .135f : .05f,milk,.81f*peak);
                Glow(p,(central ? .032f : .014f)+stroke*.48f,milk,peak,Brush.Pearl);
                if (central) Glow(p,.073f+.017f*pulse,milk,.81f,Brush.Flare);
            }
            if (!lit[endPoint]) continue;
            // A loose plume curls to one side of the aperture. More seeds
            // share that warmer current than escape over the shaded side.
            int grains = i<3 ? 8 : 2;
            for (int j=0;j<grains;j++)
            {
                float a = phase+j*2.75f;
                float t = Repeat(i*.219f+j*.382f+clock*(.22f+.083f*Sin(a)),1);
                var breeze = new Vector3(.23f+.135f*Cos(a+3*t),
                    .32f+.15f*Sin(a+1.8f*t),.18f*Sin(a+2*t));
                var p = view[endPoint]+facing*breeze*t;
                float size = .007f+.012f*(.5f+.5f*Cos(a));
                float fade = Sin(t*PI)*(.58f+.33f*Cos(a+clock*2.3f));
                Glow(p,size+stroke*.34f,milk,fade,Brush.Pearl);
                if (j%3==0) Glow(p,.089f,honey,fade*.65f);
            }
        }
    }

    void NightSpray(bool[] lit, int start, int last, int tint)
    {
        // Feature addresses remain legible at arm's length as isolated
        // reflections. The faint falling drop has no solid chain or clasp.
        for (int j=0;j<=last;j++)
        {
            int i = start+j;
            if (!lit[i]) continue;
            var p = view[i];
            float hot = Heat(p);
            float drift = .5f+.5f*Cos(clock*1.08f+j*.64f+start);
            bool endPoint = j==last;
            float shine = endPoint ? .62f+.31f*drift : .1f+.22f*drift;
            if (j%4!=1 && !endPoint) shine*=.27f;
            float size = endPoint ? .016f+stroke*.48f : stroke*.87f;
            Glow(p,size,RGB(endPoint ? NightMilk : tint),shine+hot,Brush.Pearl);
            if (endPoint || hot>0)
            {
                Glow(p,.109f,RGB(tint),.7f*shine+hot);
                if (start==companions || hot>.1f)
                    Glow(p,.041f,RGB(NightMilk),.55f*shine+hot,Brush.Flare);
            }
        }
    }
}
#endif
