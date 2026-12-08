using UnityEngine;
using UnityEngine.InputSystem;

namespace MovieGraph
{
    /// <summary>
    /// Pointeur unique pour le graphe :
    ///  - Manettes : rayon depuis la manette droite. Gâchette = ouvrir/replier, Grip = attraper/déplacer.
    ///  - Mains    : rayon depuis la main droite. Pince courte = ouvrir/replier, pince maintenue = attraper/déplacer.
    ///  - Éditeur  : souris. Clic gauche = ouvrir/replier, clic droit maintenu = déplacer.
    /// Le rayon vise aussi les boutons (menu de la main gauche, écran de bande-annonce).
    /// </summary>
    public class MovieGraphPointer : MonoBehaviour
    {
        public MovieGraphManager graph;
        [Tooltip("Origine du rayon en VR avec manettes (ex : RightControllerAnchor). Vide = souris.")]
        public Transform rayOrigin;
        public float maxDistance = 10f;
        public Color rayColor = new Color(1f, 0.82f, 0.4f, 0.85f);
        [Tooltip("Mains : durée de pince au-delà de laquelle on attrape la carte au lieu de l'ouvrir")]
        public float pinchHoldToGrab = 0.4f;

        LineRenderer ray;
        Transform cursor;              // point au bout du rayon (rétrécit quand on pince)
        Renderer cursorRenderer;
        MovieGraphNode hovered;
        IPointerTarget hoveredTarget;
        MovieGraphNode dragged;
        float dragDistance;

        // Pince en cours (mode mains)
        MovieGraphNode pinchNode;
        IPointerTarget pinchTarget;
        float pinchStart;
        bool pinchActive;

        enum Mode { Mouse, Controller, Hands }

        Mode CurrentMode =>
            MovieGraphHands.Active ? Mode.Hands :
            rayOrigin != null && OVRManager.isHmdPresent ? Mode.Controller : Mode.Mouse;

        MovieGraphHands Hands => MovieGraphHands.Instance;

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
            var mode = CurrentMode;

            if (!GetRay(mode, out Ray r))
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
                DrawRay(mode, r.origin, target, true);
                if (DragReleased(mode)) EndDrag();
                return;
            }

            // --- Ce que vise le rayon
            MovieGraphNode hitNode = null;
            IPointerTarget hitTarget = null;
            Vector3 end = r.origin + r.direction * maxDistance;
            bool hitSomething = false;
            if (Physics.Raycast(r, out RaycastHit info, maxDistance))
            {
                hitNode = info.collider.GetComponentInParent<MovieGraphNode>();
                if (hitNode == null) hitTarget = info.collider.GetComponentInParent<IPointerTarget>();
                end = info.point;
                hitSomething = hitNode != null || hitTarget != null;
            }

            // Pendant une pince, on garde la cible visée au début (la main bouge un peu en pinçant)
            if (pinchActive) { hitNode = pinchNode; hitTarget = pinchTarget; }

            SetHover(hitNode, hitTarget);
            DrawRay(mode, r.origin, end, hitSomething);

