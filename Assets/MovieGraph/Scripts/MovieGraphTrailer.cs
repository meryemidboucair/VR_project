using System;
using System.Collections;
using System.Collections.Generic;
using System.Net;
using System.Text;
using System.Threading;
using TMPro;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Video;
using VoltstroStudios.UnityWebBrowser.Communication;
using VoltstroStudios.UnityWebBrowser.Core;
using VoltstroStudios.UnityWebBrowser.Core.Engines;
using VoltstroStudios.UnityWebBrowser.Shared.Events;

namespace MovieGraph
{
    /// <summary>Navigateur intégré (UnityWebBrowser / Chromium) dont l'image est affichée sur un quad 3D.</summary>
    public class TrailerBrowser : BaseUwbClientManager
    {
        public Renderer target;

        protected override void OnStart()
        {
            if (browserClient.BrowserTexture == null || target == null) return;
            var m = target.material;
            m.mainTexture = browserClient.BrowserTexture;
            if (m.HasProperty("_BaseMap"))
            {
                m.SetTexture("_BaseMap", browserClient.BrowserTexture);
                // La texture du navigateur arrive à l'envers : on la retourne verticalement
                m.SetTextureScale("_BaseMap", new Vector2(1f, -1f));
                m.SetTextureOffset("_BaseMap", new Vector2(0f, 1f));
            }
            m.mainTextureScale = new Vector2(1f, -1f);
            m.mainTextureOffset = new Vector2(0f, 1f);
            MovieGraphVisuals.SetColor(m, Color.white);
        }
    }

    /// <summary>
    /// Mini-serveur web local (http://localhost:8787) qui sert une page contenant le lecteur officiel YouTube.
    /// Pourquoi : YouTube refuse son lecteur intégré quand il n'est pas dans une vraie page web (« Erreur 153 »),
    /// et la page YouTube complète est trop lourde (elle fige Unity). Une petite page locale règle les deux.
    /// </summary>
    public static class TrailerPageServer
    {
        public const int Port = 8787;
        static HttpListener listener;
        static Thread thread;

        public static string UrlFor(string videoKey) => $"http://localhost:{Port}/trailer?v={Uri.EscapeDataString(videoKey)}";

        public static bool EnsureRunning()
        {
            if (listener != null && listener.IsListening) return true;
            try
            {
                listener = new HttpListener();
                listener.Prefixes.Add($"http://localhost:{Port}/");
                listener.Start();
                thread = new Thread(Loop) { IsBackground = true, Name = "TrailerPageServer" };
                thread.Start();
                Application.quitting += Stop;
                return true;
            }
            catch (Exception e)
            {
                Debug.LogError($"[MovieGraph] Serveur local des bandes-annonces impossible sur le port {Port} : {e.Message}");
                listener = null;
                return false;
            }
        }

        public static void Stop()
        {
            try { listener?.Stop(); listener?.Close(); } catch { /* déjà arrêté */ }
            listener = null;
        }

        static void Loop()
        {
            while (listener != null && listener.IsListening)
            {
                HttpListenerContext ctx;
                try { ctx = listener.GetContext(); }
                catch { break; }

                try
                {
                    string key = ctx.Request.QueryString["v"] ?? "";
                    // Clé YouTube : lettres, chiffres, - et _ uniquement
                    var safe = new StringBuilder();
                    foreach (char ch in key) if (char.IsLetterOrDigit(ch) || ch == '-' || ch == '_') safe.Append(ch);

                    byte[] body = Encoding.UTF8.GetBytes(ctx.Request.Url.AbsolutePath == "/trailer" ? Page(safe.ToString()) : "ok");
                    ctx.Response.ContentType = "text/html; charset=utf-8";
                    ctx.Response.ContentLength64 = body.Length;
                    ctx.Response.OutputStream.Write(body, 0, body.Length);
                    ctx.Response.OutputStream.Close();
                }
                catch { /* client déconnecté */ }
            }
        }

        /// <summary>
        /// Page HTML : lecteur YouTube plein cadre (API IFrame officielle).
        /// Elle renvoie son état à Unity toutes les secondes via uwb.ExecuteJsMethod('TrailerState', enPause, etat).
        /// États YouTube : -1 non démarré, 0 terminé, 1 lecture, 2 pause, 3 chargement, 5 prêt ; erreurs : -100 - code.
        /// </summary>
        static string Page(string key) => @"<!doctype html>
<html><head><meta charset='utf-8'>
<style>html,body{margin:0;height:100%;background:#000;overflow:hidden}#p{position:fixed;inset:0;width:100vw;height:100vh}</style>
</head><body><div id='p'></div>
<script>
var player = null, state = -1;
function report(){ try { uwb.ExecuteJsMethod('TrailerState', state !== 1, state); } catch (e) {} }
function onYouTubeIframeAPIReady(){
  player = new YT.Player('p', {
    width: '100%', height: '100%', videoId: 'KEY',
    playerVars: { autoplay: 1, controls: 1, rel: 0, playsinline: 1, modestbranding: 1, iv_load_policy: 3, hl: 'fr', fs: 0, origin: location.origin },
    events: {
      onReady: function(e){ state = 5; e.target.unMute(); e.target.setVolume(100); e.target.playVideo(); report(); },
      onStateChange: function(e){ state = e.data; report(); },
      onError: function(e){ state = -100 - e.data; report(); }
    }
  });
}
window.uwbToggle = function(){ if (!player) return; if (state === 1) player.pauseVideo(); else player.playVideo(); };
setInterval(report, 1000);
</script>
<script src='https://www.youtube.com/iframe_api'></script>
</body></html>".Replace("KEY", key);
    }

