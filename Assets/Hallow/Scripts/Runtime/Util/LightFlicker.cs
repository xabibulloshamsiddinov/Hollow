using UnityEngine;

namespace Hallow.Util
{
    /// <summary>Animates a light for atmosphere: fire flicker, a broken street lamp that cuts out now and
    /// then, or an emergency strobe. Purely visual and local (not networked).</summary>
    [RequireComponent(typeof(Light))]
    public class LightFlicker : MonoBehaviour
    {
        public enum Mode
        {
            Fire,
            Broken,
            Strobe,
        }

        [SerializeField] Mode mode;
        [SerializeField] float speed = 1f;
        [SerializeField, Range(0f, 1f)] float phase;
        [Tooltip("Optional emissive part that goes dark together with the light (Broken / Strobe).")]
        [SerializeField] Renderer glow;
        [SerializeField] Material glowOn, glowOff;
        [Tooltip("Optional renderer (e.g. a light cone) shown only while the light is on.")]
        [SerializeField] Renderer extra;

        Light lightSource;
        float baseIntensity, seed, nextToggle;
        bool on = true;

        void Awake()
        {
            lightSource = GetComponent<Light>();
            baseIntensity = lightSource.intensity;
            seed = Random.value * 100f;
        }

        void Update()
        {
            switch (mode)
            {
                case Mode.Fire:
                {
                    float t = Time.time * speed;
                    float n = Mathf.PerlinNoise(seed, t * 5f);
                    lightSource.intensity = baseIntensity * (0.7f + 0.45f * n + 0.08f * Mathf.Sin(t * 31f + seed));
                    break;
                }
                case Mode.Broken:
                    if (Time.time >= nextToggle)
                    {
                        on = !on;
                        // long stretches on, short stutters off (sometimes a few in a row)
                        nextToggle = Time.time + (on ? Random.Range(0.05f, Random.value < 0.3f ? 0.2f : 4f) : Random.Range(0.04f, 0.25f));
                        SetGlow(on);
                    }
                    lightSource.intensity = on ? baseIntensity : baseIntensity * 0.04f;
                    break;
                case Mode.Strobe:
                {
                    bool lit = Mathf.Repeat(Time.time * speed + phase, 1f) < 0.5f;
                    if (lit != on)
                    {
                        on = lit;
                        SetGlow(on);
                    }
                    lightSource.intensity = on ? baseIntensity : 0f;
                    break;
                }
            }
        }

        void SetGlow(bool lit)
        {
            if (glow != null && glowOn != null && glowOff != null) glow.sharedMaterial = lit ? glowOn : glowOff;
            if (extra != null) extra.enabled = lit;
        }
    }
}