            if (mode == Mode.Hands) HandleHands(r);
            else HandleControllerOrMouse(mode, r);
        }

        // ================================================================== Manettes / souris

        void HandleControllerOrMouse(Mode mode, Ray r)
        {
            if (ClickPressed(mode))
            {
                if (hoveredTarget != null) hoveredTarget.OnPointerClick();
                else if (hovered != null) graph.OnNodeClicked(hovered);
            }
            else if (hovered != null && DragPressed(mode)) BeginDrag(hovered, r);
        }

        // ================================================================== Mains

        void HandleHands(Ray r)
        {
            var pinch = Hands.RightPinch;

            // Les deux mains pincent : c'est un geste de rotation/zoom, pas un clic
            if (Hands.LeftPinch.Held && pinchActive) { CancelPinch(); return; }

            if (pinch.Down && (hovered != null || hoveredTarget != null) && !Hands.LeftPinch.Held)
            {
                pinchActive = true;
                pinchNode = hovered;
                pinchTarget = hoveredTarget;
                pinchStart = Time.unscaledTime;
                MovieGraphFeedback.Instance?.Haptic(0.1f, 0.01f);
            }

            if (!pinchActive) return;

            // Pince maintenue sur une carte : on l'attrape
            if (pinchNode != null && pinch.Held && Time.unscaledTime - pinchStart >= pinchHoldToGrab)
            {
                var n = pinchNode;
                CancelPinch();
                BeginDrag(n, r);
                return;
            }

            // Pince relâchée rapidement : clic
            if (pinch.Up)
            {
                if (pinchTarget != null) pinchTarget.OnPointerClick();
                else if (pinchNode != null) graph.OnNodeClicked(pinchNode);
                CancelPinch();
            }
        }

        void CancelPinch()
        {
            pinchActive = false;
            pinchNode = null;
            pinchTarget = null;
        }

        // ================================================================== Commun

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

                // Le menu de la main gauche ne bouge plus tant qu'on vise un de ses boutons
                var menu = graph.GetComponent<MovieGraphHandMenu>();
                if (menu != null) menu.SetFrozen(hoveredTarget is HandMenuButton);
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

        void DrawRay(Mode mode, Vector3 a, Vector3 b, bool onTarget)
        {
            if (mode == Mode.Mouse)
            {
                ray.enabled = false;
                cursor.gameObject.SetActive(false);
                return;
            }

            ray.enabled = true;
            ray.SetPosition(0, a);
            ray.SetPosition(1, b);

            // Point au bout du rayon : visible sur une cible, rétrécit quand on pince (retour visuel du geste)
            cursor.gameObject.SetActive(onTarget || dragged != null);
            if (!cursor.gameObject.activeSelf) return;
            float pinch = mode == Mode.Hands ? Hands.RightPinch.Strength : 0f;
            cursor.position = b - (b - a).normalized * 0.005f;
            var cam = Camera.main;
            if (cam != null) cursor.rotation = Quaternion.LookRotation(cursor.position - cam.transform.position);
            cursor.localScale = Vector3.one * Mathf.Lerp(0.03f, 0.012f, pinch);
            cursorRenderer.material.color = Color.Lerp(MovieGraphVisuals.GoldBright, Color.white, pinch);
        }

        bool GetRay(Mode mode, out Ray r)
        {
            switch (mode)
            {
                case Mode.Hands:
                    return Hands.TryGetRightRay(out r);
                case Mode.Controller:
                    r = new Ray(rayOrigin.position, rayOrigin.forward);
                    return true;
                default:
                    var cam = Camera.main;
                    if (cam == null || Mouse.current == null) { r = default; return false; }
                    r = cam.ScreenPointToRay(Mouse.current.position.ReadValue());
                    return true;
            }
        }

        static bool ClickPressed(Mode mode) => mode == Mode.Controller
            ? OVRInput.GetDown(OVRInput.Button.PrimaryIndexTrigger, OVRInput.Controller.RTouch)
            : Mouse.current != null && Mouse.current.leftButton.wasPressedThisFrame;

        static bool DragPressed(Mode mode) => mode == Mode.Controller
            ? OVRInput.GetDown(OVRInput.Button.PrimaryHandTrigger, OVRInput.Controller.RTouch)
            : Mouse.current != null && Mouse.current.rightButton.wasPressedThisFrame;

        bool DragReleased(Mode mode) => mode switch
        {
            Mode.Hands => !Hands.RightPinch.Held,
            Mode.Controller => OVRInput.GetUp(OVRInput.Button.PrimaryHandTrigger, OVRInput.Controller.RTouch),
            _ => Mouse.current != null && Mouse.current.rightButton.wasReleasedThisFrame,
        };
    }
}