    /// <summary>
    /// Écran de cinéma flottant qui lit la bande-annonce YouTube du film dans la scène VR.
    /// Gâchette sur l'écran : pause / lecture.   B : fermer.
    /// Fonctionne dans l'éditeur / PC Windows (Link). Hors Windows, ouvre la vidéo dans le navigateur.
    /// </summary>
    public class MovieGraphTrailer : MonoBehaviour, IPointerTarget
    {
        public void OnPointerClick() => TogglePlay();

        const float Width = 1.6f, Height = 0.9f;        // 16:9
        const int ResW = 1280, ResH = 720;              // 720p : largement suffisant en VR, 2,25× moins de pixels que 1080p

        public bool IsOpen => !closing;
        public MovieGraphNode Movie { get; private set; }
        /// <summary>Vrai quand le graphe place l'écran lui-même (salle de cinéma qui suit la tête).</summary>
        public bool placedExternally;

        // ================================================================== Écran IMAX (s'agrandit et s'incurve autour de l'utilisateur)

        /// <summary>Distance utilisateur → écran (rayon de la courbure IMAX).</summary>
        public float viewDistance = 3.2f;
        const float ImaxArc = 120f;              // degrés de champ de vision couverts par l'écran IMAX (taille 100 %)

        // ---- Réglages au joystick pendant la séance (gardés d'une bande-annonce à l'autre)
        static float sizeFactor = 1f;            // 0,5 à 1,25 → 60° à 150°
        static float brightness = 0.85f;         // 0,15 à 1
        float shapeSize = -1f;                   // taille utilisée pour le dernier calcul du maillage
        TextMeshPro hud;
        float hudUntil;

        /// <summary>Joystick : haut/bas = taille de l'écran, gauche/droite = luminosité (vidéo + lumière).</summary>
        public void Adjust(Vector2 stick, float dt)
        {
            if (!showStarted || closing) return;
            bool changed = false;
            if (Mathf.Abs(stick.y) > 0.25f)
            {
                sizeFactor = Mathf.Clamp(sizeFactor + stick.y * dt * 0.45f, 0.5f, 1.25f);
                ShowHud($"Taille  {Mathf.RoundToInt(sizeFactor * 100f)} %");
                changed = true;
            }
            if (Mathf.Abs(stick.x) > 0.25f)
            {
                brightness = Mathf.Clamp(brightness + stick.x * dt * 0.6f, 0.15f, 1f);
                ShowHud($"Luminosité  {Mathf.RoundToInt(brightness * 100f)} %");
                changed = true;
            }
            if (changed) UpdateScreenShape(ImaxT);
        }

        void ShowHud(string text)
        {
            if (hud == null)
            {
                var go = new GameObject("Hud");
                go.transform.SetParent(transform, false);
                hud = go.AddComponent<TextMeshPro>();
                hud.fontSize = 0.4f;
                hud.alignment = TextAlignmentOptions.Center;
                hud.rectTransform.sizeDelta = new Vector2(1.2f, 0.15f);
                hud.color = MovieGraphVisuals.GoldBright;
                hud.outlineWidth = 0.25f;
                hud.outlineColor = Color.black;
            }
            if (hud.text != text) hud.text = text;
            hudUntil = Time.unscaledTime + 1.2f;
        }

        void UpdateHud()
        {
            if (hud == null) return;
            // un peu sous le regard, entre l'utilisateur et l'écran
            hud.transform.localPosition = new Vector3(0f, -0.35f, -viewDistance * 0.6f);
            float a = Mathf.Clamp01((hudUntil - Time.unscaledTime) / 0.4f);
            hud.gameObject.SetActive(a > 0.01f);
            if (a > 0.01f) hud.alpha = a;
        }
        const int ScreenSegments = 48;

        Mesh screenMesh;
        BoxCollider screenCollider;
        float imaxT = -1f, imaxTarget;
        public float ImaxT => Mathf.Max(0f, imaxT);
        float curW, curH, edgeZ;                 // dimensions actuelles (corde, hauteur, avancée des bords)

