using UnityEngine;

namespace MovieGraph
{
    /// <summary>
    /// Ambiance "constellation" : fond noir profond, champ d'étoiles lointain,
    /// nébuleuses très douces et poussière dorée qui flotte autour du graphe.
    /// Remplace le skybox au lancement (la scène n'est pas modifiée).
    /// </summary>
    public class MovieGraphEnvironment : MonoBehaviour
    {
        public Color backgroundColor = new Color(0.008f, 0.008f, 0.02f);

        [Header("Étoiles lointaines")]
        public int starCount = 1800;
        public float starRadius = 40f;

        [Header("Nébuleuses")]
        public int nebulaCount = 10;
        public Color nebulaA = new Color(0.35f, 0.2f, 0.6f, 0.06f);
        public Color nebulaB = new Color(0.1f, 0.35f, 0.55f, 0.05f);

        [Header("Poussière dorée autour du graphe")]
        public int dustCount = 350;
        public float dustRadius = 3f;

        void Start()
        {
            ApplyBackground();

            CreateStars();
            CreateNebulae();
            CreateDust();
        }

        void ApplyBackground()
        {
            RenderSettings.skybox = null;
            RenderSettings.ambientMode = UnityEngine.Rendering.AmbientMode.Flat;
            RenderSettings.ambientLight = new Color(0.05f, 0.05f, 0.08f);
            RenderSettings.fog = false;

            foreach (var cam in Camera.allCameras)
            {
                cam.clearFlags = CameraClearFlags.SolidColor;
                cam.backgroundColor = backgroundColor;
            }
        }

        // ================================================================== Ambiance (couleur du film, mode cinéma)

        ParticleSystem stars, nebulae, dust;
        Color moodTarget = Color.white, mood = Color.white;
        float moodAmount, moodAmountTarget;      // 0 = couleurs d'origine, 1 = couleur du film
        float dimTarget = 1f, dim = 1f;          // 1 = normal, ~0.25 = salle de cinéma
        ParticleSystem.Particle[] nebulaBuf;

        /// <summary>Teinte l'ambiance (nébuleuses, poussière) avec la couleur dominante du film ouvert.</summary>
        public void SetMood(Color c, float amount)
        {
            moodTarget = c;
            moodAmountTarget = Mathf.Clamp01(amount);
        }

        /// <summary>Assombrit le ciel (étoiles, nébuleuses) pendant la bande-annonce.</summary>
        public void SetDim(float brightness) => dimTarget = Mathf.Clamp01(brightness);

        void UpdateMood()
        {
            float k = 1f - Mathf.Exp(-Time.unscaledDeltaTime * 1.5f);   // transition lente (~2 s)
            mood = Color.Lerp(mood, moodTarget, k);
            moodAmount = Mathf.Lerp(moodAmount, moodAmountTarget, k);
            dim = Mathf.Lerp(dim, dimTarget, k * 2f);

            // Nébuleuses : on remplace leur couleur par celle du film (gardent leur transparence)
            if (nebulae != null)
            {
                if (nebulaBuf == null || nebulaBuf.Length < nebulaCount) nebulaBuf = new ParticleSystem.Particle[nebulaCount];
                int n = nebulae.GetParticles(nebulaBuf);
                for (int i = 0; i < n; i++)
                {
                    Color baseC = (i % 2 == 0) ? nebulaA : nebulaB;
                    Color filmC = Color.Lerp(mood, mood * 0.6f, (i % 3) / 2f);
                    Color c = Color.Lerp(baseC, new Color(filmC.r, filmC.g, filmC.b, baseC.a * 1.6f), moodAmount);
                    c.a *= dim;
                    nebulaBuf[i].startColor = c;
                }
                nebulae.SetParticles(nebulaBuf, n);
            }

            // Poussière : teintée par le film ; étoiles : atténuées en mode cinéma
            if (dust != null)
            {
                var r = dust.GetComponent<ParticleSystemRenderer>();
                Color tint = Color.Lerp(Color.white, Color.Lerp(Color.white, mood, 0.85f) * 1.3f, moodAmount);
                tint.a = dim;
                r.material.color = tint;
            }
            if (stars != null)
                stars.GetComponent<ParticleSystemRenderer>().material.color = new Color(1f, 1f, 1f, Mathf.Lerp(0.03f, 1f, dim));
        }

