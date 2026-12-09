using UnityEngine;

namespace MovieGraph
{
    /// <summary>
    /// Atmosphère immersive :
    ///  A1 - ciel du film : grand écran courbe panoramique (170°) qui affiche l'image de fond du film ouvert,
    ///       floutée, assombrie, aux bords fondus ; fondu enchaîné quand on change de film.
    ///  A2 - couleur du film : la couleur dominante de l'image teinte les nébuleuses, la poussière et le halo au sol.
    ///  C1 - sol : sol sombre avec une grille discrète qui s'estompe au loin + halo lumineux sous le graphe.
    ///  A3 - musique d'ambiance douce générée par le code (aucun fichier audio).
    /// </summary>
    public class MovieGraphAtmosphere : MonoBehaviour
    {
        [Header("Ciel du film")]
        public float skyRadius = 22f;
        public float skyArc = 170f;           // degrés
        public float skyHeight = 26f;
        [Range(0f, 1f)] public float skyBrightness = 0.55f;
        [Range(0f, 1f)] public float skyOpacity = 0.85f;

        [Header("Musique d'ambiance")]
        [Range(0f, 1f)] public float musicVolume = 0.14f;

        MovieGraphManager graph;
        MovieGraphEnvironment env;

        // Ciel : deux panneaux pour le fondu enchaîné
        Renderer skyA, skyB;
        float skyFade;                        // 0 = A visible, 1 = B visible
        bool skyUsesB;
        float skyAlpha, skyAlphaTarget;
        Transform skyRoot;

        // Sol
        Transform floor, glow;
        Renderer floorRenderer;
        Renderer glowRenderer;
        Color glowColor = MovieGraphVisuals.Gold;

        // Musique
        AudioSource music;
        float musicTarget;

        float cinema;                         // 0 = normal, 1 = salle de cinéma (tout s'efface)
        float cinemaTarget;

        public static MovieGraphAtmosphere Instance { get; private set; }

        void Awake()
        {
            Instance = this;
            graph = GetComponent<MovieGraphManager>();
        }

        void Start()
        {
            env = FindFirstObjectByType<MovieGraphEnvironment>();
            BuildFloor();      // avant le ciel : le recentrage du ciel replace aussi le sol
            BuildSky();
            BuildMusic();
        }

        // ================================================================== API

        /// <summary>Affiche l'image de fond d'un film dans le ciel (null = ciel étoilé seul).</summary>
        public void ShowBackdrop(Texture2D backdrop)
        {
            if (backdrop == null) { skyAlphaTarget = 0f; env?.SetMood(Color.white, 0f); glowColor = MovieGraphVisuals.Gold; return; }

            var processed = ProcessBackdrop(backdrop, out Color dominant);
            var target = skyUsesB ? skyA : skyB;     // on charge le panneau caché puis on fond vers lui
            target.material.mainTexture = processed;
            skyUsesB = !skyUsesB;
            skyAlphaTarget = 1f;

            env?.SetMood(dominant, 0.9f);
            glowColor = dominant;
        }

        /// <summary>Plus d'image de film (menu, choix du mode).</summary>
        public void ClearBackdrop() => ShowBackdrop(null);

        /// <summary>Mode cinéma : le ciel, le sol et la musique s'effacent pour laisser place à la salle.</summary>
        public void SetCinema(bool on)
        {
            cinemaTarget = on ? 1f : 0f;
            env?.SetDim(on ? 0.04f : 1f);   // salle de cinéma : noir quasi total
        }

        /// <summary>Remet le ciel et le sol autour de l'utilisateur (après un recentrage).</summary>
        public void Recenter()
        {
            var cam = Camera.main;
            if (cam == null || skyRoot == null) return;
            Vector3 fwd = Vector3.ProjectOnPlane(cam.transform.forward, Vector3.up).normalized;
            if (fwd.sqrMagnitude < 0.01f) fwd = Vector3.forward;
            skyRoot.position = new Vector3(cam.transform.position.x, cam.transform.position.y, cam.transform.position.z);
            skyRoot.rotation = Quaternion.LookRotation(fwd, Vector3.up);
            if (floor != null) floor.position = new Vector3(cam.transform.position.x, FloorY(cam), cam.transform.position.z);
        }