        /// <summary>t = 0 : écran plat 1,6 × 0,9 m ; t = 1 : écran IMAX incurvé (120°) autour de l'utilisateur.</summary>
        void UpdateScreenShape(float t)
        {
            if (Mathf.Approximately(t, imaxT) && Mathf.Approximately(shapeSize, sizeFactor)) return;
            shapeSize = sizeFactor;
            imaxT = t;
            float e = Mathf.SmoothStep(0f, 1f, t);
            float R = Mathf.Max(1f, viewDistance);
            float arc = ImaxArc * sizeFactor * Mathf.Deg2Rad;
            float hImax = Mathf.Min(arc * R * 9f / 16f, R * 1.15f);   // 16:9, sans dépasser ~60° en hauteur
            float H = Mathf.Lerp(Height, hImax, e);

            var verts = new Vector3[(ScreenSegments + 1) * 2];
            var uv = new Vector2[verts.Length];
            var tris = new int[ScreenSegments * 6];
            for (int i = 0; i <= ScreenSegments; i++)
            {
                float s = i / (float)ScreenSegments - 0.5f;
                Vector3 flat = new Vector3(s * Width, 0f, 0f);
                float a = s * arc;
                Vector3 curved = new Vector3(Mathf.Sin(a) * R, 0f, Mathf.Cos(a) * R - R);   // les bords viennent vers l'utilisateur
                Vector3 p = Vector3.Lerp(flat, curved, e);
                verts[i * 2] = p + Vector3.down * H / 2f;
                verts[i * 2 + 1] = p + Vector3.up * H / 2f;
                uv[i * 2] = new Vector2(i / (float)ScreenSegments, 0f);
                uv[i * 2 + 1] = new Vector2(i / (float)ScreenSegments, 1f);
                if (i < ScreenSegments)
                {
                    int k = i * 6, v = i * 2;
                    tris[k] = v; tris[k + 1] = v + 1; tris[k + 2] = v + 2;
                    tris[k + 3] = v + 1; tris[k + 4] = v + 3; tris[k + 5] = v + 2;
                }
            }
            screenMesh.Clear();
            screenMesh.vertices = verts;
            screenMesh.uv = uv;
            screenMesh.triangles = tris;
            screenMesh.RecalculateBounds();

            curW = Mathf.Abs(verts[ScreenSegments * 2].x - verts[0].x);
            curH = H;
            edgeZ = verts[0].z;
            screenCollider.size = new Vector3(curW, curH, Mathf.Max(0.05f, -edgeZ));
            screenCollider.center = new Vector3(0f, 0f, edgeZ / 2f);
        }

        // ================================================================== Ambilight : la couleur de la vidéo déborde dans la salle

        public Color AmbientColor { get; private set; } = Color.black;
        Renderer ambLeft, ambRight, ambTop, ambBack, ambFloor;
        Color cLeft, cRight, cTop, cBottom, cAvg;
        Color tLeft, tRight, tTop, tBottom, tAvg;
        RenderTexture sampleRT;
        bool readbackPending;
        float nextSample, audioLevel;
        float[] audioBuf;
        AudioSource videoAudio;

        void BuildAmbilight()
        {
            ambBack = MovieGraphVisuals.CreateSpriteQuad("AmbBack", transform, MovieGraphVisuals.SoftCircle, Color.clear, 1f, 0.6f);
            ambLeft = MovieGraphVisuals.CreateSpriteQuad("AmbLeft", transform, MovieGraphVisuals.SoftCircle, Color.clear, 1f, 0.4f);
            ambRight = MovieGraphVisuals.CreateSpriteQuad("AmbRight", transform, MovieGraphVisuals.SoftCircle, Color.clear, 1f, 0.4f);
            ambTop = MovieGraphVisuals.CreateSpriteQuad("AmbTop", transform, MovieGraphVisuals.SoftCircle, Color.clear, 1f, 0.4f);
            ambFloor = MovieGraphVisuals.CreateSpriteQuad("AmbFloor", transform, MovieGraphVisuals.SoftCircle, Color.clear, 1f, 0f);
            ambFloor.transform.localRotation = Quaternion.Euler(90f, 0f, 0f);
            sampleRT = new RenderTexture(8, 4, 0, RenderTextureFormat.ARGB32) { name = "AmbilightSample" };
        }

        Texture VideoTexture => localTexture != null ? (Texture)localTexture
            : browser != null ? browser.browserClient.BrowserTexture : null;
        bool VideoFlipped => localTexture == null;   // l'image du navigateur arrive à l'envers

        void UpdateAmbilight()
        {
            if (ambBack == null) return;
            float dt = Time.unscaledDeltaTime;

            // Échantillonnage de la vidéo (8 × 4 pixels, lu par le GPU sans bloquer)
            var src = VideoTexture;
            if (src != null && !readbackPending && Time.unscaledTime >= nextSample && SystemInfo.supportsAsyncGPUReadback)
            {
                nextSample = Time.unscaledTime + 0.08f;
                Graphics.Blit(src, sampleRT);
                readbackPending = true;
                AsyncGPUReadback.Request(sampleRT, 0, TextureFormat.RGBA32, OnSample);
            }

            // Son local : la lumière pulse avec le volume de la bande-annonce
            if (videoAudio != null && videoAudio.isPlaying)
            {
                if (audioBuf == null) audioBuf = new float[256];
                videoAudio.GetOutputData(audioBuf, 0);
                float sum = 0f;
                foreach (var a in audioBuf) sum += a * a;
                float rms = Mathf.Sqrt(sum / audioBuf.Length);
                audioLevel = Mathf.Lerp(audioLevel, rms, 1f - Mathf.Exp(-dt * 12f));
            }
            else audioLevel = Mathf.Lerp(audioLevel, 0f, dt * 4f);

            float k = 1f - Mathf.Exp(-dt * 6f);
            cLeft = Color.Lerp(cLeft, tLeft, k); cRight = Color.Lerp(cRight, tRight, k);
            cTop = Color.Lerp(cTop, tTop, k); cBottom = Color.Lerp(cBottom, tBottom, k); cAvg = Color.Lerp(cAvg, tAvg, k);
            AmbientColor = cAvg;

            float on = showStarted && !closing ? ImaxT : 0f;
            float pulse = 1f + Mathf.Clamp01(audioLevel * 4f) * 0.9f;
            float a0 = 0.55f * on * pulse * Mathf.Lerp(0.2f, 1.6f, brightness);

            float halfW = curW / 2f;
            ambBack.transform.localPosition = new Vector3(0f, 0f, 0.6f);
            ambBack.transform.localScale = new Vector3(curW * 1.5f, curH * 1.7f, 1f);
            ambBack.material.color = WithA(cAvg, a0 * 0.7f);

            ambLeft.transform.localPosition = new Vector3(-halfW - 0.3f, 0f, edgeZ + 0.5f);
            ambLeft.transform.localRotation = Quaternion.Euler(0f, -ImaxArc * 0.4f * on, 0f);
            ambLeft.transform.localScale = new Vector3(curH * 1.4f, curH * 1.6f, 1f);
            ambLeft.material.color = WithA(cLeft, a0);

            ambRight.transform.localPosition = new Vector3(halfW + 0.3f, 0f, edgeZ + 0.5f);
            ambRight.transform.localRotation = Quaternion.Euler(0f, ImaxArc * 0.4f * on, 0f);
            ambRight.transform.localScale = new Vector3(curH * 1.4f, curH * 1.6f, 1f);
            ambRight.material.color = WithA(cRight, a0);

            ambTop.transform.localPosition = new Vector3(0f, curH / 2f + 0.4f, 0.3f);
            ambTop.transform.localScale = new Vector3(curW * 1.1f, curH * 0.9f, 1f);
            ambTop.material.color = WithA(cTop, a0 * 0.8f);

            // Reflet au sol, entre l'utilisateur et l'écran
            var cam = Camera.main;
            float floorLocal = cam != null ? MovieGraphAtmosphere.FloorY(cam) - transform.position.y + 0.02f : -1.6f;
            ambFloor.transform.localPosition = new Vector3(0f, floorLocal, -viewDistance * 0.45f);
            ambFloor.transform.localScale = new Vector3(curW * 1.1f, viewDistance * 1.2f, 1f);
            ambFloor.material.color = WithA(cBottom, a0 * 0.6f);
        }

