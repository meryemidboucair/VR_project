using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using TMPro;
using UnityEngine;
using Random = UnityEngine.Random;

namespace MovieGraph
{
    /// <summary>
    /// Graphe Films ↔ Acteurs alimenté par TMDB, ambiance "constellation".
    ///
    ///  Menu de départ : carrousel des films et personnalités tendance → on choisit par où commencer.
    ///  Gâchette        : ouvrir / replier une carte (badge "+N" = ce qu'il y a derrière, grisé = fin du chemin)
    ///  A               : revenir en arrière (annule la dernière ouverture)
    ///  B               : tout fermer  (B encore : retour au menu)
    ///  Joystick droit  : tourner (gauche/droite) et zoomer (haut/bas)
    ///  Y               : recentrer devant soi
    ///  Grip            : attraper une carte
    ///
    ///  Éditeur : clic gauche / clic droit maintenu / Z / Retour arrière / flèches + molette / R
    /// </summary>
    public class MovieGraphManager : MonoBehaviour
    {
        [Header("TMDB")]
        [Header("Source des données")]
        [Tooltip("Coché : version LOCALE, hors-ligne (250 plus grands films, Assets/StreamingAssets/LocalData). " +
                 "Décoché : version EN LIGNE (TMDB, tendances, bandes-annonces YouTube).")]
        public bool localMode = true;

        [Header("TMDB (mode en ligne)")]
        [Tooltip("Clé API v3 ou Read Access Token v4 (themoviedb.org > Paramètres > API)")]
        public string tmdbApiKey = "";
        public string language = "fr-FR";

        [Header("Départ")]
        [Tooltip("Affiche le carrousel des tendances au lancement (sinon démarre directement sur Start Query)")]
        public bool showStartMenu = true;
        [Range(2, 10)] public int menuMovies = 7;
        [Range(2, 10)] public int menuPeople = 7;
        public string startQuery = "Inception";
        public bool startIsPerson = false;
        public bool buildOnStart = true;
        [Tooltip("Au lancement, propose de choisir entre la démo hors-ligne et le mode réel (connecté)")]
        public bool askModeAtStart = true;
        [Tooltip("Place le graphe devant la caméra au lancement (casque ou éditeur)")]
        public bool placeInFrontOfCamera = true;
        public float distanceFromCamera = 1.3f;

        [Header("Expansion")]
        [Range(2, 20)] public int maxNeighbors = 8;
        [Tooltip("Ignore les films trop confidentiels (nombre de votes TMDB minimum)")]
        public int minVoteCount = 200;
        public int maxNodes = 150;
        [Tooltip("Délai minimum entre deux clics (évite les double-clics involontaires)")]
        public float clickCooldown = 0.4f;

        [Header("Navigation (joystick droit)")]
        public float rotateSpeed = 70f;
        public float zoomSpeed = 1.2f;
        public float minZoom = 0.35f;
        public float maxZoom = 3f;

        [Header("Apparence (mètres)")]
        public float nodeSize = 0.12f;
        public string imageSize = "w185";

        [Header("Layout")]
        public float springLength = 0.6f;
        public float springStrength = 3f;
        public float repulsion = 0.05f;
        public float centerPull = 0.3f;
        [Range(0.5f, 0.99f)] public float damping = 0.85f;
        public float maxSpeed = 1.5f;
        [Tooltip("Aplatissement vertical : garde le graphe en bande horizontale à hauteur des yeux")]
        public float verticalFlatten = 2.5f;
        [Tooltip("Aplatissement en profondeur : garde le graphe face à l'utilisateur plutôt qu'en boule")]
        public float depthFlatten = 0.8f;

        // ---- Événements (utilisés par le tutoriel)
        public event Action MenuShown;
        public event Action<MovieGraphNode> Started;
        public event Action<MovieGraphNode> Expanded;
        public event Action<float> Navigated;
        public event Action WentBack;
        public event Action ClosedAll;

        public MovieGraphNode Root => root;
        public IReadOnlyCollection<MovieGraphNode> Nodes => nodes.Values;

        IMovieSource client;   // TMDB en ligne ou données locales
        readonly Dictionary<string, MovieGraphNode> nodes = new Dictionary<string, MovieGraphNode>();
        readonly List<MovieGraphEdge> edges = new List<MovieGraphEdge>();
        readonly List<MovieGraphNode> history = new List<MovieGraphNode>();
        readonly List<MovieGraphNode> menuNodes = new List<MovieGraphNode>();

        Transform content;
        MovieGraphNode root;
        TextMeshPro infoPanel;
        TextMeshPro menuTitle;
        MovieGraphNode hovered;
        float lastClickTime = -10f;
        float zoom = 1f;
        bool menuActive;
        int generation;        // incrémenté à chaque "tout fermer" : annule les ouvertures en cours
        MovieGraphTrailer trailer;

        MovieGraphFeedback Fx => MovieGraphFeedback.Instance;

        void OnDestroy() => MovieGraphVisuals.RemoveFontFallbacks();

        const string KeyFileName = "tmdb_key.txt";

        static string ReadKeyFile()
        {
            try
            {
                string path = System.IO.Path.Combine(Application.streamingAssetsPath, KeyFileName);
                return System.IO.File.Exists(path) ? System.IO.File.ReadAllText(path).Trim() : null;
            }
            catch (Exception e)
            {
                Debug.LogWarning($"[MovieGraph] Lecture de {KeyFileName} impossible : {e.Message}");
                return null;
            }
        }

        void Awake()
        {
            MovieGraphVisuals.EnsureFontFallbacks();
            if (GetComponent<MovieGraphFeedback>() == null) gameObject.AddComponent<MovieGraphFeedback>();
            if (GetComponent<MovieGraphAtmosphere>() == null) gameObject.AddComponent<MovieGraphAtmosphere>();
            if (FindFirstObjectByType<MovieGraphEnvironment>() == null)
                new GameObject("MovieGraphEnvironment").AddComponent<MovieGraphEnvironment>();
        }

        void Start()
        {
            if (!buildOnStart) return;
            if (askModeAtStart) ShowModeSelect(null);
            else Build();
        }

        // ================================================================== Choix du mode (démo hors-ligne / réel)

        MovieGraphModeSelect modeSelect;
        bool modeSelectActive;

        /// <summary>Affiche l'écran de choix du mode (avec un message éventuel, ex : erreur de connexion).</summary>
        public void ShowModeSelect(string info)
        {
            Clear();
            StartCoroutine(ModeSelectRoutine(info));
        }

        IEnumerator ModeSelectRoutine(string info)
        {
            float t0 = Time.time;
            while (OVRManager.isHmdPresent && !HeadTracked() && Time.time - t0 < 10f) yield return null;
            yield return null;
            Recenter();
            modeSelect = MovieGraphModeSelect.Create(transform, info, OnModeChosen);
            modeSelectActive = true;
            Debug.Log("[MovieGraph] Écran de choix du mode" + (string.IsNullOrEmpty(info) ? "" : $" ({info})"));
        }

