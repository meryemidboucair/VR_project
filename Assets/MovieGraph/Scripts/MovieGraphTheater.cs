using UnityEngine;

namespace MovieGraph
{
    /// <summary>
    /// Salle de cinéma autour de l'écran de bande-annonce :
    ///  - rideaux de velours rouge qui s'ouvrent (et se referment à la fin),
    ///  - rangées de fauteuils en silhouette devant l'utilisateur.
    /// Tout est construit par le code (aucun modèle 3D importé).
    /// </summary>
    public class MovieGraphTheater : MonoBehaviour
    {
        const float ScreenW = 1.6f, ScreenH = 0.9f;

        Transform curtainL, curtainR;
        Renderer curtainLR, curtainRR, valanceR;
        Material seatMat;
        float imax;                 // 0 = salle classique, 1 = écran IMAX : les rideaux s'écartent et s'effacent
        Color ambient = Color.black;  // couleur de la vidéo qui éclaire la salle
        Transform seats;
        float open;            // 0 = rideaux fermés, 1 = ouverts
        float openTarget = 1f;
        bool closing;

        static Texture2D velvet;

        /// <param name="screenPos">centre de l'écran</param>
        /// <param name="screenRot">orientation de l'écran (avant = de l'utilisateur vers l'écran)</param>
        /// <param name="eye">position des yeux de l'utilisateur</param>
        /// <param name="floorY">hauteur du sol</param>
        public static MovieGraphTheater Create(Vector3 screenPos, Quaternion screenRot, Vector3 eye, float floorY)
        {
            var go = new GameObject("Theater");
            go.transform.SetPositionAndRotation(screenPos, screenRot);
            var t = go.AddComponent<MovieGraphTheater>();
            t.Build(eye, floorY);
            return t;
        }

        void Build(Vector3 eye, float floorY)
        {
            // ---- Rideaux (côté utilisateur = z local négatif)
            curtainL = Curtain("CurtainL");
            curtainR = Curtain("CurtainR");
            var valance = MovieGraphVisuals.CreateSpriteQuad("Valance", transform, Valance(), Color.white, 1f, -0.07f);
            valanceR = valance;
            curtainLR = curtainL.GetComponent<Renderer>();
            curtainRR = curtainR.GetComponent<Renderer>();
            valance.transform.localPosition = new Vector3(0f, ScreenH / 2f + 0.12f, -0.07f);
            valance.transform.localScale = new Vector3(ScreenW + 1.6f, 0.42f, 1f);
            PlaceCurtains(0f);

            // (Pas de faisceau de projecteur : il gênait la vision. La salle reste dans le noir.)
            Vector3 fwd = transform.forward;

            // ---- Fauteuils en silhouette (deux rangées devant l'utilisateur)
            seats = new GameObject("Seats").transform;
            seats.SetParent(transform, false);
            seats.position = new Vector3(transform.position.x, floorY, transform.position.z);   // grandit depuis le sol
            seatMat = MovieGraphVisuals.NewUnlitMaterial(new Color(0.07f, 0.02f, 0.03f));
            Vector3 flatFwd = Vector3.ProjectOnPlane(fwd, Vector3.up).normalized;
            Vector3 right = Vector3.Cross(Vector3.up, flatFwd);
            // Rangée 0 : ta rangée (fauteuils à gauche et à droite, pas devant toi) ; rangée 1 : devant, loin et basse
            for (int row = 0; row < 2; row++)
            {
                float dist = row == 0 ? 0.05f : 1.3f;
                for (int i = -3; i <= 3; i++)
                {
                    if (row == 0 && i == 0) continue;            // ta place
                    Vector3 basePos = new Vector3(eye.x, floorY, eye.z) + flatFwd * dist + right * (i * 0.56f);
                    Seat(basePos, Quaternion.LookRotation(flatFwd), seatMat, row);
                }
            }
            seats.localScale = new Vector3(1f, 0f, 1f);   // les fauteuils "sortent" du sol
        }

        // ================================================================== Rideaux

        Transform Curtain(string name)
        {
            var r = MovieGraphVisuals.CreateSpriteQuad(name, transform, Velvet(), Color.white, 1f, -0.06f);
            r.transform.localScale = new Vector3(ScreenW / 2f + 0.25f, ScreenH + 0.55f, 1f);
            return r.transform;
        }

        void PlaceCurtains(float o)
        {
            float w = ScreenW / 2f + 0.25f;
            float closedX = w / 2f - 0.02f;                 // les deux moitiés couvrent l'écran
            float openX = ScreenW / 2f + w / 2f + 0.05f;    // écartées de chaque côté
            float x = Mathf.Lerp(closedX, openX, o) + imax * 2.2f;   // en IMAX, les rideaux s'écartent au-delà de l'écran
            float y = -0.1f;
            curtainL.localPosition = new Vector3(-x, y, -0.06f);
            curtainR.localPosition = new Vector3(x, y, -0.06f);
            // le tissu se plisse un peu en s'ouvrant
            curtainL.localScale = new Vector3((ScreenW / 2f + 0.25f) * Mathf.Lerp(1f, 0.75f, o), ScreenH + 0.55f, 1f);
            curtainR.localScale = curtainL.localScale;
        }