        void OnSample(AsyncGPUReadbackRequest req)
        {
            readbackPending = false;
            if (this == null || req.hasError) return;
            var d = req.GetData<Color32>();
            if (d.Length < 32) return;
            Color Px(int x, int y) { int yy = VideoFlipped ? 3 - y : y; return d[yy * 8 + x]; }
            Color Avg(int x0, int x1, int y0, int y1)
            {
                Color c = Color.black; int n = 0;
                for (int y = y0; y <= y1; y++) for (int x = x0; x <= x1; x++) { c += Px(x, y); n++; }
                return Boost(c / n);
            }
            // lignes intérieures (1 et 2) : on évite les bandes noires des films en format large
            tLeft = Avg(0, 1, 1, 2);
            tRight = Avg(6, 7, 1, 2);
            tTop = Avg(1, 6, 2, 2);
            tBottom = Avg(1, 6, 1, 1);
            tAvg = Avg(0, 7, 1, 2);
        }

        /// <summary>Couleur de lumière : plus saturée et plus lumineuse que le pixel moyen.</summary>
        static Color Boost(Color c)
        {
            Color.RGBToHSV(c, out float h, out float s, out float v);
            return Color.HSVToRGB(h, Mathf.Clamp01(s * 1.3f), Mathf.Clamp01(v * 1.6f));
        }

        static Color WithA(Color c, float a) { c.a = Mathf.Clamp01(a); return c; }

        /// <summary>Appelé à la fin de la vidéo : le graphe referme la salle (rideaux, lumière, retour au graphe).</summary>
        public Action Finished;

        bool showStarted;      // vrai après le compte à rebours : la vidéo peut démarrer
        bool finished;
        Transform countdown;

        void EndOfShow()
        {
            if (finished || closing) return;
            finished = true;
            Debug.Log("[MovieGraph] Fin de la bande-annonce : fin de séance");
            Finished?.Invoke();
        }

        /// <summary>
        /// Avant-séance : on attend l'ouverture des rideaux, puis compte à rebours de pellicule 3-2-1
        /// (cercles, aiguille qui balaie, grand chiffre, bip), puis la vidéo démarre.
        /// </summary>
        IEnumerator PreShow()
        {
            yield return new WaitForSeconds(1.6f);                 // rideaux qui s'ouvrent
            if (this == null || closing) yield break;
            BuildCountdown(out var hand, out var number, out var bg);
            for (int k = 3; k >= 1; k--)
            {
                number.text = k.ToString();
                MovieGraphFeedback.Instance?.Beep(transform.position);
                for (float t = 0f; t < 1f; t += Time.unscaledDeltaTime)
                {
                    if (this == null || closing) yield break;
                    hand.localRotation = Quaternion.Euler(0f, 0f, -360f * t);   // l'aiguille fait un tour par seconde
                    bg.material.color = new Color(0.32f, 0.3f, 0.27f, 1f) * (0.9f + 0.1f * Mathf.PerlinNoise(t * 20f, k));  // scintillement de pellicule
                    yield return null;
                }
            }
            if (countdown != null) Destroy(countdown.gameObject);
            showStarted = true;
            imaxTarget = 1f;                                   // l'écran grandit et s'incurve autour de l'utilisateur
            if (caption != null) caption.gameObject.SetActive(false);   // pendant la séance : aucun texte
            if (status != null) status.gameObject.SetActive(false);
            Debug.Log("[MovieGraph] Séance : la bande-annonce commence");
            if (localPlayer != null && localPlayer.isPrepared && !localPlayer.isPlaying) localPlayer.Play();
        }