        void OnModeChosen(bool demo)
        {
            if (modeSelect != null) Destroy(modeSelect.gameObject);
            modeSelect = null;
            modeSelectActive = false;
            localMode = demo;
            Debug.Log($"[MovieGraph] Mode choisi : {(demo ? "DÉMO HORS-LIGNE" : "RÉEL (connecté)")}");
            Build();
        }

        [ContextMenu("Construire / Recommencer")]
        public void Build()
        {
            if (!localMode)
            {
                // Mode en ligne : la clé n'est pas versionnée, elle est lue dans Assets/StreamingAssets/tmdb_key.txt
                if (string.IsNullOrWhiteSpace(tmdbApiKey)) tmdbApiKey = ReadKeyFile();
                if (string.IsNullOrWhiteSpace(tmdbApiKey))
                {
                    Debug.LogError("[MovieGraph] Clé TMDB introuvable : crée le fichier Assets/StreamingAssets/" + KeyFileName +
                                   " contenant ta clé (ou renseigne MovieGraphManager > Tmdb Api Key), ou coche Local Mode.");
                    if (askModeAtStart) ShowModeSelect("Clé TMDB manquante");
                    return;
                }
            }

            Clear();
            client = localMode ? new LocalMovieSource() : (IMovieSource)new TmdbClient(tmdbApiKey, language);
            Debug.Log($"[MovieGraph] Source des données : {(localMode ? "LOCALE (250 films, hors-ligne)" : "EN LIGNE (TMDB)")}");

            content = new GameObject("GraphContent").transform;
            content.SetParent(transform, false);
            CreateInfoPanel();

            StartCoroutine(BuildRoutine());
        }

        IEnumerator BuildRoutine()
        {
            string loadError = null;
            yield return client.Init(e => loadError = e);
            if (loadError != null)
            {
                Debug.LogError("[MovieGraph] " + loadError);
                if (askModeAtStart) ShowModeSelect(loadError);
                yield break;
            }

            if (placeInFrontOfCamera)
            {
                // Attend que la tête soit réellement suivie (casque porté) avant de placer le graphe.
                float t0 = Time.time;
                while (OVRManager.isHmdPresent && !HeadTracked() && Time.time - t0 < 10f)
                    yield return null;
                yield return null;
                Recenter();
            }

            if (showStartMenu) yield return ShowMenuRoutine();
            else yield return StartFromQueryRoutine();
        }

        public void Clear()
        {
            StopAllCoroutines();
            if (modeSelect != null) Destroy(modeSelect.gameObject);
            modeSelect = null;
            modeSelectActive = false;
            nodes.Clear();
            edges.Clear();
            history.Clear();
            menuNodes.Clear();
            trail.Clear();
            layoutNodes.Clear();
            layoutDirty = true;
            if (trailer != null) { trailer.Close(); trailer = null; }
            cinemaMode = false;
            if (theater != null) { theater.Close(); theater = null; }
            MovieGraphAtmosphere.Instance?.SetCinema(false);
            ClearFilmSky();
            hovered = null;
            root = null;
            menuActive = false;
            var old = transform.Find("GraphContent");
            if (old != null)
            {
                if (Application.isPlaying) Destroy(old.gameObject);
                else DestroyImmediate(old.gameObject);
            }
        }

        // ================================================================== Menu de départ

        // ---- Ciel du film (A1) et couleur d'ambiance (A2) : suivent la carte ouverte quand c'est un film
        string skyShownFor;

        void UpdateFilmSky()
        {
            var f = Focus;
            if (f == null || f.kind != NodeKind.Movie || string.IsNullOrEmpty(f.backdropPath) || client == null) return;
            if (skyShownFor == f.backdropPath) return;
            skyShownFor = f.backdropPath;
            string wanted = f.backdropPath;
            StartCoroutine(client.GetImage(wanted, "w780", tex =>
            {
                if (tex != null && skyShownFor == wanted) MovieGraphAtmosphere.Instance?.ShowBackdrop(tex);
            }));
        }

        void ClearFilmSky()
        {
            skyShownFor = null;
            MovieGraphAtmosphere.Instance?.ClearBackdrop();
        }

        IEnumerator ShowMenuRoutine()
        {
            ClearFilmSky();
            menuActive = true;
            int gen = generation;

            List<TmdbMovie> movies = null;
            List<TmdbPerson> people = null;
            yield return client.GetTrendingMovies(r => movies = r);
            yield return client.GetTrendingPeople(r => people = r);
            if (gen != generation) yield break;

            var pickMovies = (movies ?? new List<TmdbMovie>())
                .Where(m => !string.IsNullOrEmpty(m.poster_path) && !string.IsNullOrEmpty(m.title))
                .Take(menuMovies).ToList();
            // Personnalités : uniquement des acteurs/actrices (ce sont eux qui mènent à des films)
            var pickPeople = (people ?? new List<TmdbPerson>())
                .Where(p => !string.IsNullOrEmpty(p.profile_path) && p.known_for_department == "Acting")
                .OrderByDescending(p => p.popularity)
                .Take(menuPeople).ToList();

            if (pickMovies.Count + pickPeople.Count == 0)
            {
                Debug.LogWarning("[MovieGraph] Tendances indisponibles : démarrage direct sur " + startQuery);
                menuActive = false;
                yield return StartFromQueryRoutine();
                yield break;
            }

            // Titre
            var tgo = new GameObject("MenuTitle");
            tgo.transform.SetParent(content, false);
            tgo.transform.localPosition = new Vector3(0, 0.43f, 0);
            menuTitle = tgo.AddComponent<TextMeshPro>();
            menuTitle.alignment = TextAlignmentOptions.Center;
            menuTitle.fontSize = 0.9f;
            menuTitle.rectTransform.sizeDelta = new Vector2(1.6f, 0.2f);
            menuTitle.text = client.IsLocal
                ? "<b>Les plus grands films</b>"
                : "<b>Tendances</b>";
            menuTitle.outlineWidth = 0.2f;
            menuTitle.outlineColor = Color.black;

            // Deux arcs autour de l'utilisateur : films en haut, personnalités en bas
            for (int i = 0; i < pickMovies.Count; i++)
            {
                var m = pickMovies[i];
                var n = CreateNodeObject(NodeKind.Movie, m.id, m.title, MovieSubtitle(m), null,
                    ArcPosition(i, pickMovies.Count, 0.13f));
                n.overview = m.overview;
                n.backdropPath = m.backdrop_path;
                n.isMenuItem = true;
                n.isPinned = true;
                menuNodes.Add(n);
                StartCoroutine(client.GetImage(m.poster_path, imageSize, n.SetTexture));
                yield return new WaitForSeconds(0.04f);
                if (gen != generation) yield break;
            }
            for (int i = 0; i < pickPeople.Count; i++)
            {
                var p = pickPeople[i];
                var n = CreateNodeObject(NodeKind.Person, p.id, p.name, Department(p.known_for_department), null,
                    ArcPosition(i, pickPeople.Count, -0.25f));
                n.isMenuItem = true;
                n.isPinned = true;
                menuNodes.Add(n);
                StartCoroutine(client.GetImage(p.profile_path, imageSize, n.SetTexture));
                yield return new WaitForSeconds(0.04f);
                if (gen != generation) yield break;
            }

            Debug.Log($"[MovieGraph] Menu : {pickMovies.Count} films + {pickPeople.Count} personnalités.");
            MenuShown?.Invoke();
        }

