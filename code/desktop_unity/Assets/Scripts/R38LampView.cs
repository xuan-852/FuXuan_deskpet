#if UNITY_EDITOR || FX_DAILY
using System;
using UnityEngine;
using Object = UnityEngine.Object;

internal sealed class R38LampView : IDisposable
{
    readonly GameObject[] dots = new GameObject[2];
    readonly Material[] ink = new Material[2];
    readonly Texture2D stamp;

    public R38LampView(int layer)
    {
        stamp = new Texture2D(64,64,TextureFormat.RGBA32,false);
        stamp.wrapMode = TextureWrapMode.Clamp;
        for (int y=0; y<64; ++y)
        for (int x=0; x<64; ++x)
        {
            float u=Mathf.Abs(x-31.5f)/32, v=Mathf.Abs(y-31.5f)/32;
            float r=u*u+v*v;
            float rays=Mathf.Pow(Mathf.Clamp01(1-Mathf.Sqrt(u)-Mathf.Sqrt(v)*.91f),2);
            float core=Mathf.Exp(-85*r);
            var c=Color.Lerp(new Color(1,.54f,.13f),new Color(1,1,.96f),Mathf.Clamp01(2*core+3*rays));
            c.a=Mathf.Clamp01(1.2f*core+.62f*Mathf.Exp(-7*r)+8*rays);
            stamp.SetPixel(x,y,c);
        }
        stamp.Apply(false,true);
        for(int i=0;i<2;++i)
        {
            var dot=dots[i]=GameObject.CreatePrimitive(PrimitiveType.Quad);
            dot.name="Isolated light";
            dot.hideFlags=HideFlags.HideAndDontSave;
            dot.layer=layer;
            dot.GetComponent<Collider>().enabled=false;
            var material=ink[i]=new Material(Shader.Find("Sprites/Default")) { mainTexture=stamp };
            material.color=i==0 ? Color.white : new Color(.54f,.95f,1);
            dot.GetComponent<Renderer>().sharedMaterial=material;
        }
    }

    public void Present(int count, Vector3 a, Vector3 b, float t)
    {
        for (int i=0;i<2;++i)
        {
            dots[i].SetActive(i<count);
            if (i>=count) continue;
            dots[i].transform.position=i==0?a:b;
            dots[i].transform.localScale=Vector3.one*(.164f+.011f*Mathf.Sin(4*t+i));
        }
    }
    public void Dispose()
    {
        foreach(var dot in dots) Object.Destroy(dot);
        foreach(var m in ink) Object.Destroy(m);
        Object.Destroy(stamp);
    }
}
#endif
