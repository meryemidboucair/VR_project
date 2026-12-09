using System.Collections;
using UnityEngine;

namespace MovieGraph
{
    /// <summary>
    /// Retours sensoriels : sons spatialisés générés procéduralement (aucun fichier audio)
    /// + vibrations des manettes Quest.
    /// </summary>
    public class MovieGraphFeedback : MonoBehaviour
    {
        public static MovieGraphFeedback Instance { get; private set; }

        [Range(0f, 1f)] public float volume = 0.6f;

        AudioClip hoverClip, openClip, closeClip, closeAllClip, errorClip, whooshClip;
        float lastWhoosh;
        const int Rate = 44100;

        void Awake()
        {
            Instance = this;
            hoverClip = Tone("hover", 0.035f, 2400f, 2400f, 0.18f, 60f);
            openClip = Chime("open", 0.45f, new[] { 523.25f, 783.99f, 1046.5f });         // do-sol-do : ça s'ouvre
            closeClip = Chime("close", 0.35f, new[] { 1046.5f, 783.99f });                // descend : ça se ferme
            closeAllClip = Chime("closeAll", 0.8f, new[] { 1318.5f, 1046.5f, 783.99f, 523.25f });
            errorClip = Tone("error", 0.18f, 220f, 180f, 0.4f, 12f);
            whooshClip = Whoosh();
        }

        // ---------------------------------------------------------------- API

        public void Hover(Vector3 pos) { Play(hoverClip, pos, 0.35f); Haptic(0.15f, 0.02f); }
        public void Open(Vector3 pos) { Play(openClip, pos, 1f); Haptic(0.6f, 0.08f); }
        public void Close(Vector3 pos) { Play(closeClip, pos, 0.9f); Haptic(0.4f, 0.06f); }
        public void CloseAll(Vector3 pos) { Play(closeAllClip, pos, 1f); Haptic(0.9f, 0.2f); }
        public void Error(Vector3 pos) { Play(errorClip, pos, 0.7f); Haptic(0.3f, 0.15f); }

        // ---- Séance de cinéma

        AudioClip murmurClip, beepClip;

        /// <summary>Brouhaha d'une salle qui se tait (≈ 4 s) : début de séance.</summary>
        public void Murmur(Vector3 pos)
        {
            if (murmurClip == null) murmurClip = CrowdMurmur();
            Play(murmurClip, pos, 0.55f, 0.4f);
        }

        /// <summary>Bip du compte à rebours de pellicule.</summary>
        public void Beep(Vector3 pos)
        {
            if (beepClip == null) beepClip = Tone("beep", 0.12f, 1000f, 1000f, 0.35f, 4f);
            Play(beepClip, pos, 0.6f, 0.9f);
        }

        /// <summary>
        /// Brouhaha : plusieurs "voix" = bruit filtré dans les fréquences de la parole, modulé au rythme des syllabes ;
        /// le volume baisse progressivement jusqu'au silence (la salle se tait quand la lumière s'éteint).
        /// </summary>
        static AudioClip CrowdMurmur()
        {
            const float duration = 4f;
            int n = Mathf.CeilToInt(duration * Rate);
            var data = new float[n];
            var rng = new System.Random(11);
            const int voices = 9;
            for (int v = 0; v < voices; v++)
            {
                float cutoff = 0.04f + 0.05f * (float)rng.NextDouble();      // timbre propre à chaque voix
                float syllable = 3f + 3f * (float)rng.NextDouble();          // 3 à 6 syllabes / s
                float phase = (float)rng.NextDouble() * 10f;
                float lp = 0f, lp2 = 0f;
                for (int i = 0; i < n; i++)
                {
                    float t = i / (float)Rate;
                    float noise = (float)(rng.NextDouble() * 2.0 - 1.0);
                    lp += cutoff * (noise - lp);           // passe-bas
                    lp2 += cutoff * 0.25f * (lp - lp2);    // on retire le grave → bande "voix"
                    float band = lp - lp2;
                    float talk = Mathf.Max(0f, Mathf.Sin(2f * Mathf.PI * syllable * t + phase)) *
                                 (0.5f + 0.5f * Mathf.Sin(2f * Mathf.PI * 0.4f * t + phase * 2f));
                    data[i] += band * talk;
                }
            }
            for (int i = 0; i < n; i++)
            {
                float t = i / (float)n;
                float env = Mathf.Clamp01(t / 0.08f) * Mathf.Pow(1f - t, 1.6f);   // monte vite puis s'éteint
                data[i] = Mathf.Clamp(data[i] * 0.9f * env, -1f, 1f);
            }
            var clip = AudioClip.Create("murmur", n, 1, Rate, false);
            clip.SetData(data, 0);
            return clip;
        }