        /// <summary>Position sur un arc centré sur l'utilisateur (qui est à -distance sur l'axe Z local).</summary>
        Vector3 ArcPosition(int i, int count, float y)
        {
            float spanDeg = Mathf.Min(115f, (count - 1) * 17f);
            float a = count <= 1 ? 0f : Mathf.Lerp(-spanDeg / 2f, spanDeg / 2f, i / (float)(count - 1)) * Mathf.Deg2Rad;
            float d = distanceFromCamera;
            return new Vector3(Mathf.Sin(a) * d, y, -d + Mathf.Cos(a) * d);
        }

        void StartFromMenu(MovieGraphNode chosen)
        {
            menuActive = false;
            foreach (var n in menuNodes)
                if (n != null && n != chosen) Destroy(n.gameObject);
            menuNodes.Clear();
            if (menuTitle != null) Destroy(menuTitle.gameObject);

            chosen.isMenuItem = false;
            nodes[chosen.Key] = chosen;
            layoutDirty = true;
            WakeLayout();
            BeginGraph(chosen);
        }

        IEnumerator StartFromQueryRoutine()
        {
            MovieGraphNode start = null;
            if (startIsPerson)
            {
                TmdbPerson p = null;
                yield return client.SearchPerson(startQuery, r => p = r);
                if (p == null) { Debug.LogError($"[MovieGraph] Personne introuvable : {startQuery}"); yield break; }
                start = GetOrCreatePerson(p, null, Vector3.zero);
            }
            else
            {
                TmdbMovie m = null;
                yield return client.SearchMovie(startQuery, r => m = r);
                if (m == null) { Debug.LogError($"[MovieGraph] Film introuvable : {startQuery}"); yield break; }
                start = GetOrCreateMovie(m, null, Vector3.zero);
            }
            BeginGraph(start);
        }

        void BeginGraph(MovieGraphNode start)
        {
            root = start;
            root.isPinned = true;                 // le nœud de départ reste au centre
            root.hasMoveTarget = true;            // ... et y glisse en douceur
            root.moveTarget = Vector3.zero;
            root.Pulse();
            Fx?.Open(root.transform.position);
            Started?.Invoke(root);
            trail.Clear();
            StartCoroutine(FocusRoutine(root));
        }

        void ReturnToMenu()
        {
            generation++;
            CloseTrailer();
            foreach (var n in nodes.Values.ToList()) RemoveNode(n);
            root = null;
            history.Clear();
            trail.Clear();
            hovered = null;
            UpdateInfoPanel();
            transform.localScale = Vector3.one;
            zoom = 1f;
            Recenter();
            Fx?.CloseAll(transform.position);
            StartCoroutine(ShowMenuRoutine());
        }

        static string MovieSubtitle(TmdbMovie m)
        {
            string year = !string.IsNullOrEmpty(m.release_date) && m.release_date.Length >= 4
                ? m.release_date.Substring(0, 4) : "";
            return m.vote_average > 0 ? $"{year}  -  {m.vote_average:0.0}/10" : year;
        }

        static string Department(string d)
        {
            switch (d)
            {
                case "Acting": return "Acteur / actrice";
                case "Directing": return "Réalisation";
                case "Writing": return "Scénario";
                case "Production": return "Production";
                default: return d;
            }
        }

        // ================================================================== Placement & navigation

        static bool HeadTracked()
        {
            var cam = Camera.main;
            return OVRManager.hasInputFocus && OVRPlugin.userPresent && cam != null &&
                   cam.transform.localPosition.sqrMagnitude > 0.01f;
        }

        /// <summary>Replace le graphe face à l'utilisateur, à hauteur des yeux.</summary>
        [ContextMenu("Recentrer devant la caméra")]
        public void Recenter()
        {
            if (!TryGetRecenterTarget(out var pos, out var rot, true)) return;
            if (followRoutine != null) { StopCoroutine(followRoutine); followRoutine = null; }
            transform.SetPositionAndRotation(pos, rot);
            // Le ciel et le sol suivent ; une erreur d'ambiance ne doit jamais bloquer le jeu
            try { MovieGraphAtmosphere.Instance?.Recenter(); }
            catch (Exception e) { Debug.LogException(e); }
            Debug.Log($"[MovieGraph] Graphe placé en {transform.position} (caméra en {Camera.main.transform.position})");
        }

        /// <summary>Position "face à l'utilisateur, à hauteur des yeux" (false si la tête est introuvable ou aberrante).</summary>
        bool TryGetRecenterTarget(out Vector3 pos, out Quaternion rot, bool logIfInvalid)
        {
            pos = transform.position;
            rot = transform.rotation;
            var cam = Camera.main;
            if (cam == null) return false;

            // Garde-fou : position de tête aberrante (casque retiré, suivi perdu un instant via Link...)
            float headHeight = cam.transform.parent != null
                ? cam.transform.position.y - cam.transform.parent.position.y
                : cam.transform.position.y;
            if (OVRManager.isHmdPresent && (headHeight < -0.5f || headHeight > 3f))
            {
                if (logIfInvalid) Debug.LogWarning($"[MovieGraph] Recentrage ignoré : position de tête aberrante (hauteur {headHeight:0.00} m).");
                return false;
            }

            Vector3 fwd = Vector3.ProjectOnPlane(cam.transform.forward, Vector3.up).normalized;
            if (fwd.sqrMagnitude < 0.01f) fwd = Vector3.forward;
            pos = cam.transform.position + fwd * distanceFromCamera;
            rot = Quaternion.LookRotation(fwd, Vector3.up);
            return true;
        }

        // ---- Menu de départ : il suit le regard tant qu'on n'a rien choisi
        //  (au lancement, le casque est souvent encore en train d'être mis : position et direction faussées)
        Coroutine followRoutine;
        float offViewTime;

        void UpdateMenuFollow()
        {
            var cam = Camera.main;
            if (!(menuActive || modeSelectActive) || cam == null || followRoutine != null) { offViewTime = 0f; return; }

            Vector3 eye = cam.transform.position;
            Vector3 fwd = Vector3.ProjectOnPlane(cam.transform.forward, Vector3.up);
            Vector3 toMenu = Vector3.ProjectOnPlane(transform.position - eye, Vector3.up);
            float angle = fwd.sqrMagnitude > 0.001f && toMenu.sqrMagnitude > 0.001f ? Vector3.Angle(fwd, toMenu) : 0f;
            float heightGap = Mathf.Abs(transform.position.y - eye.y);
            float dist = toMenu.magnitude;

            // Le menu s'étale sur ±57° : on ne le déplace que s'il est vraiment hors du champ (> 70°)
            bool misplaced = angle > 70f || heightGap > 0.25f || dist > distanceFromCamera * 1.8f || dist < distanceFromCamera * 0.4f;
            offViewTime = misplaced ? offViewTime + Time.deltaTime : 0f;
            if (offViewTime > 1f)
            {
                offViewTime = 0f;
                if (TryGetRecenterTarget(out var pos, out var rot, false))
                    followRoutine = StartCoroutine(GlideTo(pos, rot));
            }
        }