        void BuildCountdown(out Transform hand, out TextMeshPro number, out Renderer bg)
        {
            countdown = new GameObject("Countdown").transform;
            countdown.SetParent(screen, false);
            countdown.localPosition = new Vector3(0f, 0f, -0.004f);   // devant la vidéo

            bg = MovieGraphVisuals.CreateSpriteQuad("Film", countdown, null, new Color(0.32f, 0.3f, 0.27f, 1f), 1f, 0f);
            bg.transform.localScale = new Vector3(Width, Height, 1f);

            var lineColor = new Color(0.08f, 0.08f, 0.08f, 0.9f);
            var h = MovieGraphVisuals.CreateSpriteQuad("LineH", countdown, null, lineColor, 1f, -0.001f);
            h.transform.localScale = new Vector3(Width, 0.006f, 1f);
            var v = MovieGraphVisuals.CreateSpriteQuad("LineV", countdown, null, lineColor, 1f, -0.001f);
            v.transform.localScale = new Vector3(0.006f, Height, 1f);
            var ring1 = MovieGraphVisuals.CreateSpriteQuad("Ring1", countdown, MovieGraphVisuals.Ring, new Color(0.95f, 0.95f, 0.9f, 0.9f), Height * 0.95f, -0.002f);
            var ring2 = MovieGraphVisuals.CreateSpriteQuad("Ring2", countdown, MovieGraphVisuals.Ring, new Color(0.95f, 0.95f, 0.9f, 0.7f), Height * 0.78f, -0.002f);

            hand = new GameObject("Hand").transform;
            hand.SetParent(countdown, false);
            hand.localPosition = new Vector3(0f, 0f, -0.003f);
            var needle = MovieGraphVisuals.CreateSpriteQuad("Needle", hand, null, new Color(0.05f, 0.05f, 0.05f, 0.85f), 1f, 0f);
            needle.transform.localScale = new Vector3(0.008f, Height * 0.5f, 1f);
            needle.transform.localPosition = new Vector3(0f, Height * 0.25f, 0f);

            var go = new GameObject("Number");
            go.transform.SetParent(countdown, false);
            go.transform.localPosition = new Vector3(0f, 0f, -0.004f);
            number = go.AddComponent<TextMeshPro>();
            number.fontSize = 4.5f;
            number.alignment = TextAlignmentOptions.Center;
            number.rectTransform.sizeDelta = new Vector2(Width, Height);
            number.color = new Color(0.95f, 0.95f, 0.9f, 1f);
            number.fontStyle = FontStyles.Bold;
        }

        TrailerBrowser browser;

        // ---- Lecture locale (version hors-ligne)
        VideoPlayer localPlayer;
        RenderTexture localTexture;
        float nextLocalStatus;
        bool localEnded;

        void PlayLocal(string path)
        {
            localTexture = new RenderTexture(ResW, ResH, 0) { name = "LocalTrailer" };
            var m = videoQuad.material;
            if (m.HasProperty("_BaseMap")) { m.SetTexture("_BaseMap", localTexture); m.SetTextureScale("_BaseMap", Vector2.one); m.SetTextureOffset("_BaseMap", Vector2.zero); }
            m.mainTexture = localTexture;
            MovieGraphVisuals.SetColor(m, Color.white);

            // Le son vient de l'écran (3D) avec un léger écho de salle de cinéma
            var audio = gameObject.AddComponent<AudioSource>();
            audio.playOnAwake = false;
            audio.spatialBlend = 1f;
            audio.rolloffMode = AudioRolloffMode.Linear;
            audio.minDistance = 4f;
            audio.maxDistance = 30f;
            audio.dopplerLevel = 0f;
            audio.spread = 60f;               // écran large : le son n'est pas un point
            var reverb = gameObject.AddComponent<AudioReverbFilter>();
            reverb.reverbPreset = AudioReverbPreset.User;
            reverb.dryLevel = 0f;
            reverb.room = -1400f;             // écho discret
            reverb.decayTime = 1.6f;

            localPlayer = gameObject.AddComponent<VideoPlayer>();
            localPlayer.playOnAwake = false;
            localPlayer.source = VideoSource.Url;
            localPlayer.url = path;
            localPlayer.renderMode = VideoRenderMode.RenderTexture;
            localPlayer.targetTexture = localTexture;
            localPlayer.aspectRatio = VideoAspectRatio.FitInside;
            localPlayer.audioOutputMode = VideoAudioOutputMode.AudioSource;
            localPlayer.SetTargetAudioSource(0, audio);
            videoAudio = audio;
            localPlayer.isLooping = false;
            localPlayer.errorReceived += (vp, msg) =>
            {
                Debug.LogError($"[MovieGraph] Lecteur local : erreur {msg}");
                SetStatus("<color=#FF9988>Impossible de lire la vidéo</color>");
            };
            localPlayer.prepareCompleted += vp => { if (showStarted) { vp.Play(); Debug.Log("[MovieGraph] Lecteur local : lecture"); } };
            localPlayer.loopPointReached += vp => { localEnded = true; vp.Pause(); EndOfShow(); };   // fin : fin de séance
            localPlayer.Prepare();
            SetStatus("<color=#AAAAAA>Chargement de la bande-annonce...</color>");
            Debug.Log($"[MovieGraph] Bande-annonce locale « {Movie.title} » : {path}");
        }

        void PollLocal()
        {
            if (closing || Time.unscaledTime < nextLocalStatus) return;
            nextLocalStatus = Time.unscaledTime + 0.5f;
            string text =
                !localPlayer.isPrepared ? "<color=#AAAAAA>Chargement de la bande-annonce...</color>"
                : localPlayer.isPlaying ? "<color=#FFD36B>Lecture - gâchette sur l'écran pour mettre en pause</color>"
                : localEnded ? "<color=#FFD36B>Terminé - gâchette sur l'écran pour revoir</color>"
                : "<color=#FFD36B>En pause - gâchette sur l'écran pour lire</color>";
            SetStatus(text);
        }

