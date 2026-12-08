using UnityEngine;
using UnityEngine.InputSystem;

namespace MovieGraph
{
    /// <summary>Objet visé par le pointeur autre qu'une carte (ex : écran de bande-annonce).</summary>
    public interface IPointerTarget
    {
        void SetHovered(bool on);
        void OnPointerClick();
    }

    /// <summary>
    /// Pointeur unique pour le graphe :
    ///  - Manettes : rayon depuis la manette droite. Gâchette = ouvrir une carte, Grip = attraper/déplacer.
    ///  - Éditeur  : souris. Clic gauche = ouvrir, clic droit maintenu = déplacer.
    /// Le rayon vise aussi l'écran de bande-annonce (gâchette = pause / lecture).
    /// </summary>
    public class MovieGraphPointer : MonoBehaviour
    {
        public MovieGraphManager graph;
        [Tooltip("Origine du rayon en VR (ex : RightControllerAnchor). Vide = souris.")]
        public Transform rayOrigin;
        public float maxDistance = 10f;
        public Color rayColor = new Color(1f, 0.82f, 0.4f, 0.85f);

        LineRenderer ray;
        Transform cursor;              // point au bout du rayon quand il vise quelque chose
        Renderer cursorRenderer;
        MovieGraphNode hovered;
        IPointerTarget hoveredTarget;
        MovieGraphNode dragged;
        float dragDistance;

        bool UseVR => rayOrigin != null && OVRManager.isHmdPresent;

        void Start()
        {
            if (graph == null) graph = FindFirstObjectByType<MovieGraphManager>();

            ray = gameObject.AddComponent<LineRenderer>();
            ray.positionCount = 2;
            ray.startWidth = 0.004f;
            ray.endWidth = 0.001f;
            ray.material = new Material(Shader.Find("Sprites/Default"));
            ray.startColor = rayColor;
            ray.endColor = new Color(rayColor.r, rayColor.g, rayColor.b, 0f);

            cursorRenderer = MovieGraphVisuals.CreateSpriteQuad("PointerCursor", null, MovieGraphVisuals.SoftCircle,
                MovieGraphVisuals.GoldBright, 0.025f, 0f);
            cursor = cursorRenderer.transform;
            cursor.gameObject.SetActive(false);
        }

        void Update()
        {
            if (graph == null) return;

            if (!GetRay(out Ray r))
            {
                ray.enabled = false;
                cursor.gameObject.SetActive(false);
                SetHover(null, null);
                return;
            }

            // --- Déplacement en cours
            if (dragged != null)
            {
                Vector3 target = r.origin + r.direction * dragDistance;
                dragged.transform.position = target;
                graph.WakeLayout();   // les autres cartes s'écartent autour de celle qu'on déplace
                DrawRay(r.origin, target, true);
                if (DragReleased()) EndDrag();
                return;
            }

            // --- Ce que vise le rayon
            MovieGraphNode hitNode = null;
            IPointerTarget hitTarget = null;
            Vector3 end = r.origin + r.direction * maxDistance;
            if (Physics.Raycast(r, out RaycastHit info, maxDistance))
            {
                hitNode = info.collider.GetComponentInParent<MovieGraphNode>();
                if (hitNode == null) hitTarget = info.collider.GetComponentInParent<IPointerTarget>();
                end = info.point;
            }

            SetHover(hitNode, hitTarget);
            DrawRay(r.origin, end, hitNode != null || hitTarget != null);

            if (ClickPressed())
            {
                if (hoveredTarget != null) hoveredTarget.OnPointerClick();
                else if (hovered != null) graph.OnNodeClicked(hovered);
            }
            else if (hovered != null && DragPressed()) BeginDrag(hovered, r);
        }

        void SetHover(MovieGraphNode node, IPointerTarget target)
        {
            if (node != hovered)
            {
                hovered = node;
                graph.OnNodeHovered(hovered);
            }
            if (!ReferenceEquals(target, hoveredTarget))
            {
                if (hoveredTarget is Object o && o != null) hoveredTarget.SetHovered(false);
                hoveredTarget = target;
                hoveredTarget?.SetHovered(true);
            }
        }

        void BeginDrag(MovieGraphNode n, Ray r)
        {
            dragged = n;
            dragDistance = Vector3.Distance(r.origin, n.transform.position);
            n.isPinned = true;
            n.Pulse();
            MovieGraphFeedback.Instance?.Haptic(0.35f, 0.05f);
        }

        void EndDrag()
        {
            // Un nœud lâché reste épinglé là où on l'a posé ; les autres s'organisent autour.
            dragged.isPinned = true;
            dragged = null;
        }

        void DrawRay(Vector3 a, Vector3 b, bool onTarget)
        {
            if (!UseVR)
            {
                ray.enabled = false;
                cursor.gameObject.SetActive(false);
                return;
            }

            ray.enabled = true;
            ray.SetPosition(0, a);
            ray.SetPosition(1, b);

            cursor.gameObject.SetActive(onTarget || dragged != null);
            if (!cursor.gameObject.activeSelf) return;
            cursor.position = b - (b - a).normalized * 0.005f;
            var cam = Camera.main;
            if (cam != null) cursor.rotation = Quaternion.LookRotation(cursor.position - cam.transform.position);
            cursor.localScale = Vector3.one * 0.025f;
        }

        bool GetRay(out Ray r)
        {
            if (UseVR)
            {
                r = new Ray(rayOrigin.position, rayOrigin.forward);
                return true;
            }

            var cam = Camera.main;
            if (cam == null || Mouse.current == null) { r = default; return false; }
            r = cam.ScreenPointToRay(Mouse.current.position.ReadValue());
            return true;
        }

        bool ClickPressed() => UseVR
            ? OVRInput.GetDown(OVRInput.Button.PrimaryIndexTrigger, OVRInput.Controller.RTouch)
            : Mouse.current != null && Mouse.current.leftButton.wasPressedThisFrame;

        bool DragPressed() => UseVR
            ? OVRInput.GetDown(OVRInput.Button.PrimaryHandTrigger, OVRInput.Controller.RTouch)
            : Mouse.current != null && Mouse.current.rightButton.wasPressedThisFrame;

        bool DragReleased() => UseVR
            ? OVRInput.GetUp(OVRInput.Button.PrimaryHandTrigger, OVRInput.Controller.RTouch)
            : Mouse.current != null && Mouse.current.rightButton.wasReleasedThisFrame;
    }
}