        // ================================================================== Ciel

        void BuildSky()
        {
            skyRoot = new GameObject("FilmSky").transform;
            var mesh = CurvedPanel(skyRadius, skyArc * Mathf.Deg2Rad, skyHeight, 48);
            skyA = SkyPanel("SkyA", mesh);
            skyB = SkyPanel("SkyB", mesh);
            Recenter();
        }

        Renderer SkyPanel(string name, Mesh mesh)
        {
            var go = new GameObject(name);
            go.transform.SetParent(skyRoot, false);
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            var r = go.AddComponent<MeshRenderer>();
            r.material = MovieGraphVisuals.NewSpriteMaterial(null);
            r.material.color = new Color(1, 1, 1, 0);
            r.material.renderQueue = 2900;   // derrière tout le reste transparent
            r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            r.receiveShadows = false;
            return r;
        }

        /// <summary>Portion de cylindre vue de l'intérieur, centrée devant l'utilisateur.</summary>
        static Mesh CurvedPanel(float radius, float arc, float height, int segments)
        {
            var verts = new Vector3[(segments + 1) * 2];
            var uv = new Vector2[verts.Length];
            var tris = new int[segments * 6];
            for (int i = 0; i <= segments; i++)
            {
                float t = i / (float)segments;
                float a = Mathf.Lerp(-arc / 2f, arc / 2f, t);
                float x = Mathf.Sin(a) * radius, z = Mathf.Cos(a) * radius;
                verts[i * 2] = new Vector3(x, -height * 0.35f, z);
                verts[i * 2 + 1] = new Vector3(x, height * 0.65f, z);
                uv[i * 2] = new Vector2(t, 0);
                uv[i * 2 + 1] = new Vector2(t, 1);
                if (i < segments)
                {
                    int k = i * 6, v = i * 2;
                    tris[k] = v; tris[k + 1] = v + 1; tris[k + 2] = v + 2;
                    tris[k + 3] = v + 1; tris[k + 4] = v + 3; tris[k + 5] = v + 2;
                }
            }
            var m = new Mesh { name = "FilmSkyPanel", vertices = verts, uv = uv, triangles = tris };
            m.RecalculateBounds();
            return m;
        }

        /// <summary>
        /// Image de fond → texture de ciel : réduite (donc floue une fois étirée), assombrie, bords fondus,
        /// + calcul de la couleur dominante (pondérée par la saturation).
        /// </summary>
        Texture2D ProcessBackdrop(Texture2D src, out Color dominant)
        {
            const int W = 192, H = 108;
            var rt = RenderTexture.GetTemporary(W, H, 0, RenderTextureFormat.ARGB32);
            Graphics.Blit(src, rt);
            var prev = RenderTexture.active;
            RenderTexture.active = rt;
            var small = new Texture2D(W, H, TextureFormat.RGBA32, false);
            small.ReadPixels(new Rect(0, 0, W, H), 0, 0);
            small.Apply();
            RenderTexture.active = prev;
            RenderTexture.ReleaseTemporary(rt);

            var px = small.GetPixels32();
            float sr = 0, sg = 0, sb = 0, sw = 0;
            for (int y = 0; y < H; y++)
            for (int x = 0; x < W; x++)
            {
                int i = y * W + x;
                Color c = px[i];
                Color.RGBToHSV(c, out _, out float s, out float v);
                float w = s * s * v + 0.001f;
                sr += c.r * w; sg += c.g * w; sb += c.b * w; sw += w;

                // Bords fondus (horizontal + vertical) et assombrissement
                float u = x / (float)(W - 1), t = y / (float)(H - 1);
                float edge = Mathf.SmoothStep(0f, 1f, Mathf.Min(u, 1f - u) / 0.18f) *
                             Mathf.SmoothStep(0f, 1f, Mathf.Min(t, 1f - t) / 0.22f);
                Color o = c * skyBrightness;
                o.a = edge * skyOpacity;
                px[i] = o;
            }
            small.SetPixels32(px);
            small.wrapMode = TextureWrapMode.Clamp;
            small.filterMode = FilterMode.Bilinear;
            small.Apply();

            dominant = sw > 0 ? new Color(sr / sw, sg / sw, sb / sw) : Color.white;
            // Couleur un peu plus vive pour l'ambiance
            Color.RGBToHSV(dominant, out float hh, out float ss, out float vv);
            dominant = Color.HSVToRGB(hh, Mathf.Clamp01(ss * 1.2f), Mathf.Clamp(vv, 0.55f, 0.95f));
            return small;
        }