        void OnDestroy()
        {
            if (localTexture != null) { localTexture.Release(); Destroy(localTexture); }
            if (sampleRT != null) { sampleRT.Release(); Destroy(sampleRT); }
        }
        Transform screen;
        Renderer border, videoQuad, glowRenderer;
        TextMeshPro caption, status;

        List<string> keys = new List<string>();
        int keyIndex;

        float appear;
        bool closing;
        bool hovered;

        // État remonté par la page (lecteur YouTube)
        int ytState = -1;
        bool stateReceived, userPaused;
        int autoClicks;
        float pageStartedAt = -1f, nextPoll, nextHeartbeat;
        volatile bool engineConnected;

        bool Playing => ytState == 1;

        public static MovieGraphTrailer Open(IMovieSource client, MovieGraphNode movie, Vector3 position, Quaternion rotation)
        {
            var go = new GameObject("Trailer_" + movie.title);
            go.transform.SetPositionAndRotation(position, rotation);
            var t = go.AddComponent<MovieGraphTrailer>();
            t.Movie = movie;
            t.Build();
            t.StartCoroutine(t.Load(client));
            t.StartCoroutine(t.PreShow());
            return t;
        }

        // ================================================================== Construction

        void Build()
        {
            screen = new GameObject("Screen").transform;
            screen.SetParent(transform, false);
            screen.localScale = Vector3.zero;

            var glow = MovieGraphVisuals.CreateSpriteQuad("Glow", screen, MovieGraphVisuals.SoftCircle,
                new Color(1f, 0.78f, 0.32f, 0.18f), 1f, 0.03f);
            glowRenderer = glow;
            glow.transform.localScale = new Vector3(Width * 1.7f, Height * 2.2f, 1f);

            border = MovieGraphVisuals.CreateSpriteQuad("Border", screen, null, new Color(1f, 0.82f, 0.4f, 0.9f), 1f, 0.02f);
            border.transform.localScale = new Vector3(Width + 0.03f, Height + 0.03f, 1f);

            var quad = GameObject.CreatePrimitive(PrimitiveType.Quad);
            quad.name = "Video";
            Destroy(quad.GetComponent<Collider>());
            quad.transform.SetParent(screen, false);
            videoQuad = quad.GetComponent<Renderer>();
            videoQuad.material = MovieGraphVisuals.NewUnlitMaterial(Color.black);
            screenMesh = new Mesh { name = "TrailerScreen" };
            screenMesh.MarkDynamic();
            quad.GetComponent<MeshFilter>().sharedMesh = screenMesh;

            screenCollider = gameObject.AddComponent<BoxCollider>();
            UpdateScreenShape(0f);
            BuildAmbilight();

            caption = NewText("Caption", new Vector3(0, -Height / 2f - 0.07f, 0), 0.55f);
            caption.text = $"<b>{Movie.title}</b>  <color=#BBBBBB>{Movie.subtitle}</color>";

            status = NewText("Status", new Vector3(0, -Height / 2f - 0.17f, 0), 0.36f);
            status.text = "<color=#AAAAAA>Recherche de la bande-annonce...</color>";
        }

        TextMeshPro NewText(string name, Vector3 pos, float size)
        {
            var go = new GameObject(name);
            go.transform.SetParent(screen, false);
            go.transform.localPosition = pos;
            var t = go.AddComponent<TextMeshPro>();
            t.fontSize = size;
            t.alignment = TextAlignmentOptions.Top;
            t.textWrappingMode = TextWrappingModes.Normal;
            t.rectTransform.sizeDelta = new Vector2(Width * 1.1f, 0.2f);
            t.outlineWidth = 0.2f;
            t.outlineColor = Color.black;
            return t;
        }

        // ================================================================== Chargement