        IEnumerator GlideTo(Vector3 pos, Quaternion rot)
        {
            Vector3 p0 = transform.position;
            Quaternion r0 = transform.rotation;
            for (float t = 0f; t < 1f; t += Time.deltaTime / 0.6f)
            {
                float s = Mathf.SmoothStep(0f, 1f, t);
                transform.SetPositionAndRotation(Vector3.Lerp(p0, pos, s), Quaternion.Slerp(r0, rot, s));
                yield return null;
            }
            transform.SetPositionAndRotation(pos, rot);
            Debug.Log($"[MovieGraph] Menu replacé devant le regard en {pos}");
            followRoutine = null;
        }

        void HandleInput()
        {
            var kb = UnityEngine.InputSystem.Keyboard.current;
            var mouse = UnityEngine.InputSystem.Mouse.current;
            bool vr = OVRManager.isHmdPresent;

            // Pendant le choix du mode : seules la visée (pointeur) et Y (recentrer) comptent
            if (modeSelectActive)
            {
                if ((vr && OVRInput.GetDown(OVRInput.Button.Two, OVRInput.Controller.LTouch)) || (kb != null && kb.rKey.wasPressedThisFrame))
                    Recenter();
                return;
            }

            // B : ferme la bande-annonce si elle est ouverte, sinon tout fermer (puis menu)
            if ((vr && OVRInput.GetDown(OVRInput.Button.Two, OVRInput.Controller.RTouch)) ||
                (kb != null && kb.backspaceKey.wasPressedThisFrame))
                PressClose();

            // X (manette gauche) ou T : bande-annonce du film survolé
            if ((vr && OVRInput.GetDown(OVRInput.Button.One, OVRInput.Controller.LTouch)) ||
                (kb != null && kb.tKey.wasPressedThisFrame))
                OpenTrailer(hovered);

            // A : revenir en arrière
            if ((vr && OVRInput.GetDown(OVRInput.Button.One, OVRInput.Controller.RTouch)) ||
                (kb != null && kb.zKey.wasPressedThisFrame))
                GoBack();

            // Y : recentrer
            if ((vr && OVRInput.GetDown(OVRInput.Button.Two, OVRInput.Controller.LTouch)) ||
                (kb != null && kb.rKey.wasPressedThisFrame))
                Recenter();

            // Pendant la bande-annonce : joystick = taille de l'écran (haut/bas) et luminosité (gauche/droite)
            if (cinemaMode && trailer != null)
            {
                Vector2 cs = vr ? OVRInput.Get(OVRInput.Axis2D.PrimaryThumbstick, OVRInput.Controller.RTouch) : Vector2.zero;
                if (kb != null)
                {
                    if (kb.leftArrowKey.isPressed) cs.x -= 1f;
                    if (kb.rightArrowKey.isPressed) cs.x += 1f;
                    if (kb.upArrowKey.isPressed) cs.y += 1f;
                    if (kb.downArrowKey.isPressed) cs.y -= 1f;
                }
                trailer.Adjust(cs, Time.unscaledDeltaTime);
                return;
            }

            if (menuActive) return;

            // Joystick droit : tourner / zoomer
            Vector2 stick = vr ? OVRInput.Get(OVRInput.Axis2D.PrimaryThumbstick, OVRInput.Controller.RTouch) : Vector2.zero;
            if (kb != null)
            {
                if (kb.leftArrowKey.isPressed) stick.x -= 1f;
                if (kb.rightArrowKey.isPressed) stick.x += 1f;
                if (kb.upArrowKey.isPressed) stick.y += 1f;
                if (kb.downArrowKey.isPressed) stick.y -= 1f;
            }
            if (mouse != null) stick.y += Mathf.Clamp(mouse.scroll.ReadValue().y / 120f, -1f, 1f) * 4f;

            float dt = Time.deltaTime;
            float moved = 0f;

            if (Mathf.Abs(stick.x) > 0.2f)
            {
                transform.Rotate(Vector3.up, -stick.x * rotateSpeed * dt, Space.World);
                moved += Mathf.Abs(stick.x) * dt;
            }
            if (Mathf.Abs(stick.y) > 0.2f)
            {
                zoom = Mathf.Clamp(zoom * (1f + stick.y * zoomSpeed * dt), minZoom, maxZoom);
                transform.localScale = Vector3.one * zoom;
                moved += Mathf.Abs(stick.y) * dt;
            }
            if (moved > 0f) Navigated?.Invoke(moved);
        }

        // ---- Actions (boutons des manettes)

        public bool TrailerOpen => trailer != null;

        /// <summary>B : ferme l'écran de bande-annonce s'il est ouvert, sinon tout fermer (puis menu).</summary>
        public void PressClose()
        {
            if (trailer != null) CloseTrailer();
            else CollapseAll();
        }

        // ================================================================== Interaction

        public void OnNodeClicked(MovieGraphNode node)
        {
            if (node == null) return;
            if (Time.time - lastClickTime < clickCooldown) return;
            lastClickTime = Time.time;

            if (node.isMenuItem) { StartFromMenu(node); return; }
            if (node.isLoading) return;

            node.Pulse();
            if (node == Focus && node.isExpanded)
            {
                // Re-clic sur la carte déjà ouverte : on ne referme pas (c'était déroutant), on le signale
                node.ShowToast("Déjà ouverte  -  A : retour",
                    MovieGraphVisuals.GoldBright);
                return;
            }
            if (node.IsDeadEnd && !trail.Contains(node))
            {
                Fx?.Error(node.transform.position);
                node.ShowToast("Fin du chemin", new Color(0.8f, 0.8f, 0.85f));
                return;
            }

            Fx?.Open(node.transform.position);
            StartCoroutine(FocusRoutine(node));
            ApplyHoverStates();
            UpdateInfoPanel();
        }

        // ================================================================== Mode focus (fil d'Ariane)
        //
        // On ne garde à l'écran que :
        //   - le chemin parcouru depuis le départ (fil d'Ariane, liens dorés),
        //   - les voisins de la carte ouverte,
        //   - les "cousins" (voisins de la carte précédente) pour pouvoir bifurquer.
        // Tout le reste se replie tout seul → 10 à 20 cartes au lieu de 50 à 70.

        readonly List<MovieGraphNode> trail = new List<MovieGraphNode>();

        /// <summary>Carte actuellement ouverte (bout du fil d'Ariane).</summary>
        public MovieGraphNode Focus => trail.Count > 0 ? trail[trail.Count - 1] : null;

        IEnumerator FocusRoutine(MovieGraphNode node)
        {
            UpdateTrail(node);

            // Ouvre la carte (ou ré-affiche ses voisins s'ils avaient été repliés)
            if (!node.isExpanded || node.newNeighborCount > 0)
                yield return ExpandRoutine(node);
            if (node == null) yield break;

            PruneToFocus();
            UpdateFilmSky();
            ApplyHoverStates();
            UpdateInfoPanel();
            WakeLayout();
        }