        // ================================================================== Sol

        void BuildFloor()
        {
            var cam = Camera.main;
            floor = new GameObject("Floor").transform;
            var q = GameObject.CreatePrimitive(PrimitiveType.Quad);
            Destroy(q.GetComponent<Collider>());
            q.transform.SetParent(floor, false);
            q.transform.localRotation = Quaternion.Euler(90f, 0f, 0f);
            q.transform.localScale = new Vector3(30f, 30f, 1f);
            var r = q.GetComponent<Renderer>();
            floorRenderer = r;
            r.material = MovieGraphVisuals.NewSpriteMaterial(FloorTexture());
            r.material.renderQueue = 2950;
            r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;

            glowRenderer = MovieGraphVisuals.CreateSpriteQuad("FloorGlow", floor, MovieGraphVisuals.SoftCircle,
                new Color(1f, 0.78f, 0.32f, 0.25f), 3.2f, 0f);
            glow = glowRenderer.transform;
            glow.localRotation = Quaternion.Euler(90f, 0f, 0f);
            glowRenderer.material.renderQueue = 2960;

            if (cam != null) floor.position = new Vector3(cam.transform.position.x, FloorY(cam), cam.transform.position.z);
        }

        /// <summary>Sol sombre + grille fine qui s'estompe vers les bords (transparent au loin).</summary>
        static Texture2D FloorTexture()
        {
            const int S = 512;
            var tex = new Texture2D(S, S, TextureFormat.RGBA32, true) { wrapMode = TextureWrapMode.Clamp };
            var px = new Color32[S * S];
            for (int y = 0; y < S; y++)
            for (int x = 0; x < S; x++)
            {
                float u = x / (float)S, v = y / (float)S;
                float d = Vector2.Distance(new Vector2(u, v), new Vector2(0.5f, 0.5f)) / 0.5f;   // 0 centre → 1 bord
                float fade = Mathf.Clamp01(1f - d);
                fade = fade * fade;
                // grille : une ligne tous les ~1 m (30 m / 30 cases)
                float gx = Mathf.Abs(Mathf.Repeat(u * 30f, 1f) - 0.5f), gy = Mathf.Abs(Mathf.Repeat(v * 30f, 1f) - 0.5f);
                float line = Mathf.Max(Mathf.SmoothStep(0.47f, 0.5f, gx), Mathf.SmoothStep(0.47f, 0.5f, gy));
                Color c = Color.Lerp(new Color(0.03f, 0.035f, 0.07f), new Color(0.55f, 0.45f, 0.25f), line * 0.35f);
                c.a = fade * (0.85f + 0.15f * line);
                px[y * S + x] = c;
            }
            tex.SetPixels32(px);
            tex.Apply(true);
            return tex;
        }

        public static float FloorY(Camera cam)
        {
            // Origine "au sol" (Quest) : le sol est à la hauteur de l'espace de suivi ; sinon ~1,5 m sous les yeux
            var space = cam.transform.parent;
            if (space != null && cam.transform.localPosition.y > 0.5f) return space.position.y;
            return cam.transform.position.y - 1.5f;
        }

        // ================================================================== Musique (générée)

        void BuildMusic()
        {
            music = gameObject.AddComponent<AudioSource>();
            music.loop = true;
            music.spatialBlend = 0f;
            music.volume = 0f;
            music.playOnAwake = false;
            musicTarget = musicVolume;
            StartCoroutine(BuildMusicAsync());
        }