        static readonly Color VelvetDark = new Color(0.16f, 0.005f, 0.02f);
        static readonly Color VelvetBase = new Color(0.46f, 0.02f, 0.05f);
        static readonly Color VelvetSheen = new Color(0.95f, 0.30f, 0.32f);
        static readonly Color GoldDark = new Color(0.45f, 0.30f, 0.08f);
        static readonly Color GoldLight = new Color(1.0f, 0.85f, 0.45f);

        /// <summary>Profil des plis : irréguliers (plusieurs ondes superposées), 0 = creux, 1 = crête.</summary>
        static float FoldProfile(float u)
        {
            float f = 0.55f * Mathf.Sin(2f * Mathf.PI * (6.5f * u + 0.12f * Mathf.Sin(2f * Mathf.PI * 1.7f * u)))
                    + 0.28f * Mathf.Sin(2f * Mathf.PI * 12.3f * u + 1.3f)
                    + 0.17f * Mathf.Sin(2f * Mathf.PI * 2.9f * u + 0.4f);
            return Mathf.Clamp01(f * 0.5f + 0.5f);
        }

        /// <summary>Couleur du velours selon le pli (creux sombres, reflet satiné sur les crêtes).</summary>
        static Color VelvetColor(float fold, float light, float grain)
        {
            float body = Mathf.Pow(fold, 0.9f);
            Color c = Color.Lerp(VelvetDark, VelvetBase, body);
            float sheen = Mathf.Pow(fold, 9f) * 0.55f;             // reflet doux typique du velours
            c = Color.Lerp(c, VelvetSheen, sheen);
            c *= light * (0.94f + 0.06f * grain);
            c.a = 1f;
            return c;
        }

        static float Hash(int x, int y)
        {
            unchecked
            {
                int h = x * 374761393 + y * 668265263;
                h = (h ^ (h >> 13)) * 1274126177;
                return ((h ^ (h >> 16)) & 0xffff) / 65535f;
            }
        }

        /// <summary>Velours rouge : plis irréguliers, reflets satinés, éclairage de scène venant du bas, galon doré en bas.</summary>
        static Texture2D Velvet()
        {
            if (velvet != null) return velvet;
            const int W = 256, H = 512;
            velvet = new Texture2D(W, H, TextureFormat.RGBA32, true)
                { wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Trilinear, anisoLevel = 4 };
            var px = new Color32[W * H];
            for (int y = 0; y < H; y++)
            for (int x = 0; x < W; x++)
            {
                float u = x / (float)W, v = y / (float)H;          // v = 0 en bas
                float fold = FoldProfile(u);
                // grain du tissu : fines stries verticales + un peu de bruit
                float grain = 0.6f * Hash(x, 0) + 0.4f * Hash(x, y);
                // lumière de scène venant du bas, le haut se perd dans le noir
                float light = Mathf.Lerp(1.15f, 0.45f, Mathf.SmoothStep(0f, 1f, v));
                Color c = VelvetColor(fold, light, grain);

                // Galon doré en bas du rideau
                if (v < 0.045f)
                {
                    float band = Mathf.Abs(Mathf.Sin(u * Mathf.PI * 90f));   // fines torsades
                    c = Color.Lerp(GoldDark, GoldLight, 0.35f + 0.65f * band * fold);
                }
                else if (v < 0.055f) c *= 0.5f;                       // ombre au-dessus du galon
                px[y * W + x] = c;
            }
            velvet.SetPixels32(px);
            velvet.Apply(true);
            return velvet;
        }

        static Texture2D valanceTex;

