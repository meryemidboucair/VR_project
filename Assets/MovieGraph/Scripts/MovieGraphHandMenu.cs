using System;
using TMPro;
using UnityEngine;

namespace MovieGraph
{
    /// <summary>Objet visé par le pointeur (bouton, écran de bande-annonce...).</summary>
    public interface IPointerTarget
    {
        void SetHovered(bool on);
        void OnPointerClick();
    }

    /// <summary>Bouton 3D du menu de la main gauche.</summary>
    public class HandMenuButton : MonoBehaviour, IPointerTarget
    {
        public Action onClick;
        public Func<bool> isEnabled;

        Renderer bg;
        TextMeshPro label;
        bool hovered;
        float pulse;

        public static HandMenuButton Create(Transform parent, string text, Vector3 localPos, Vector2 size, Action onClick)
        {
            var go = new GameObject("Btn_" + text);
            go.transform.SetParent(parent, false);
            go.transform.localPosition = localPos;
            var b = go.AddComponent<HandMenuButton>();
            b.onClick = onClick;

            b.bg = MovieGraphVisuals.CreateSpriteQuad("Bg", go.transform, null, new Color(0.05f, 0.05f, 0.1f, 0.85f), 1f, 0.001f);
            b.bg.transform.localScale = new Vector3(size.x, size.y, 1f);

            var tgo = new GameObject("Label");
            tgo.transform.SetParent(go.transform, false);
            tgo.transform.localPosition = new Vector3(0, 0, -0.001f);
            b.label = tgo.AddComponent<TextMeshPro>();
            b.label.alignment = TextAlignmentOptions.Center;
            b.label.fontSize = 0.16f;
            b.label.textWrappingMode = TextWrappingModes.Normal;
            b.label.rectTransform.sizeDelta = size * 0.95f;
            b.label.text = text;

            var col = go.AddComponent<BoxCollider>();
            col.size = new Vector3(size.x, size.y, 0.01f);
            return b;
        }

        public void SetText(string text) { if (label != null && label.text != text) label.text = text; }

        public void SetHovered(bool on) => hovered = on;

        public void OnPointerClick()
        {
            if (isEnabled != null && !isEnabled()) { MovieGraphFeedback.Instance?.Error(transform.position); return; }
            pulse = 1f;
            onClick?.Invoke();
        }

        void Update()
        {
            pulse = Mathf.MoveTowards(pulse, 0f, Time.unscaledDeltaTime * 4f);
            bool enabled = isEnabled == null || isEnabled();
            Color c = !enabled ? new Color(0.05f, 0.05f, 0.08f, 0.5f)
                : hovered ? new Color(0.35f, 0.26f, 0.08f, 0.95f)
                : new Color(0.05f, 0.05f, 0.1f, 0.85f);
            bg.material.color = Color.Lerp(c, new Color(1f, 0.85f, 0.45f, 1f), pulse);
            label.color = enabled ? (hovered ? MovieGraphVisuals.GoldBright : Color.white) : new Color(1, 1, 1, 0.35f);
            transform.localScale = Vector3.one * (hovered ? 1.08f : 1f);
        }
    }

    /// <summary>
    /// Petit menu flottant au-dessus de la main gauche (mode mains uniquement) :
    /// Retour · Tout fermer · Bande-annonce · Recentrer. On vise avec la main droite et on pince.
    /// </summary>
    public class MovieGraphHandMenu : MonoBehaviour
    {
        public MovieGraphManager graph;

        Transform root;
        HandMenuButton back, close, trailer, recenter;
        bool frozen;         // le menu ne bouge plus pendant qu'on vise un de ses boutons
        float alpha;

        void Start()
        {
            if (graph == null) graph = GetComponent<MovieGraphManager>();

            root = new GameObject("HandMenu").transform;
            var size = new Vector2(0.085f, 0.04f);
            float dx = 0.047f, dy = 0.025f;
            back = HandMenuButton.Create(root, "Retour", new Vector3(-dx, dy, 0), size, () => graph.GoBack());
            close = HandMenuButton.Create(root, "Tout fermer", new Vector3(dx, dy, 0), size, () => graph.PressClose());
            trailer = HandMenuButton.Create(root, "Bande-annonce", new Vector3(-dx, -dy, 0), size, () => graph.OpenTrailer(graph.LastMovie));
            recenter = HandMenuButton.Create(root, "Recentrer", new Vector3(dx, -dy, 0), size, () => graph.Recenter());
            trailer.isEnabled = () => graph.LastMovie != null;
            root.gameObject.SetActive(false);
        }

        /// <summary>Appelé par le pointeur : fige le menu tant qu'un de ses boutons est visé.</summary>
        public void SetFrozen(bool on) => frozen = on;

        void LateUpdate()
        {
            var hands = MovieGraphHands.Instance;
            bool show = MovieGraphHands.Active && hands != null && MovieGraphHands.IsTracked(hands.Left) && graph != null;
            root.gameObject.SetActive(show);
            if (!show) return;

            // Libellés dynamiques
            close.SetText(graph.TrailerOpen ? "Fermer l'écran" : "Tout fermer");
            var movie = graph.LastMovie;
            trailer.SetText(movie != null ? $"Bande-annonce\n<size=70%><color=#BBBBBB>{Short(movie.title)}</color></size>" : "Bande-annonce");

            var cam = Camera.main;
            if (cam == null || frozen) return;

            // Au-dessus du dos de la main gauche, légèrement vers l'utilisateur
            Vector3 hand = hands.Left.transform.position;
            Vector3 toCam = (cam.transform.position - hand).normalized;
            Vector3 target = hand + Vector3.up * 0.11f + toCam * 0.03f;
            float k = 1f - Mathf.Exp(-Time.unscaledDeltaTime * 12f);
            root.position = Vector3.Lerp(root.position, target, k);
            root.rotation = Quaternion.LookRotation(root.position - cam.transform.position, Vector3.up);
        }

        static string Short(string s) => string.IsNullOrEmpty(s) ? "" : s.Length > 18 ? s.Substring(0, 17) + "…" : s;
    }
}
