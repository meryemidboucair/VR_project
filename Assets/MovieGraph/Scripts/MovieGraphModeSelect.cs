using System;
using TMPro;
using UnityEngine;

namespace MovieGraph
{
    /// <summary>Grand bouton 3D de l'écran de choix du mode (visé avec le rayon, validé à la gâchette).</summary>
    public class ModeButton : MonoBehaviour, IPointerTarget
    {
        public Action onClick;
        Renderer bg, border;
        bool hovered;
        float hoverT, pulse;

        public static ModeButton Create(Transform parent, Vector3 localPos, string title, string details, Action onClick)
        {
            const float w = 0.56f, h = 0.34f;
            var go = new GameObject("Mode_" + title);
            go.transform.SetParent(parent, false);
            go.transform.localPosition = localPos;
            var b = go.AddComponent<ModeButton>();
            b.onClick = onClick;

            var glow = MovieGraphVisuals.CreateSpriteQuad("Glow", go.transform, MovieGraphVisuals.SoftCircle,
                new Color(1f, 0.78f, 0.32f, 0.12f), 1f, 0.006f);
            glow.transform.localScale = new Vector3(w * 1.8f, h * 2.2f, 1f);
            b.border = MovieGraphVisuals.CreateSpriteQuad("Border", go.transform, null, new Color(1f, 0.82f, 0.4f, 0.6f), 1f, 0.004f);
            b.border.transform.localScale = new Vector3(w + 0.012f, h + 0.012f, 1f);
            b.bg = MovieGraphVisuals.CreateSpriteQuad("Bg", go.transform, null, new Color(0.04f, 0.04f, 0.09f, 0.95f), 1f, 0.002f);
            b.bg.transform.localScale = new Vector3(w, h, 1f);

            var t = Text(go.transform, new Vector3(0, 0.07f, 0), 0.75f, new Vector2(w * 0.92f, 0.12f));
            t.text = $"<b>{title}</b>";
            t.color = MovieGraphVisuals.GoldBright;
            var d = Text(go.transform, new Vector3(0, -0.06f, 0), 0.34f, new Vector2(w * 0.9f, 0.18f));
            d.text = details;
            d.color = new Color(0.85f, 0.85f, 0.9f);

            var col = go.AddComponent<BoxCollider>();
            col.size = new Vector3(w, h, 0.02f);
            return b;
        }

        static TextMeshPro Text(Transform parent, Vector3 pos, float size, Vector2 rect)
        {
            var go = new GameObject("Text");
            go.transform.SetParent(parent, false);
            go.transform.localPosition = pos + new Vector3(0, 0, -0.002f);
            var t = go.AddComponent<TextMeshPro>();
            t.fontSize = size;
            t.alignment = TextAlignmentOptions.Center;
            t.textWrappingMode = TextWrappingModes.Normal;
            t.rectTransform.sizeDelta = rect;
            return t;
        }

        public void SetHovered(bool on)
        {
            if (on && !hovered) MovieGraphFeedback.Instance?.Hover(transform.position);
            hovered = on;
        }

        public void OnPointerClick()
        {
            pulse = 1f;
            MovieGraphFeedback.Instance?.Open(transform.position);
            onClick?.Invoke();
        }

        void Update()
        {
            float k = 1f - Mathf.Exp(-Time.unscaledDeltaTime * 12f);
            hoverT = Mathf.Lerp(hoverT, hovered ? 1f : 0f, k);
            pulse = Mathf.MoveTowards(pulse, 0f, Time.unscaledDeltaTime * 3f);
            transform.localScale = Vector3.one * (1f + 0.06f * hoverT + 0.05f * pulse);
            border.material.color = Color.Lerp(new Color(1f, 0.82f, 0.4f, 0.6f), new Color(1f, 0.92f, 0.6f, 1f), Mathf.Max(hoverT, pulse));
            bg.material.color = Color.Lerp(new Color(0.04f, 0.04f, 0.09f, 0.95f), new Color(0.18f, 0.13f, 0.05f, 0.95f), hoverT);
        }
    }

    /// <summary>
    /// Écran affiché au lancement : choisir entre la DÉMO HORS-LIGNE (données locales, aucune connexion)
    /// et le MODE RÉEL (TMDB en direct). Un message (ex : erreur de connexion) peut s'afficher en dessous.
    /// </summary>
    public class MovieGraphModeSelect : MonoBehaviour
    {
        TextMeshPro message;

        public static MovieGraphModeSelect Create(Transform parent, string info, Action<bool> onChoose)
        {
            var go = new GameObject("ModeSelect");
            go.transform.SetParent(parent, false);
            var s = go.AddComponent<MovieGraphModeSelect>();

            var title = new GameObject("Title").AddComponent<TextMeshPro>();
            title.transform.SetParent(go.transform, false);
            title.transform.localPosition = new Vector3(0, 0.33f, 0);
            title.fontSize = 0.9f;
            title.alignment = TextAlignmentOptions.Center;
            title.rectTransform.sizeDelta = new Vector2(1.6f, 0.2f);
            title.text = "<b>Movie Graph</b>";
            title.outlineWidth = 0.2f;
            title.outlineColor = Color.black;

            ModeButton.Create(go.transform, new Vector3(-0.31f, 0f, 0f), "Démo", "Hors-ligne", () => onChoose(true));
            ModeButton.Create(go.transform, new Vector3(0.31f, 0f, 0f), "En ligne", "TMDB", () => onChoose(false));

            s.message = new GameObject("Message").AddComponent<TextMeshPro>();
            s.message.transform.SetParent(go.transform, false);
            s.message.transform.localPosition = new Vector3(0, -0.27f, 0);
            s.message.fontSize = 0.38f;
            s.message.alignment = TextAlignmentOptions.Top;
            s.message.textWrappingMode = TextWrappingModes.Normal;
            s.message.rectTransform.sizeDelta = new Vector2(1.2f, 0.2f);
            s.message.outlineWidth = 0.2f;
            s.message.outlineColor = Color.black;
            s.message.text = string.IsNullOrEmpty(info) ? "" : $"<color=#FF9988>{info}</color>";
            return s;
        }

        void LateUpdate()
        {
            // Toujours face à l'utilisateur
            var cam = Camera.main;
            if (cam == null) return;
            Vector3 dir = transform.position - cam.transform.position;
            dir.y = 0f;
            if (dir.sqrMagnitude > 0.001f) transform.rotation = Quaternion.LookRotation(dir, Vector3.up);
        }
    }
}