        /// <summary>Calcule la musique sur un autre thread (pas de saccade au lancement), puis la joue.</summary>
        System.Collections.IEnumerator BuildMusicAsync()
        {
            float[] data = null;
            var task = System.Threading.Tasks.Task.Run(() => data = AmbientPadSamples());
            while (!task.IsCompleted) yield return null;
            if (data == null || this == null) yield break;
            var clip = AudioClip.Create("AmbientPad", data.Length, 1, PadRate, false);
            clip.SetData(data, 0);
            music.clip = clip;
            music.Play();
        }

        const int PadRate = 22050;

        /// <summary>
        /// Nappe d'ambiance : deux accords lents (Do maj9 → La min9) en boucle parfaite de 24 s,
        /// voix légèrement désaccordées + trémolo lent → son doux, "spatial".
        /// </summary>
        static float[] AmbientPadSamples()
        {
            const int rate = PadRate;
            const float len = 24f;
            int n = (int)(rate * len);
            var data = new float[n];
            float[][] chords =
            {
                new[] { 130.81f, 164.81f, 196.00f, 246.94f, 293.66f },   // Do maj9
                new[] { 110.00f, 130.81f, 164.81f, 196.00f, 246.94f },   // La min9
            };
            for (int c = 0; c < chords.Length; c++)
            {
                float start = c * len / 2f;
                foreach (float f in chords[c])
                    for (int d = -1; d <= 1; d++)
                    {
                        float freq = f * (1f + d * 0.0025f);
                        for (int i = 0; i < n; i++)
                        {
                            float t = i / (float)rate;
                            // enveloppe : chaque accord dure 12 s avec 4 s de fondu de chaque côté (boucle sans coupure)
                            float local = Mathf.Repeat(t - start + len, len);
                            float env = local < 16f ? Mathf.Sin(Mathf.PI * Mathf.Clamp01(local / 16f)) : 0f;
                            if (env <= 0f) continue;
                            float trem = 0.8f + 0.2f * Mathf.Sin(2f * Mathf.PI * (0.11f + 0.03f * d) * t);
                            data[i] += Mathf.Sin(2f * Mathf.PI * freq * t) * env * trem * 0.028f;
                        }
                    }
            }
            return data;
        }

        // ================================================================== Animation

        void Update()
        {
            float dt = Time.unscaledDeltaTime;
            float k = 1f - Mathf.Exp(-dt * 1.2f);
            cinema = Mathf.MoveTowards(cinema, cinemaTarget, dt * 1.5f);

            // Ciel : fondu d'apparition + fondu enchaîné entre les deux panneaux
            skyAlpha = Mathf.Lerp(skyAlpha, skyAlphaTarget, k);
            skyFade = Mathf.MoveTowards(skyFade, skyUsesB ? 1f : 0f, dt / 1.5f);
            float visible = skyAlpha * (1f - cinema);
            if (skyA != null)
            {
                skyA.material.color = new Color(1, 1, 1, visible * (1f - skyFade));
                skyB.material.color = new Color(1, 1, 1, visible * skyFade);
                skyA.enabled = skyA.material.color.a > 0.005f;
                skyB.enabled = skyB.material.color.a > 0.005f;
            }

            // Halo au sol sous le graphe, teinté par le film
            if (glow != null && floor != null && graph != null)
            {
                Vector3 g = graph.transform.position;
                glow.position = new Vector3(g.x, floor.position.y + 0.01f, g.z);
                Color c = glowColor;
                c.a = 0.10f * (1f - cinema);          // halo discret, éteint pendant la bande-annonce
                glowRenderer.material.color = Color.Lerp(glowRenderer.material.color, c, k);
            }

            // Sol : très sombre pendant la bande-annonce
            if (floorRenderer != null) floorRenderer.material.color = new Color(1f, 1f, 1f, Mathf.Lerp(1f, 0.3f, cinema));

            // Musique : coupée pendant la bande-annonce
            if (music != null)
                music.volume = Mathf.MoveTowards(music.volume, musicTarget * (1f - cinema), dt * 0.08f);
        }
    }
}