        /// <summary>Met à jour le fil d'Ariane quand on ouvre "node".</summary>
        void UpdateTrail(MovieGraphNode node)
        {
            int idx = trail.IndexOf(node);
            if (idx >= 0)
            {
                // On revient sur une carte du chemin : on coupe ce qui suit
                trail.RemoveRange(idx + 1, trail.Count - idx - 1);
                return;
            }
            // Sinon on se branche sur la carte la plus profonde du chemin qui lui est reliée
            for (int i = trail.Count - 1; i >= 0; i--)
            {
                if (trail[i].neighbors.Contains(node))
                {
                    trail.RemoveRange(i + 1, trail.Count - i - 1);
                    break;
                }
            }
            trail.Add(node);
        }

        /// <summary>Retire les cartes qui ne sont ni sur le chemin, ni voisines de la carte ouverte ou de la précédente.</summary>
        void PruneToFocus()
        {
            var focus = Focus;
            if (focus == null) return;

            var keep = new HashSet<MovieGraphNode>(trail);
            foreach (var n in focus.neighbors) keep.Add(n);
            if (trail.Count >= 2) foreach (var n in trail[trail.Count - 2].neighbors) keep.Add(n);

            foreach (var n in nodes.Values.ToList())
                if (!keep.Contains(n)) RemoveNode(n);

            // Les cartes gardées hors du chemin redeviennent "fermées" (leurs voisins ont été repliés)
            foreach (var n in nodes.Values)
                if (n.isExpanded && !trail.Contains(n)) { n.isExpanded = false; n.RefreshLabel(); }

            RefreshAllBadges();
        }

        public void OnNodeHovered(MovieGraphNode node)
        {
            if (hovered == node) return;
            hovered = node;
            if (hovered != null) Fx?.Hover(hovered.transform.position);
            ApplyHoverStates();
            UpdateInfoPanel();
        }

        /// <summary>Survol : le nœud + ses voisins + leurs liens brillent, le reste s'atténue.</summary>
        void ApplyHoverStates()
        {
            foreach (var n in menuNodes)
                if (n != null) n.SetHighlighted(n == hovered);

            var current = Focus;
            foreach (var n in nodes.Values)
            {
                bool focus = hovered != null && (n == hovered || hovered.neighbors.Contains(n));
                n.SetHighlighted(n == hovered);
                n.SetDimmed(hovered != null && !focus);

                // Mise en avant : chemin parcouru, carte ouverte et ses voisins, carte visée et ses voisins
                n.onTrail = trail.Contains(n);
                bool important = n.onTrail || focus ||
                                 (current != null && (n == current || current.neighbors.Contains(n)));
                n.SetEmphasized(important);
            }

            // Quand on vise une carte : elle seule reste visible avec sa description ;
            // toutes les autres cartes et TOUS les liens (même les siens) disparaissent en fondu → lecture confortable
            bool isolate = hovered != null && !hovered.isMenuItem;
            foreach (var n in nodes.Values) n.SetFaded(isolate && n != hovered);
            foreach (var e in edges)
            {
                e.isTrail = IsTrailEdge(e);
                e.SetState(isolate ? EdgeState.Hidden : EdgeState.Normal);
            }
        }

        bool IsTrailEdge(MovieGraphEdge e)
        {
            for (int i = 1; i < trail.Count; i++)
                if ((e.a == trail[i - 1] && e.b == trail[i]) || (e.b == trail[i - 1] && e.a == trail[i])) return true;
            return false;
        }

        /// <summary>A : annule la dernière ouverture.</summary>
        public void GoBack()
        {
            if (menuActive) return;

            // Revenir à la carte précédente du fil d'Ariane
            if (trail.Count >= 2)
            {
                var left = trail[trail.Count - 1];
                var previous = trail[trail.Count - 2];
                trail.RemoveAt(trail.Count - 1);
                if (left != null) { left.isExpanded = false; left.RefreshLabel(); }
                previous.Pulse();
                previous.ShowToast("Retour", MovieGraphVisuals.GoldBright);
                Fx?.Close(previous.transform.position);
                StartCoroutine(FocusRoutine(previous));
                WentBack?.Invoke();
                return;
            }

            // Au départ : on replie la carte de départ
            if (root != null && root.isExpanded)
            {
                Collapse(root);
                root.Pulse();
                root.ShowToast("Retour", MovieGraphVisuals.GoldBright);
                Fx?.Close(root.transform.position);
                RefreshAllBadges();
                ApplyHoverStates();
                UpdateInfoPanel();
                WentBack?.Invoke();
                return;
            }
            // Rien à annuler
            if (root != null) { root.ShowToast("Rien à annuler  -  B : menu", new Color(0.8f, 0.8f, 0.85f)); Fx?.Error(root.transform.position); }
        }

        /// <summary>B : ferme tout (ne garde que le départ). Si c'est déjà le cas → retour au menu.</summary>
        public void CollapseAll()
        {
            if (modeSelectActive) return;
            // B dans le menu de départ : retour au choix du mode
            if (menuActive) { if (askModeAtStart) ShowModeSelect(null); return; }
            if (root == null) { if (showStartMenu) ReturnToMenu(); return; }

            if (nodes.Count <= 1 && !root.isExpanded && showStartMenu)
            {
                ReturnToMenu();
                return;
            }

            generation++;
            foreach (var n in nodes.Values.ToList())
                if (n != root) RemoveNode(n);

            history.Clear();
            trail.Clear();
            trail.Add(root);
            root.neighbors.Clear();
            root.isExpanded = false;
            root.isLoading = false;
            root.velocity = Vector3.zero;
            root.hasMoveTarget = true;
            root.moveTarget = Vector3.zero;
            root.RefreshLabel();
            root.Pulse();
            if (showStartMenu) root.ShowToast("B encore : menu", MovieGraphVisuals.GoldBright);

            hovered = null;
            RefreshAllBadges();
            ApplyHoverStates();
            UpdateInfoPanel();
            Fx?.CloseAll(root.transform.position);
            ClosedAll?.Invoke();
            Debug.Log("[MovieGraph] Tout fermé.");
        }

        // ================================================================== Bande-annonce

        /// <summary>Ouvre un grand écran qui lit la bande-annonce du film survolé.</summary>
        /// <summary>En ligne : tous les films. En local : seulement ceux dont la vidéo est enregistrée.</summary>
        bool HasTrailer(MovieGraphNode node) =>
            client != null && (!client.IsLocal || client.LocalTrailerPath(node.tmdbId) != null);