        IEnumerator Load(IMovieSource source)
        {
            // Version locale : vidéo enregistrée sur le disque, lue par le lecteur vidéo de Unity (marche aussi sur le Quest seul)
            if (source.IsLocal)
            {
                string path = source.LocalTrailerPath(Movie.tmdbId);
                if (path == null)
                {
                    SetStatus("<color=#FF9988>Pas de bande-annonce dans la version locale</color>");
                    yield break;
                }
                PlayLocal(path);
                yield break;
            }

            var client = source as TmdbClient;
            if (client == null) yield break;
            yield return client.GetTrailerKeys(Movie.tmdbId, k => keys = k ?? new List<string>());
            if (this == null || closing) yield break;

            if (keys.Count == 0)
            {
                SetStatus("<color=#FF9988>Pas de bande-annonce disponible pour ce film</color>");
                MovieGraphFeedback.Instance?.Error(transform.position);
                yield break;
            }

            Debug.Log($"[MovieGraph] Bande-annonce « {Movie.title} » : {keys.Count} vidéo(s), 1re = https://www.youtube.com/watch?v={keys[0]}");

            bool windows = Application.platform == RuntimePlatform.WindowsEditor ||
                           Application.platform == RuntimePlatform.WindowsPlayer;
            if (!windows || !TrailerPageServer.EnsureRunning())
            {
                SetStatus("<color=#FFD36B>Ouverture dans le navigateur...</color>");
                Application.OpenURL("https://www.youtube.com/watch?v=" + keys[0]);
                yield break;
            }

            var engine = Resources.Load<Engine>("Cef Engine Configuration");
            var comms = Resources.Load<CommunicationLayer>("TCP Communication Layer");
            if (engine == null || comms == null)
            {
                SetStatus("<color=#FF9988>Lecteur intégré introuvable (package UnityWebBrowser)</color>");
                Debug.LogError("[MovieGraph] Assets UnityWebBrowser introuvables (Cef Engine Configuration / TCP Communication Layer).");
                yield break;
            }

            SetStatus("<color=#AAAAAA>Chargement du lecteur...</color>");

            // Le navigateur démarre au Start() du composant : on le configure juste après l'ajout
            var bgo = new GameObject("Browser");
            bgo.transform.SetParent(transform, false);
            browser = bgo.AddComponent<TrailerBrowser>();
            browser.target = videoQuad;
            var c = browser.browserClient;
            c.engine = engine;
            c.communicationLayer = comms;
            c.initialUrl = TrailerPageServer.UrlFor(keys[0]);
            SetResolution(c, ResW, ResH);
            c.backgroundColor = new Color32(0, 0, 0, 255);
            c.windowlessFrameRate = 30;
            c.engineStartupTimeout = 15000;
            c.jsMethodManager.jsMethodsEnable = true;
            c.RegisterJsMethod<bool, int>("TrailerState", OnTrailerState);
            // Cet événement arrive sur un autre thread : on ne lit pas l'horloge Unity ici, PollPlayer s'en charge
            c.OnClientConnected += () => { engineConnected = true; Debug.Log("[MovieGraph] Lecteur : moteur Chromium connecté"); };
            c.OnLoadFinish += url => Debug.Log($"[MovieGraph] Lecteur : page chargée {url}");
        }

