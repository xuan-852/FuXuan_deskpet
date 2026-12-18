using System;
using System.Collections.Generic;

/// <summary>
/// Unified Motion Foundation & Role Style Conditioning contract (System 6 <-> System 1 / G3.1).
/// Strictly decoupled from Codex's G3.1 / L2 training code: new characters supply morphological and
/// stylistic conditioning parameters without retraining or modifying research scripts.
/// </summary>
[Serializable]
public sealed class MotionStyleCondition
{
    public string PackId = CharacterPackLoader.DefaultPackId;
    public int CharacterEpoch;
    public float HeightMeters = CharacterRigAdaptation.BaselineReferenceHeightMeters;
    public float HeightScaleRatio = 1.0f;
    public float LegHeightScale = 1.0f;
    public float PoiseGrace = 0.5f;
    public float ArmOpenness = 0.35f;
    public float GaitCadenceScale = 1.0f;
    public float EnergyLevel = 0.5f;
    public string PreferredCerebellum = "m4_matching";

    public static MotionStyleCondition FromAdaptation(CharacterRigAdaptation adapt, CharacterPackManifest manifest, int characterEpoch = 0)
    {
        float ratio = adapt?.HeightScaleRatio ?? 1.0f;
        // Taller legs naturally step slightly slower at the same linear speed (Froude scaling ~ 1 / sqrt(L))
        float cadenceScale = ratio > 0.1f ? (float)(1.0 / Math.Sqrt(ratio)) : 1.0f;
        string preferred = "m4_matching";
        if (manifest?.Capabilities?.MotionCerebellum != null && manifest.Capabilities.MotionCerebellum.Count > 0)
            preferred = manifest.Capabilities.MotionCerebellum[0];

        return new MotionStyleCondition
        {
            PackId = adapt?.PackId ?? CharacterPackLoader.DefaultPackId,
            CharacterEpoch = characterEpoch,
            HeightMeters = adapt?.HeightMeters ?? CharacterRigAdaptation.BaselineReferenceHeightMeters,
            HeightScaleRatio = ratio,
            LegHeightScale = adapt?.LegHeightScale ?? 1.0f,
            GaitCadenceScale = cadenceScale,
            PreferredCerebellum = preferred,
        };
    }
}

public interface IMotionFoundationAdapter
{
    string FoundationId { get; }
    bool SupportsCerebellum(string cerebellumId);
    void ApplyStyleCondition(MotionStyleCondition condition);
    MotionStyleCondition CurrentCondition { get; }
}

/// <summary>
/// Default runtime router selecting the best compatible motion foundation for the active character pack.
/// </summary>
public sealed class MotionFoundationRouter
{
    private readonly List<IMotionFoundationAdapter> _adapters = new List<IMotionFoundationAdapter>();

    public IMotionFoundationAdapter ActiveAdapter { get; private set; }

    public void Register(IMotionFoundationAdapter adapter)
    {
        if (adapter != null) _adapters.Add(adapter);
    }

    public IMotionFoundationAdapter BindForCharacter(CharacterPackEntry entry, int characterEpoch)
    {
        CharacterRigAdaptation adapt = CharacterRigAdaptation.FromEntry(entry);
        MotionStyleCondition cond = MotionStyleCondition.FromAdaptation(adapt, entry?.Manifest, characterEpoch);
        List<string> supported = entry?.Manifest?.Capabilities?.MotionCerebellum;

        IMotionFoundationAdapter chosen = null;
        if (supported != null)
        {
            foreach (string id in supported)
            {
                foreach (IMotionFoundationAdapter adapter in _adapters)
                {
                    if (adapter.SupportsCerebellum(id))
                    {
                        cond.PreferredCerebellum = id;
                        chosen = adapter;
                        break;
                    }
                }
                if (chosen != null) break;
            }
        }

        if (chosen == null && _adapters.Count > 0)
            chosen = _adapters[0];

        chosen?.ApplyStyleCondition(cond);
        ActiveAdapter = chosen;
        return chosen;
    }
}