        public void OpenTrailer(MovieGraphNode node)
        {
            if (node == null || node.kind != NodeKind.Movie || client == null) return;
            if (trailer != null && trailer.Movie == node) return;
            if (!HasTrailer(node))
            {
                node.ShowToast("Pas de bande-annonce dans la version locale", new Color(0.8f, 0.8f, 0.85f));
                Fx?.Error(node.transform.position);
                return;
            }
            if (trailer != null) trailer.Close();

            var cam = Camera.main;
            Vector3 fwd = cam != null ? Vector3.ProjectOnPlane(cam.transform.forward, Vector3.up).normalized : transform.forward;
            if (fwd.sqrMagnitude < 0.01f) fwd = Vector3.forward;
            Vector3 eye = cam != null ? cam.transform.position : transform.position - fwd * distanceFromCamera;
            // Face à l'utilisateur, légèrement en hauteur, comme un écran de cinéma (le graphe s'efface)
            Vector3 pos = eye + fwd * (distanceFromCamera + 1.9f) + Vector3.up * 0.1f;   // écran à ~3,2 m

            trailer = MovieGraphTrailer.Open(client, node, pos, Quaternion.LookRotation(fwd));

            // Salle de cinéma autour de l'écran (rideaux, projecteur, fauteuils)
            if (theater != null) theater.Close();
            if (cam != null) theater = MovieGraphTheater.Create(pos, Quaternion.LookRotation(fwd), eye, MovieGraphAtmosphere.FloorY(cam));
            // L'écran et la salle suivent ensuite la tête (voir UpdateCinemaFollow)
            trailer.placedExternally = true;
            // Avant-séance : la salle murmure puis se tait ; fin de séance automatique à la fin de la vidéo
            Fx?.Murmur(pos);
            trailer.Finished = () => { if (trailer != null) CloseTrailer(); };
            cinemaYaw = Mathf.Atan2(fwd.x, fwd.z) * Mathf.Rad2Deg;
            cinemaDist = Vector3.ProjectOnPlane(pos - eye, Vector3.up).magnitude;
            cinemaY = pos.y;
            trailer.viewDistance = cinemaDist;   // rayon de l'écran IMAX incurvé
            node.Pulse();
            Fx?.Open(pos);
            SetCinemaMode(true);
        }

        void CloseTrailer()
        {
            if (trailer == null) return;
            Fx?.Close(trailer.transform.position);
            trailer.Close();
            trailer = null;
            SetCinemaMode(false);
            ApplyHoverStates();
        }

        // ---- Salle de cinéma qui suit la tête : on tourne un peu la tête, l'écran et la salle pivotent avec nous
        float cinemaYaw, cinemaDist, cinemaY;
        const float CinemaDeadZone = 15f;   // petit coup d'œil sur le côté : rien ne bouge

        void UpdateCinemaFollow()
        {
            var cam = Camera.main;
            if (cam == null || trailer == null) return;
            Vector3 eye = cam.transform.position;
            Vector3 look = Vector3.ProjectOnPlane(cam.transform.forward, Vector3.up);
            if (look.sqrMagnitude > 0.001f)
            {
                float headYaw = Mathf.Atan2(look.x, look.z) * Mathf.Rad2Deg;
                float diff = Mathf.DeltaAngle(cinemaYaw, headYaw);
                if (Mathf.Abs(diff) > CinemaDeadZone)
                    cinemaYaw += (diff - Mathf.Sign(diff) * CinemaDeadZone) * (1f - Mathf.Exp(-Time.deltaTime * 2.5f));
            }
            Vector3 dir = Quaternion.Euler(0f, cinemaYaw, 0f) * Vector3.forward;
            Vector3 pos = new Vector3(eye.x, cinemaY, eye.z) + dir * cinemaDist;
            var rot = Quaternion.LookRotation(dir, Vector3.up);
            trailer.transform.SetPositionAndRotation(pos, rot);
            if (theater != null)
            {
                theater.transform.SetPositionAndRotation(pos, rot);
                theater.SetImax(trailer.ImaxT);
                theater.SetAmbient(trailer.AmbientColor);
            }
        }

        // ---- Mode cinéma : le graphe disparaît en fondu (et ne coûte plus rien) pendant la bande-annonce
        bool cinemaMode;
        Coroutine cinemaRoutine;

        MovieGraphTheater theater;

        void SetCinemaMode(bool on)
        {
            MovieGraphAtmosphere.Instance?.SetCinema(on);
            if (!on && theater != null) { theater.Close(); theater = null; }
            if (cinemaMode == on || content == null) return;
            cinemaMode = on;
            if (cinemaRoutine != null) StopCoroutine(cinemaRoutine);
            cinemaRoutine = StartCoroutine(CinemaFade(on));
        }

        IEnumerator CinemaFade(bool hide)
        {
            if (!hide)
            {
                content.gameObject.SetActive(true);
                WakeLayout();
            }
            else
            {
                hovered = null;
                UpdateInfoPanel();
            }

            float from = content.localScale.x, to = hide ? 0f : 1f;
            for (float t = 0f; t < 1f; t += Time.unscaledDeltaTime / 0.35f)
            {
                float s = Mathf.Lerp(from, to, Mathf.SmoothStep(0f, 1f, t));
                content.localScale = Vector3.one * Mathf.Max(0.0001f, s);
                yield return null;
            }
            content.localScale = Vector3.one * Mathf.Max(0.0001f, to);
            if (hide) content.gameObject.SetActive(false);
            else content.localScale = Vector3.one;
            cinemaRoutine = null;
        }

        // ================================================================== Ouverture / fermeture

        /// <summary>Précharge les voisins d'un nœud (pour le badge "+N" et une ouverture instantanée).</summary>
        IEnumerator Prefetch(MovieGraphNode node)
        {
            if (node == null || node.prefetch == PrefetchState.Loading || node.prefetch == PrefetchState.Done) yield break;
            node.prefetch = PrefetchState.Loading;
            node.RefreshBadge();

            if (node.kind == NodeKind.Movie)
            {
                List<TmdbPerson> cast = null;
                yield return client.GetMovieCast(node.tmdbId, r => cast = r);
                if (node == null) yield break;
                if (cast != null)
                    node.castCandidates = cast.OrderBy(c => c.order).Take(maxNeighbors).ToList();
                node.prefetch = cast != null ? PrefetchState.Done : PrefetchState.Failed;
            }
            else
            {
                List<TmdbMovie> movies = null;
                yield return client.GetPersonMovies(node.tmdbId, r => movies = r);
                if (node == null) yield break;
                if (movies != null)
                    node.movieCandidates = movies
                        .Where(m => !string.IsNullOrEmpty(m.poster_path) && m.vote_count >= minVoteCount)
                        .GroupBy(m => m.id).Select(g => g.First())
                        .OrderByDescending(m => m.vote_count)
                        .Take(maxNeighbors).ToList();
                node.prefetch = movies != null ? PrefetchState.Done : PrefetchState.Failed;
            }

            UpdateNewCount(node);
            node.RefreshBadge();
        }

        void UpdateNewCount(MovieGraphNode n)
        {
            if (n == null || n.prefetch != PrefetchState.Done) return;
            var linked = new HashSet<int>(n.neighbors.Select(x => x.tmdbId));
            n.newNeighborCount = n.kind == NodeKind.Movie
                ? (n.castCandidates?.Count(c => !linked.Contains(c.id)) ?? 0)
                : (n.movieCandidates?.Count(c => !linked.Contains(c.id)) ?? 0);
        }

        void RefreshAllBadges()
        {
            foreach (var n in nodes.Values)
            {
                UpdateNewCount(n);
                n.RefreshBadge();
            }
        }