        /// <summary>Lambrequin (haut de scène) : drapés en festons avec frange dorée ; transparent sous les festons.</summary>
        static Texture2D Valance()
        {
            if (valanceTex != null) return valanceTex;
            const int W = 512, H = 128, Swags = 5;
            valanceTex = new Texture2D(W, H, TextureFormat.RGBA32, true)
                { wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Trilinear, anisoLevel = 4 };
            var px = new Color32[W * H];
            for (int y = 0; y < H; y++)
            for (int x = 0; x < W; x++)
            {
                float u = x / (float)W, v = y / (float)H;
                float local = u * Swags - Mathf.Floor(u * Swags);           // position dans le feston (0..1)
                float edge = 0.18f + 0.42f * (1f - Mathf.Sin(local * Mathf.PI));   // bas du feston (courbe)
                Color c;
                if (v < edge - 0.06f) c = new Color(0, 0, 0, 0);           // vide sous le feston
                else if (v < edge)
                {
                    // frange dorée qui suit la courbe, avec pampilles
                    float tassel = Mathf.Abs(Mathf.Sin(u * Mathf.PI * 160f));
                    c = Color.Lerp(GoldDark, GoldLight, tassel);
                    c.a = 0.6f + 0.4f * tassel;
                }
                else
                {
                    // drapé : plis horizontaux qui épousent la courbe du feston
                    float t = (v - edge) / (1f - edge);
                    float fold = Mathf.Clamp01(0.5f + 0.5f * Mathf.Sin(t * Mathf.PI * 5f + local * 2f));
                    float light = Mathf.Lerp(1.0f, 0.5f, t);
                    c = VelvetColor(fold, light, Hash(x, y));
                }
                px[y * W + x] = c;
            }
            valanceTex.SetPixels32(px);
            valanceTex.Apply(true);
            return valanceTex;
        }

        // ================================================================== Fauteuils

        void Seat(Vector3 basePos, Quaternion rot, Material mat, int row)
        {
            var seat = new GameObject("Seat").transform;
            seat.SetParent(seats, true);
            seat.SetPositionAndRotation(basePos, rot);

            Box(seat, new Vector3(0f, 0.36f, 0f), new Vector3(0.46f, 0.1f, 0.42f), mat);           // assise
            // Dossier (côté utilisateur : on voit le dos des fauteuils, tournés vers l'écran) ;
            // rangée de devant : dossier bas pour ne pas cacher l'écran
            if (row == 1) Box(seat, new Vector3(0f, 0.5f, -0.2f), new Vector3(0.48f, 0.34f, 0.08f), mat);
            else Box(seat, new Vector3(0f, 0.62f, -0.2f), new Vector3(0.48f, 0.6f, 0.08f), mat);
            Box(seat, new Vector3(-0.26f, 0.45f, 0f), new Vector3(0.05f, 0.22f, 0.4f), mat);        // accoudoirs
            Box(seat, new Vector3(0.26f, 0.45f, 0f), new Vector3(0.05f, 0.22f, 0.4f), mat);
        }

        static void Box(Transform parent, Vector3 localPos, Vector3 size, Material mat)
        {
            var b = GameObject.CreatePrimitive(PrimitiveType.Cube);
            Object.Destroy(b.GetComponent<Collider>());
            b.transform.SetParent(parent, false);
            b.transform.localPosition = localPos;
            b.transform.localScale = size;
            var r = b.GetComponent<Renderer>();
            r.sharedMaterial = mat;
            r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        }

        // ================================================================== Animation

        /// <summary>Écran IMAX (0..1) : rideaux et lambrequin s'écartent et s'effacent.</summary>
        public void SetImax(float t) => imax = Mathf.Clamp01(t);

        /// <summary>Couleur de la vidéo (ambilight) qui éclaire faiblement rideaux et fauteuils.</summary>
        public void SetAmbient(Color c) => ambient = c;

        /// <summary>Referme les rideaux puis supprime la salle.</summary>
        public void Close()
        {
            closing = true;
            openTarget = 0f;
        }

        void Update()
        {
            float dt = Time.unscaledDeltaTime;
            // Ouverture lente (≈ 1,8 s), fermeture plus rapide
            open = Mathf.MoveTowards(open, openTarget, dt / (closing ? 0.7f : 1.8f));
            float eased = Mathf.SmoothStep(0f, 1f, open);
            PlaceCurtains(eased);

            // Rideaux : s'effacent en IMAX, et prennent un peu la couleur de la vidéo
            float vis = 1f - Mathf.SmoothStep(0f, 1f, imax);
            Color tint = Color.Lerp(Color.white, Color.white * 0.6f + ambient * 0.9f, 0.5f);
            tint.a = vis;
            if (curtainLR != null) { curtainLR.material.color = tint; curtainLR.enabled = vis > 0.01f; }
            if (curtainRR != null) { curtainRR.material.color = tint; curtainRR.enabled = vis > 0.01f; }
            if (valanceR != null) { var vt = tint; valanceR.material.color = vt; valanceR.enabled = vis > 0.01f; }
            // Fauteuils : silhouettes légèrement éclairées par l'écran
            if (seatMat != null) MovieGraphVisuals.SetColor(seatMat, new Color(0.07f, 0.02f, 0.03f) + ambient * 0.12f);

            // Les fauteuils sortent du sol, puis s'enfoncent à moitié quand l'écran passe en IMAX (bas de l'écran dégagé)
            float rise = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(open * 1.5f));
            seats.localScale = new Vector3(1f, rise * Mathf.Lerp(1f, 0.5f, Mathf.SmoothStep(0f, 1f, imax)), 1f);

            if (closing && open <= 0f) Destroy(gameObject);
        }
    }
}