        /// <summary>Souffle spatialisé : on entend de quel côté apparaît une nouvelle carte.</summary>
        public void Appear(Vector3 pos)
        {
            if (Time.unscaledTime - lastWhoosh < 0.04f) return;   // pas de cacophonie en cascade
            lastWhoosh = Time.unscaledTime;
            Play(whooshClip, pos, 0.35f, 1f);
        }

        /// <summary>Bruit filtré dont le timbre monte puis retombe (≈ 0,35 s).</summary>
        static AudioClip Whoosh()
        {
            const float duration = 0.35f;
            int n = Mathf.CeilToInt(duration * Rate);
            var data = new float[n];
            var rng = new System.Random(7);
            float y = 0f;
            for (int i = 0; i < n; i++)
            {
                float t = i / (float)n;
                float cutoff = Mathf.Lerp(0.02f, 0.25f, Mathf.Sin(t * Mathf.PI));     // filtre qui s'ouvre puis se referme
                float noise = (float)(rng.NextDouble() * 2.0 - 1.0);
                y += cutoff * (noise - y);
                float env = Mathf.Sin(t * Mathf.PI);
                data[i] = y * env * 0.9f;
            }
            var clip = AudioClip.Create("whoosh", n, 1, Rate, false);
            clip.SetData(data, 0);
            return clip;
        }

        // ---------------------------------------------------------------- Son

        void Play(AudioClip clip, Vector3 pos, float vol, float spatial = 0.8f)
        {
            if (clip == null) return;
            var go = new GameObject("Sfx_" + clip.name);
            go.transform.position = pos;
            var src = go.AddComponent<AudioSource>();
            src.clip = clip;
            src.volume = vol * volume;
            src.spatialBlend = spatial;       // spatialisé (1 = entièrement en 3D)
            src.minDistance = 0.5f;
            src.maxDistance = 8f;
            src.rolloffMode = AudioRolloffMode.Linear;
            src.pitch = Random.Range(0.97f, 1.03f);
            src.Play();
            Destroy(go, clip.length + 0.1f);
        }

        static AudioClip Tone(string name, float duration, float f0, float f1, float amp, float decay)
        {
            int n = Mathf.CeilToInt(duration * Rate);
            var data = new float[n];
            double ph = 0;
            for (int i = 0; i < n; i++)
            {
                float t = (float)i / n;
                float f = Mathf.Lerp(f0, f1, t);
                ph += 2 * Mathf.PI * f / Rate;
                float env = Mathf.Exp(-t * decay * duration * 10f) * Mathf.Clamp01(i / (Rate * 0.002f));
                data[i] = Mathf.Sin((float)ph) * amp * env;
            }
            var clip = AudioClip.Create(name, n, 1, Rate, false);
            clip.SetData(data, 0);
            return clip;
        }

        /// <summary>Petite mélodie cristalline (notes successives avec harmoniques et queue douce).</summary>
        static AudioClip Chime(string name, float duration, float[] notes)
        {
            int n = Mathf.CeilToInt(duration * Rate);
            var data = new float[n];
            float step = duration / (notes.Length + 1.5f);

            for (int k = 0; k < notes.Length; k++)
            {
                int start = Mathf.FloorToInt(k * step * Rate);
                float f = notes[k];
                for (int i = start; i < n; i++)
                {
                    float t = (i - start) / (float)Rate;
                    float env = Mathf.Exp(-t * 9f) * Mathf.Clamp01(t / 0.003f);
                    float s = Mathf.Sin(2 * Mathf.PI * f * t)
                            + 0.35f * Mathf.Sin(2 * Mathf.PI * f * 2f * t)
                            + 0.12f * Mathf.Sin(2 * Mathf.PI * f * 3.01f * t);
                    data[i] += s * env * 0.16f;
                }
            }
            // fondu de fin
            for (int i = 0; i < n; i++)
                data[i] *= Mathf.Clamp01((n - i) / (Rate * 0.03f));

            var clip = AudioClip.Create(name, n, 1, Rate, false);
            clip.SetData(data, 0);
            return clip;
        }

        // ---------------------------------------------------------------- Haptique

        Coroutine hapticRoutine;

        public void Haptic(float amplitude, float seconds, OVRInput.Controller ctrl = OVRInput.Controller.RTouch)
        {
            if (!OVRManager.isHmdPresent) return;
            if (hapticRoutine != null) StopCoroutine(hapticRoutine);
            hapticRoutine = StartCoroutine(HapticRoutine(amplitude, seconds, ctrl));
        }

        IEnumerator HapticRoutine(float amplitude, float seconds, OVRInput.Controller ctrl)
        {
            OVRInput.SetControllerVibration(0.6f, amplitude, ctrl);
            yield return new WaitForSeconds(seconds);
            OVRInput.SetControllerVibration(0f, 0f, ctrl);
            hapticRoutine = null;
        }

        void OnDisable()
        {
            if (OVRManager.isHmdPresent) OVRInput.SetControllerVibration(0f, 0f, OVRInput.Controller.RTouch);
        }
    }
}