        IEnumerator ExpandRoutine(MovieGraphNode node)
        {
            int gen = generation;
            node.isLoading = true;
            node.RefreshLabel();

            if (node.prefetch == PrefetchState.None || node.prefetch == PrefetchState.Failed)
            {
                node.prefetch = PrefetchState.None;
                yield return Prefetch(node);
            }
            while (node != null && node.prefetch == PrefetchState.Loading) yield return null;
            if (node == null || gen != generation) yield break;

            if (node.prefetch == PrefetchState.Failed)
            {
                node.isLoading = false;
                node.RefreshLabel();
                node.ShowToast("Erreur réseau", new Color(1f, 0.5f, 0.45f));
                Fx?.Error(node.transform.position);
                yield break;
            }

            Vector3 origin = node.transform.localPosition;
            if (node.kind == NodeKind.Movie)
            {
                foreach (var p in node.castCandidates)
                {
                    if (nodes.Count >= maxNodes) break;
                    Link(node, GetOrCreatePerson(p, node, origin));
                    yield return new WaitForSeconds(0.05f);       // apparition en cascade
                    if (node == null || gen != generation) yield break;
                }
            }
            else
            {
                foreach (var m in node.movieCandidates)
                {
                    if (nodes.Count >= maxNodes) break;
                    Link(node, GetOrCreateMovie(m, node, origin));
                    yield return new WaitForSeconds(0.05f);
                    if (node == null || gen != generation) yield break;
                }
            }

            node.isLoading = false;
            node.RefreshLabel();

            if (node.neighbors.Count == 0)
            {
                // Rien d'assez connu derrière : on le dit clairement au lieu de rester bloqué
                node.isExpanded = false;
                node.newNeighborCount = 0;
                node.RefreshBadge();
                node.ShowToast(node == root ? "Rien de connu ici  -  B : menu" : "Fin du chemin",
                    new Color(0.8f, 0.8f, 0.85f));
                Fx?.Error(node.transform.position);
                UpdateInfoPanel();
                Debug.Log($"[MovieGraph] « {node.title} » : aucun voisin assez connu.");
                yield break;
            }

            node.isExpanded = true;
            history.Add(node);

            RefreshAllBadges();
            ApplyHoverStates();
            UpdateInfoPanel();
            Expanded?.Invoke(node);
            Debug.Log($"[MovieGraph] « {node.title} » déplié : {node.neighbors.Count} voisins, {nodes.Count} nœuds au total.");
        }

        void Collapse(MovieGraphNode node)
        {
            // Retire les feuilles que ce nœud avait créées (celles qui ne sont reliées qu'à lui)
            var toRemove = node.neighbors
                .Where(n => n.spawnedBy == node && !n.isExpanded && n.neighbors.Count <= 1)
                .ToList();

            foreach (var n in toRemove) RemoveNode(n);

            node.isExpanded = false;
            node.RefreshLabel();
        }

        // ================================================================== Création

        MovieGraphNode GetOrCreateMovie(TmdbMovie m, MovieGraphNode parent, Vector3 near)
        {
            string key = "m" + m.id;
            if (nodes.TryGetValue(key, out var existing)) return existing;

            var n = CreateNodeObject(NodeKind.Movie, m.id, m.title, MovieSubtitle(m), parent,
                near + Random.insideUnitSphere * springLength * 0.3f);
            n.overview = m.overview;
            n.backdropPath = m.backdrop_path;
            n.popularity = m.popularity;
            nodes[key] = n;
            if (parent != null) Fx?.Appear(n.transform.position);   // souffle spatialisé : on entend où la carte apparaît
            layoutDirty = true;
            WakeLayout();
            StartCoroutine(client.GetImage(m.poster_path, imageSize, n.SetTexture));
            StartCoroutine(Prefetch(n));
            return n;
        }

        MovieGraphNode GetOrCreatePerson(TmdbPerson p, MovieGraphNode parent, Vector3 near)
        {
            string key = "p" + p.id;
            if (nodes.TryGetValue(key, out var existing)) return existing;

            var n = CreateNodeObject(NodeKind.Person, p.id, p.name, p.character, parent,
                near + Random.insideUnitSphere * springLength * 0.3f);
            n.popularity = p.popularity;
            nodes[key] = n;
            if (parent != null) Fx?.Appear(n.transform.position);   // souffle spatialisé : on entend où la carte apparaît
            layoutDirty = true;
            WakeLayout();
            StartCoroutine(client.GetImage(p.profile_path, imageSize, n.SetTexture));
            StartCoroutine(Prefetch(n));
            return n;
        }

        MovieGraphNode CreateNodeObject(NodeKind kind, int id, string title, string subtitle, MovieGraphNode parent, Vector3 localPos)
        {
            var go = new GameObject($"{kind}_{title}");
            go.transform.SetParent(content, false);
            go.transform.localPosition = localPos;

            var n = go.AddComponent<MovieGraphNode>();
            n.kind = kind;
            n.tmdbId = id;
            n.title = title;
            n.subtitle = subtitle;
            n.spawnedBy = parent;
            n.Build(nodeSize);
            return n;
        }

        void Link(MovieGraphNode a, MovieGraphNode b)
        {
            if (a == b || a.neighbors.Contains(b)) return;
            a.neighbors.Add(b);
            b.neighbors.Add(a);

            var go = new GameObject($"Edge_{a.title}_{b.title}");
            go.transform.SetParent(content, false);
            go.AddComponent<LineRenderer>();
            var e = go.AddComponent<MovieGraphEdge>();
            e.Init(a, b);
            edges.Add(e);
            WakeLayout();
        }

        void RemoveNode(MovieGraphNode n)
        {
            foreach (var nb in n.neighbors) nb.neighbors.Remove(n);
            n.neighbors.Clear();

            for (int i = edges.Count - 1; i >= 0; i--)
            {
                if (edges[i].a == n || edges[i].b == n)
                {
                    Destroy(edges[i].gameObject);
                    edges.RemoveAt(i);
                }
            }

            if (hovered == n) hovered = null;
            history.Remove(n);
            trail.Remove(n);
            nodes.Remove(n.Key);
            Destroy(n.gameObject);
            layoutDirty = true;
            WakeLayout();
        }

        // ================================================================== Layout

        // ---- Disposition : tableaux réutilisés (aucune allocation par image) + mise en veille quand c'est stable
        readonly List<MovieGraphNode> layoutNodes = new List<MovieGraphNode>();
        Vector3[] layoutPos = new Vector3[64];
        Vector3[] layoutForce = new Vector3[64];
        bool layoutDirty = true;
        bool layoutAsleep;
        float layoutCalmTime;

        /// <summary>Relance le calcul de disposition (ajout/retrait de cartes, déplacement à la main...).</summary>
        public void WakeLayout()
        {
            layoutAsleep = false;
            layoutCalmTime = 0f;
        }

        void RebuildLayoutList()
        {
            layoutNodes.Clear();
            foreach (var n in nodes.Values)
            {
                n.layoutIndex = layoutNodes.Count;
                layoutNodes.Add(n);
            }
            if (layoutPos.Length < layoutNodes.Count)
            {
                int size = Mathf.NextPowerOfTwo(layoutNodes.Count);
                layoutPos = new Vector3[size];
                layoutForce = new Vector3[size];
            }
            layoutDirty = false;
        }

