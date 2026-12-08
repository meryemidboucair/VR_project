using UnityEngine;

namespace MovieGraph
{
    /// <summary>
    /// Suivi des mains (sans manettes) : pince pouce-index de chaque main, avec hystérésis pour éviter
    /// les fausses détections, et rayon de pointage fourni par le système (PointerPose).
    /// Les mains sont considérées "actives" dès que le Quest bascule des manettes vers les mains.
    /// </summary>
    [DefaultExecutionOrder(-100)]   // avant le pointeur et le graphe : tous lisent le même état de pince dans la frame
    public class MovieGraphHands : MonoBehaviour
    {
        public static MovieGraphHands Instance { get; private set; }

        /// <summary>Vrai quand on utilise les mains (manettes posées).</summary>
        public static bool Active => Instance != null && Instance.handsActive;

        [Tooltip("Force de pince pour déclencher (0-1)")]
        public float pinchOn = 0.85f;
        [Tooltip("Force de pince en dessous de laquelle on relâche (0-1)")]
        public float pinchOff = 0.5f;

        public OVRHand Left { get; private set; }
        public OVRHand Right { get; private set; }

        public Pinch RightPinch { get; } = new Pinch();
        public Pinch LeftPinch { get; } = new Pinch();

        bool handsActive;

        /// <summary>État d'une pince avec front montant / descendant.</summary>
        public class Pinch
        {
            public bool Held { get; private set; }
            public bool Down { get; private set; }
            public bool Up { get; private set; }
            public float Strength { get; private set; }

            public void Update(OVRHand hand, float on, float off)
            {
                bool valid = hand != null && hand.IsTracked && hand.IsDataHighConfidence && !hand.IsSystemGestureInProgress;
                Strength = valid ? hand.GetFingerPinchStrength(OVRHand.HandFinger.Index) : 0f;
                bool was = Held;
                Held = valid && (was ? Strength > off : Strength > on);
                Down = Held && !was;
                Up = !Held && was;
            }
        }

        void Awake()
        {
            Instance = this;
        }

        void Update()
        {
            if (Left == null || Right == null) FindHands();

            var active = OVRInput.GetActiveController();
            bool was = handsActive;
            handsActive = OVRManager.isHmdPresent &&
                          (active == OVRInput.Controller.Hands || active == OVRInput.Controller.LHand || active == OVRInput.Controller.RHand) &&
                          (IsTracked(Left) || IsTracked(Right));
            if (handsActive != was)
                Debug.Log($"[MovieGraph] Mode d'interaction : {(handsActive ? "MAINS" : "manettes")} (contrôleur actif = {active})");

            RightPinch.Update(handsActive ? Right : null, pinchOn, pinchOff);
            LeftPinch.Update(handsActive ? Left : null, pinchOn, pinchOff);
            if (RightPinch.Down) Debug.Log("[MovieGraph] Mains : pince droite");
            if (LeftPinch.Down) Debug.Log("[MovieGraph] Mains : pince gauche");
        }

        void FindHands()
        {
            foreach (var h in FindObjectsByType<OVRHand>(FindObjectsInactive.Exclude, FindObjectsSortMode.None))
            {
                if (h.GetHand() == OVRPlugin.Hand.HandLeft) Left = h;
                else if (h.GetHand() == OVRPlugin.Hand.HandRight) Right = h;
            }
        }

        public static bool IsTracked(OVRHand h) => h != null && h.IsTracked;

        /// <summary>Rayon de pointage de la main droite (direction fournie par le système Meta).</summary>
        public bool TryGetRightRay(out Ray ray)
        {
            if (Right != null && Right.IsTracked && Right.IsPointerPoseValid && Right.PointerPose != null)
            {
                ray = new Ray(Right.PointerPose.position, Right.PointerPose.forward);
                return true;
            }
            ray = default;
            return false;
        }

        /// <summary>Position de la main (racine) pour les gestes à deux mains.</summary>
        public static Vector3 HandPosition(OVRHand h) =>
            h.IsPointerPoseValid && h.PointerPose != null ? h.PointerPose.position : h.transform.position;

        // ---- Textes d'aide adaptés au mode (mains / manettes)
        public static string Select => Active ? "Pince" : "Gâchette";
        public static string SelectLower => Active ? "pince" : "gâchette";
    }
}
