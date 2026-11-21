using BepInEx;
using BepInEx.Configuration;
using UnityEngine;

namespace Hullwalker
{
    /// <summary>
    /// Deck lock for Empyrion. LateUpdate, after the vessel and the player motor
    /// have both stepped, rewrites the local avatar so the feet stay in ship space.
    /// </summary>
    [BepInPlugin(PluginGuid, "Hullwalker", "1.0.0")]
    [DefaultExecutionOrder(32000)]
    public class HullwalkerPlugin : BaseUnityPlugin
    {
        public const string PluginGuid = "dev.hullwalker";

        static ConfigEntry<bool> Enabled;
        static ConfigEntry<bool> ShowLabel;
        static ConfigEntry<float> StickDistance;
        static ConfigEntry<int> MissFrames;

        Transform player;
        Transform ship;
        Vector3 localPoint;
        Quaternion prevShipRot = Quaternion.identity;
        Vector3 lastSet = Vector3.zero;
        bool attached;
        bool haveLast;
        int misses;
        string status = "HULLWALKER idle";
        readonly RaycastHit[] hits = new RaycastHit[16];

        void Awake()
        {
            Enabled = Config.Bind("General", "Enabled", true, "Master switch. F8 toggles this at runtime.");
            ShowLabel = Config.Bind("General", "ShowLabel", true, "Corner readout.");
            StickDistance = Config.Bind("General", "StickDistance", 2.0f, "How far under the pivot still counts as standing on the hull.");
            MissFrames = Config.Bind("General", "MissFrames", 8, "Ray misses before detach.");
            Logger.LogInfo("Hullwalker loaded. Stand on a vessel. F8 toggles.");
        }

        void Update()
        {
            if (Input.GetKeyDown(KeyCode.F8))
            {
                Enabled.Value = !Enabled.Value;
                if (!Enabled.Value) Detach("toggled off");
            }
        }

        void LateUpdate()
        {
            if (!Enabled.Value)
            {
                status = "HULLWALKER off (F8)";
                return;
            }

            if (!ResolvePlayer())
            {
                status = "HULLWALKER: no local avatar yet";
                return;
            }

            if (attached && ship != null)
            {
                Quaternion shipDelta = ship.rotation * Quaternion.Inverse(prevShipRot);
                Vector3 own = haveLast ? player.position - lastSet : Vector3.zero;
                own = shipDelta * own;
                if (own.sqrMagnitude > 64f)
                {
                    Detach("step too large");
                }
                else
                {
                    Warp(ship.TransformPoint(localPoint) + own, shipDelta * player.rotation);
                }
            }

            if (!attached || ship == null || misses >= 0)
            {
                if (!TrySampleHull())
                {
                    misses++;
                    if (attached && misses >= MissFrames.Value) Detach("left the hull");
                }
                else
                {
                    misses = 0;
                }
            }

            if (attached && ship != null)
            {
                localPoint = ship.InverseTransformPoint(player.position);
                prevShipRot = ship.rotation;
                lastSet = player.position;
                haveLast = true;
                status = "HULLWALKER planted  " + ship.name;
            }
        }

        bool ResolvePlayer()
        {
            if (player != null && Camera.main != null && player == CameraAnchor(Camera.main.transform))
                return true;
            var cam = Camera.main;
            if (cam == null) return player != null;
            var anchor = CameraAnchor(cam.transform);
            if (anchor == null) return false;
            if (anchor != player)
            {
                player = anchor;
                Detach("camera changed");
            }
            return true;
        }

        static Transform CameraAnchor(Transform cam)
        {
            var cc = cam.GetComponentInParent<CharacterController>();
            if (cc != null) return cc.transform;
            return cam.parent != null ? cam.parent : cam;
        }

        bool TrySampleHull()
        {
            Vector3 down = attached && ship != null ? -ship.up : Vector3.down;
            Vector3 origin = player.position - down * 1.0f;
            int n = Physics.RaycastNonAlloc(origin, down, hits, StickDistance.Value, ~0, QueryTriggerInteraction.Ignore);
            float best = float.MaxValue;
            Transform found = null;
            for (int i = 0; i < n; i++)
            {
                var hit = hits[i];
                if (hit.collider == null || hit.collider.isTrigger) continue;
                if (hit.distance >= best) continue;
                var root = HullRoot(hit.collider);
                if (root == null) continue;
                best = hit.distance;
                found = root;
            }
            if (found == null) return false;
            if (!attached || ship != found)
            {
                ship = found;
                localPoint = ship.InverseTransformPoint(player.position);
                prevShipRot = ship.rotation;
                lastSet = player.position;
                haveLast = true;
                attached = true;
                Logger.LogInfo("Planted on " + ship.name);
            }
            return true;
        }

        Transform HullRoot(Collider col)
        {
            if (col is TerrainCollider) return null;
            if (player != null && col.transform.IsChildOf(player)) return null;
            var root = col.transform.root;
            if (root == null || (player != null && root == player.root)) return null;
            return root;
        }

        void Warp(Vector3 position, Quaternion rotation)
        {
            var cc = player.GetComponent<CharacterController>();
            if (cc != null && cc.enabled)
            {
                cc.enabled = false;
                player.SetPositionAndRotation(position, rotation);
                cc.enabled = true;
            }
            else
            {
                player.SetPositionAndRotation(position, rotation);
            }
        }

        void Detach(string why)
        {
            if (attached) Logger.LogInfo("Detached: " + why);
            attached = false;
            ship = null;
            haveLast = false;
            misses = 0;
            status = "HULLWALKER " + why;
        }

        void OnGUI()
        {
            if (ShowLabel == null || !ShowLabel.Value) return;
            var style = new GUIStyle(GUI.skin.label) { fontSize = 14 };
            style.normal.textColor = attached ? new Color(0.24f, 0.87f, 0.80f) : new Color(0.89f, 0.63f, 0.03f);
            GUI.Label(new Rect(16, 12, 640, 24), status, style);
        }
    }
}