        /// <summary>
        /// Fixe la résolution AVANT le démarrage du navigateur. Le setter public appelle Resize(), qui exige
        /// un moteur déjà connecté : on écrit donc directement le champ sérialisé "resolution".
        /// </summary>
        static void SetResolution(WebBrowserClient c, int w, int h)
        {
            var f = typeof(WebBrowserClient).GetField("resolution",
                System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
            if (f != null) f.SetValue(c, new VoltstroStudios.UnityWebBrowser.Shared.Resolution((uint)w, (uint)h));
            else Debug.LogWarning("[MovieGraph] Lecteur : impossible de régler la résolution (1080p par défaut).");
        }

        void OnTrailerState(bool paused, int state)
        {
            bool changed = !stateReceived || state != ytState;
            stateReceived = true;
            ytState = state;
            if (changed) Debug.Log($"[MovieGraph] Lecteur : état YouTube = {StateName(state)} ({state})");
            // Avant la fin du compte à rebours, la vidéo ne doit pas démarrer toute seule
            if (!showStarted && state == 1 && browser != null && browser.browserClient.IsConnected)
                browser.browserClient.ExecuteJs("window.uwbToggle && window.uwbToggle();");
            // Vidéo terminée : fin de séance
            if (state == 0) EndOfShow();

            // Vidéo refusée (intégration interdite, introuvable...) : on essaie la bande-annonce suivante
            if (state <= -100 && keyIndex + 1 < keys.Count)
            {
                keyIndex++;
                Debug.Log($"[MovieGraph] Lecteur : vidéo refusée, essai de la suivante ({keys[keyIndex]})");
                LoadKey(keys[keyIndex]);
            }
        }

        void LoadKey(string key)
        {
            if (browser == null || !browser.browserClient.IsConnected) return;
            stateReceived = false;
            ytState = -1;
            autoClicks = 0;
            pageStartedAt = Time.unscaledTime;
            browser.browserClient.LoadUrl(TrailerPageServer.UrlFor(key));
        }

        static string StateName(int s)
        {
            switch (s)
            {
                case -1: return "non démarrée";
                case 0: return "terminée";
                case 1: return "lecture";
                case 2: return "pause";
                case 3: return "chargement";
                case 5: return "prête";
                default: return s <= -100 ? $"erreur {-(s + 100)}" : "?";
            }
        }

        /// <summary>Vrai clic de souris au centre du lecteur (compte comme un geste utilisateur → son autorisé).</summary>
        void ClickCenter()
        {
            var c = browser != null ? browser.browserClient : null;
            if (c == null || !c.IsConnected) return;
            var pos = new Vector2(ResW / 2f, ResH / 2f);
            c.SendMouseMove(pos);
            c.SendMouseClick(pos, 1, MouseClickType.Left, MouseEventType.Down);
            c.SendMouseClick(pos, 1, MouseClickType.Left, MouseEventType.Up);
        }

        void SetStatus(string text) { if (status != null) status.text = text + "\n<color=#888888>B : fermer l'écran</color>"; }

        // ================================================================== Interaction

        public void SetHovered(bool on) => hovered = on;

        /// <summary>Gâchette sur l'écran : pause / lecture.</summary>
        public void TogglePlay()
        {
            if (localPlayer != null)
            {
                if (localPlayer.isPlaying) localPlayer.Pause(); else { localEnded = false; localPlayer.Play(); }
                Debug.Log($"[MovieGraph] Lecteur local : {(localPlayer.isPlaying ? "pause" : "lecture")} demandée");
                MovieGraphFeedback.Instance?.Haptic(0.3f, 0.04f);
                return;
            }
            if (browser == null || !browser.browserClient.IsConnected) return;
            userPaused = Playing;   // si ça jouait, l'utilisateur met en pause
            // Pilote directement le lecteur YouTube (plus fiable qu'un clic simulé) ;
            // repli sur un clic si la vidéo n'a encore jamais démarré (il faut un geste pour le son)
            if (stateReceived && ytState != -1 && ytState != 5)
                browser.browserClient.ExecuteJs("window.uwbToggle && window.uwbToggle();");
            else
                ClickCenter();
            Debug.Log($"[MovieGraph] Lecteur : {(userPaused ? "pause" : "lecture")} demandée par l'utilisateur");
            MovieGraphFeedback.Instance?.Haptic(0.3f, 0.04f);
        }

        public void Close()
        {
            if (closing) return;
            closing = true;
            if (localPlayer != null) localPlayer.Stop();
            // Arrête tout de suite le navigateur (son coupé, processus Chromium fermé)
            if (browser != null)
            {
                try { if (browser.browserClient.IsConnected) browser.browserClient.AudioMute(true); } catch { /* déjà fermé */ }
                Destroy(browser.gameObject);
                browser = null;
            }
        }

        void Update()
        {
            float dt = Time.unscaledDeltaTime;
            appear = Mathf.MoveTowards(appear, closing ? 0f : 1f, dt * (closing ? 4f : 2.5f));
            screen.localScale = Vector3.one * (closing ? appear : EaseOutBack(appear));
            if (closing && appear <= 0f) { Destroy(gameObject); return; }

            // Toujours face à l'utilisateur (sauf si la salle de cinéma le place elle-même)
            var cam = Camera.main;
            if (cam != null && !placedExternally)
            {
                Vector3 dir = transform.position - cam.transform.position;
                dir.y = 0f;
                if (dir.sqrMagnitude > 0.001f)
                    transform.rotation = Quaternion.Slerp(transform.rotation, Quaternion.LookRotation(dir), dt * 3f);
            }

            // Transformation en écran IMAX (~2,5 s), puis ambilight
            float target = closing ? 0f : imaxTarget;
            UpdateScreenShape(Mathf.MoveTowards(Mathf.Max(0f, imaxT), target, dt / 2.5f));
            UpdateAmbilight();
            UpdateHud();

            // Luminosité de la vidéo (réglée au joystick)
            if (VideoTexture != null && videoQuad != null)
                MovieGraphVisuals.SetColor(videoQuad.material, Color.white * Mathf.Lerp(0.3f, 1f, brightness));

            float frame = 1f - ImaxT;                          // le cadre doré disparaît en mode IMAX
            Color bc = hovered
                ? new Color(1f, 0.92f, 0.6f, 0.75f + 0.25f * Mathf.Sin(Time.unscaledTime * 6f))
                : new Color(1f, 0.82f, 0.4f, 0.9f);
            bc.a *= frame;
            border.material.color = bc;
            border.enabled = frame > 0.01f;
            if (glowRenderer != null) { glowRenderer.enabled = frame > 0.01f; glowRenderer.material.color = new Color(1f, 0.78f, 0.32f, 0.18f * frame); }

            PollPlayer();
        }

        /// <summary>Une fois par seconde : démarre la vidéo avec le son si elle est prête mais en pause.</summary>
        void PollPlayer()
        {
            if (localPlayer != null) { PollLocal(); return; }
            if (closing || browser == null) return;
            float now = Time.unscaledTime;
            if (pageStartedAt < 0f)
            {
                if (!engineConnected) return;
                pageStartedAt = now;   // départ du chrono, sur le thread principal
            }
            if (now < nextPoll) return;
            nextPoll = now + 1f;

            var c = browser.browserClient;
            if (!c.IsConnected) return;
            float since = now - pageStartedAt;

            if (now >= nextHeartbeat)
            {
                nextHeartbeat = now + 5f;
                Debug.Log($"[MovieGraph] Lecteur : t={since:0}s, état reçu={stateReceived}, état={StateName(ytState)}, clics={autoClicks}");
            }

            // Le lecteur est prêt mais ne joue pas (lecture automatique avec son bloquée) :
            // un vrai clic au centre la lance. Jamais si l'utilisateur a mis en pause lui-même.
            bool readyButStopped = stateReceived && (ytState == 5 || ytState == -1 || ytState == 2);
            if (showStarted && readyButStopped && !userPaused && autoClicks < 3 && since > 3f + autoClicks * 3f)
            {
                autoClicks++;
                Debug.Log($"[MovieGraph] Lecteur : clic de lecture n°{autoClicks} (état={StateName(ytState)})");
                ClickCenter();
            }

            string text =
                !stateReceived ? "<color=#AAAAAA>Chargement de la bande-annonce...</color>"
                : ytState <= -100 ? "<color=#FF9988>Cette bande-annonce ne peut pas être lue ici</color>"
                : Playing ? "<color=#FFD36B>Lecture - gâchette sur l'écran pour mettre en pause</color>"
                : ytState == 3 ? "<color=#AAAAAA>Chargement de la vidéo...</color>"
                : ytState == 0 ? "<color=#FFD36B>Terminé - gâchette sur l'écran pour revoir</color>"
                : "<color=#FFD36B>En pause - gâchette sur l'écran pour lire</color>";
            SetStatus(text);
        }

        static float EaseOutBack(float t)
        {
            const float c1 = 1.70158f, c3 = c1 + 1f;
            float x = t - 1f;
            return 1f + c3 * x * x * x + c1 * x * x;
        }
    }
}