        void Update()
        {
            HandleInput();
            if (cinemaMode) { UpdateCinemaFollow(); return; }   // graphe masqué pendant la bande-annonce : rien à calculer
            UpdateMenuFollow();
            UpdateCentering();
            if (nodes.Count == 0) { if (hovered != null) PlaceInfoPanel(); return; }

            if (layoutDirty) RebuildLayoutList();
            if (!layoutAsleep) StepLayout();
            if (hovered != null) PlaceInfoPanel();
        }

        void StepLayout()
        {
            float dt = Mathf.Min(Time.deltaTime, 0.05f);
            int count = layoutNodes.Count;
            Vector3 center = Focus != null ? Focus.transform.localPosition : Vector3.zero;

            for (int i = 0; i < count; i++)
            {
                layoutPos[i] = layoutNodes[i].transform.localPosition;
                layoutForce[i] = Vector3.zero;
            }

            // Répulsion entre toutes les paires + légère attraction vers la carte ouverte
            for (int i = 0; i < count; i++)
            {
                Vector3 pi = layoutPos[i];
                for (int j = i + 1; j < count; j++)
                {
                    Vector3 d = pi - layoutPos[j];
                    float dist2 = Mathf.Max(d.sqrMagnitude, 0.0025f);
                    Vector3 f = d * (repulsion / (dist2 * Mathf.Sqrt(dist2)));
                    layoutForce[i] += f;
                    layoutForce[j] -= f;
                }
                Vector3 off = pi - center;
                layoutForce[i] -= off * centerPull;
                // Bande horizontale face à l'utilisateur : on ramène fortement la hauteur, un peu la profondeur
                layoutForce[i].y -= off.y * verticalFlatten;
                layoutForce[i].z -= off.z * depthFlatten;
            }

            // Ressorts sur les liens
            for (int e = 0; e < edges.Count; e++)
            {
                var edge = edges[e];
                if (edge.a == null || edge.b == null) continue;
                int ia = edge.a.layoutIndex, ib = edge.b.layoutIndex;
                Vector3 d = layoutPos[ib] - layoutPos[ia];
                float dist = d.magnitude;
                if (dist < 0.0001f) continue;
                Vector3 f = d * ((dist - springLength) * springStrength / dist);
                layoutForce[ia] += f;
                layoutForce[ib] -= f;
            }

            float k = 1f - Mathf.Exp(-Time.deltaTime * 4f);
            float maxV = 0f;
            bool moving = false;
            for (int i = 0; i < count; i++)
            {
                var n = layoutNodes[i];
                Vector3 p = layoutPos[i];
                if (n.hasMoveTarget)
                {
                    p = Vector3.Lerp(p, n.moveTarget, k);
                    if ((p - n.moveTarget).sqrMagnitude < 0.00001f) n.hasMoveTarget = false;
                    moving = true;
                }
                if (n.isPinned) n.velocity = Vector3.zero;
                else
                {
                    n.velocity = Vector3.ClampMagnitude((n.velocity + layoutForce[i] * dt) * damping, maxSpeed);
                    p += n.velocity * dt;
                    maxV = Mathf.Max(maxV, n.velocity.sqrMagnitude);
                }
                n.transform.localPosition = p;
            }

            // Plus rien ne bouge depuis un moment : on met le calcul en veille
            if (!moving && maxV < 0.0004f) // < 2 cm/s
            {
                layoutCalmTime += Time.deltaTime;
                if (layoutCalmTime > 0.8f) layoutAsleep = true;
            }
            else layoutCalmTime = 0f;
        }

        /// <summary>Le graphe glisse doucement pour amener la carte ouverte au centre, face à l'utilisateur.</summary>
        void UpdateCentering()
        {
            if (content == null) return;
            Vector3 target = Focus != null && !menuActive ? -Focus.transform.localPosition : Vector3.zero;
            float k = 1f - Mathf.Exp(-Time.deltaTime * 2.5f);
            content.localPosition = Vector3.Lerp(content.localPosition, target, k);
        }

        // ================================================================== Panneau d'infos

        void CreateInfoPanel()
        {
            var go = new GameObject("InfoPanel");
            go.transform.SetParent(content, false);
            infoPanel = go.AddComponent<TextMeshPro>();
            infoPanel.fontSize = 0.3f;
            infoPanel.alignment = TextAlignmentOptions.TopLeft;
            infoPanel.textWrappingMode = TextWrappingModes.Normal;
            infoPanel.rectTransform.sizeDelta = new Vector2(0.45f, 0.4f);
            infoPanel.outlineWidth = 0.2f;
            infoPanel.outlineColor = Color.black;
            go.SetActive(false);
        }

        void UpdateInfoPanel()
        {
            if (infoPanel == null) return;
            // Pas de panneau de description dans le menu de départ : l'affiche et son titre suffisent
            if (hovered == null || hovered.isMenuItem) { infoPanel.gameObject.SetActive(false); return; }

            string kind = hovered.kind == NodeKind.Movie ? "Film" : "Personne";
            string what = hovered.kind == NodeKind.Movie ? "acteurs" : "films";
            string action =
                hovered.isMenuItem ? "Gâchette : commencer ici" :
                hovered.isLoading ? "Chargement..." :
                hovered == Focus && hovered.isExpanded ? "Carte ouverte : choisis une carte voisine (A : retour)" :
                hovered.isExpanded ? "Gâchette : revenir ici" :
                hovered.IsDeadEnd ? "Fin du chemin : rien de nouveau ici" :
                hovered.newNeighborCount > 0 ? $"Gâchette : voir {hovered.newNeighborCount} {what}" :
                $"Gâchette : voir ses {what}";
            string overview = string.IsNullOrEmpty(hovered.overview) ? "" :
                "\n\n" + (hovered.overview.Length > 300 ? hovered.overview.Substring(0, 300) + "..." : hovered.overview);
            if (hovered.kind == NodeKind.Movie && HasTrailer(hovered))
                action += "\n<color=#FFD36B>X : voir la bande-annonce</color>";
            string footer = hovered.isMenuItem ? "" :
                "\n<size=80%><color=#888888>A : retour   ·   B : tout fermer</color></size>";

            infoPanel.text = $"<size=130%><b>{hovered.title}</b></size>\n" +
                             $"<color=#AAAAAA>{kind}  {hovered.subtitle}</color>" +
                             overview +
                             $"\n\n<color=#FFD36B>{action}</color>" + footer;
            infoPanel.gameObject.SetActive(true);
            PlaceInfoPanel();
        }

        void PlaceInfoPanel()
        {
            if (hovered == null || infoPanel == null) return;
            var cam = Camera.main;
            Transform t = hovered.transform;
            Vector3 right = cam != null ? cam.transform.right : Vector3.right;
            infoPanel.transform.position = t.position + right * ((nodeSize * 0.6f + 0.25f) * zoom);
            infoPanel.transform.rotation = t.rotation;
        }
    }
}