        void LateUpdate()
        {
            UpdateMood();
            // Les caméras du rig peuvent être (ré)activées après Start
            var cam = Camera.main;
            if (cam != null && cam.clearFlags != CameraClearFlags.SolidColor)
            {
                cam.clearFlags = CameraClearFlags.SolidColor;
                cam.backgroundColor = backgroundColor;
            }
        }

        ParticleSystem NewSystem(string name, Transform parent, int max, bool worldSpace)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            var ps = go.AddComponent<ParticleSystem>();
            ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);

            var main = ps.main;
            main.maxParticles = max;
            main.playOnAwake = false;
            main.simulationSpace = worldSpace ? ParticleSystemSimulationSpace.World : ParticleSystemSimulationSpace.Local;
            main.scalingMode = ParticleSystemScalingMode.Hierarchy;

            var r = go.GetComponent<ParticleSystemRenderer>();
            r.material = MovieGraphVisuals.NewSpriteMaterial(MovieGraphVisuals.SoftCircle);
            r.renderMode = ParticleSystemRenderMode.Billboard;
            r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            r.receiveShadows = false;
            return ps;
        }

        void CreateStars()
        {
            var ps = NewSystem("Stars", transform, starCount, false);
            stars = ps;
            var main = ps.main;
            main.startLifetime = Mathf.Infinity;
            main.startSpeed = 0f;
            main.startSize = new ParticleSystem.MinMaxCurve(0.06f, 0.28f);
            main.startColor = new ParticleSystem.MinMaxGradient(
                new Color(0.75f, 0.85f, 1f, 0.9f), new Color(1f, 0.9f, 0.75f, 1f));

            var emission = ps.emission;
            emission.enabled = false;

            var shape = ps.shape;
            shape.shapeType = ParticleSystemShapeType.Sphere;
            shape.radius = starRadius;
            shape.radiusThickness = 0.15f;

            ps.Play();
            ps.Emit(starCount);
        }

        void CreateNebulae()
        {
            var ps = NewSystem("Nebulae", transform, nebulaCount, false);
            nebulae = ps;
            var main = ps.main;
            main.startLifetime = Mathf.Infinity;
            main.startSpeed = 0f;
            main.startSize = new ParticleSystem.MinMaxCurve(14f, 26f);
            main.startColor = new ParticleSystem.MinMaxGradient(nebulaA, nebulaB);
            main.startRotation = new ParticleSystem.MinMaxCurve(0f, Mathf.PI * 2f);

            var emission = ps.emission;
            emission.enabled = false;

            var shape = ps.shape;
            shape.shapeType = ParticleSystemShapeType.Sphere;
            shape.radius = starRadius * 0.75f;
            shape.radiusThickness = 0.1f;

            ps.GetComponent<ParticleSystemRenderer>().sortingOrder = -10;
            ps.Play();
            ps.Emit(nebulaCount);
        }

        void CreateDust()
        {
            var graph = FindFirstObjectByType<MovieGraphManager>();
            Transform anchor = graph != null ? graph.transform : transform;

            var ps = NewSystem("GoldenDust", anchor, dustCount, true);
            dust = ps;
            var main = ps.main;
            main.playOnAwake = true;
            main.loop = true;
            main.startLifetime = new ParticleSystem.MinMaxCurve(12f, 22f);
            main.startSpeed = new ParticleSystem.MinMaxCurve(0.005f, 0.03f);
            main.startSize = new ParticleSystem.MinMaxCurve(0.004f, 0.016f);
            main.startColor = new ParticleSystem.MinMaxGradient(
                new Color(1f, 0.85f, 0.5f, 0.8f), new Color(0.7f, 0.8f, 1f, 0.6f));
            main.prewarm = true;

            var emission = ps.emission;
            emission.rateOverTime = dustCount / 17f;

            var shape = ps.shape;
            shape.shapeType = ParticleSystemShapeType.Sphere;
            shape.radius = dustRadius;

            // Apparition / disparition en douceur
            var col = ps.colorOverLifetime;
            col.enabled = true;
            var g = new Gradient();
            g.SetKeys(
                new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(Color.white, 1f) },
                new[] { new GradientAlphaKey(0f, 0f), new GradientAlphaKey(1f, 0.2f),
                        new GradientAlphaKey(1f, 0.8f), new GradientAlphaKey(0f, 1f) });
            col.color = g;

            // Dérive organique
            var noise = ps.noise;
            noise.enabled = true;
            noise.strength = 0.04f;
            noise.frequency = 0.25f;
            noise.scrollSpeed = 0.05f;

            ps.Play();
        }
    }
}
