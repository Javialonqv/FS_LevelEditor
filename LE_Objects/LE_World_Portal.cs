using UnityEngine;

namespace FS_LevelEditor
{
    /// <summary>
    /// A seamless, dynamic world portal (like Portal 2 / Antichamber). Two portals with the same "LinkID" are connected: you see through one into the
    /// place of the other, and walking through it moves you there without any cut. The rendering/teleporting is in Utils/WorldPortals.cs.
    ///
    /// The width/height of the opening is the X/Y scale of the object. The blue arrow (forward) is the side you can see/enter it from.
    /// For the cleanest result put it in a doorway/wall opening, but it also works on a plain wall (the wall is ignored while you cross it).
    ///
    /// This object has no prefab in the asset bundle (it can't be rebuilt without Unity), it's built in code: see CreateTemplate().
    /// </summary>
    public class LE_World_Portal : LE_Object
    {
        static GameObject template;
        WorldPortal portal;

        public static Dictionary<string, object> GetDefaultProperties()
        {
            return new Dictionary<string, object>()
            {
                { "LinkID", 1 },
                { "Enabled", true },
                { "RecursionLimit", 2 },
                { "FitToOpening", false }
            };
        }

        /// <summary>
        /// Builds the template for this object (what the bundle prefabs are for the rest of the objects). Safe to call more than once.
        /// </summary>
        public static GameObject CreateTemplate()
        {
            if (template != null) return template;

            GameObject root = new GameObject("World Portal");
            root.SetActive(false);
            UnityEngine.Object.DontDestroyOnLoad(root);

            GameObject content = new GameObject("Content");
            content.transform.SetParent(root.transform, false);

            // The portal surface: a unit box (X/Y = opening, Z = thickness, set at runtime), the shader needs to know nothing else.
            GameObject screen = GameObject.CreatePrimitive(PrimitiveType.Cube);
            screen.name = "Screen";
            UnityEngine.Object.DestroyImmediate(screen.GetComponent<Collider>());
            screen.transform.SetParent(content.transform, false);
            screen.transform.localScale = new Vector3(1f, 1f, 0.05f);

            // Required by the editor: what you click to select it (it's only active in the editor).
            GameObject editorCollider = new GameObject("EditorCollider");
            editorCollider.transform.SetParent(root.transform, false);
            BoxCollider box = editorCollider.AddComponent<BoxCollider>();
            box.size = new Vector3(1f, 1f, 0.3f);

            // Portals don't snap to anything, but the base class expects this child to exist in a built level.
            new GameObject("SnapTriggers").transform.SetParent(root.transform, false);

            template = root;
            return template;
        }

        /// <summary>
        /// Adds the portal to the objects lists of the editor/playmode, so it's built like any other object.
        /// </summary>
        public static void Register(Dictionary<ObjectType, GameObject> allObjects, List<Dictionary<ObjectType, GameObject>> categories, List<string> categoryNames)
        {
            if (allObjects.ContainsKey(ObjectType.WORLD_PORTAL)) return;

            GameObject portalTemplate = CreateTemplate();
            allObjects.Add(ObjectType.WORLD_PORTAL, portalTemplate);

            // Goes to the "Activables" category if there's one with that name, otherwise to the last category.
            int index = categoryNames != null ? categoryNames.FindIndex(x => x == "Activables") : -1;
            if (index < 0 || index >= categories.Count) index = categories.Count - 1;
            if (index >= 0) categories[index][ObjectType.WORLD_PORTAL] = portalTemplate;
        }

        void Awake()
        {
            // Needs to be set before Init() runs (right after the component is added).
            canHaveWaypoints = false;
        }

        public override void OnInstantiated(LEScene scene)
        {
            SetupPortal();
            if (scene == LEScene.Playmode && GetProperty<bool>("FitToOpening")) FitToOpening();

            base.OnInstantiated(scene);
        }

        public override void InitComponent()
        {
            SetupPortal();
            initialized = true;
        }

        void SetupPortal()
        {
            if (portal != null) return;

            GameObject screen = gameObject.GetChildAt("Content/Screen");
            if (screen == null)
            {
                Logger.Error("[LE_World_Portal] The portal has no Content/Screen object!");
                return;
            }

            portal = gameObject.AddComponent<WorldPortal>();
            portal.Setup(screen.transform);
            ApplyProperties();
        }

        /// <summary>
        /// "FitToOpening": when the level starts, measures the real walls/floor/ceiling around the portal's center (rays along its own right and up
        /// axes, from just in front of its plane) and resizes and re-centers the portal to fill the opening exactly. Level colliders are off in the editor,
        /// so it can only be done in playmode. Sides where nothing is found keep the size set in the editor.
        /// </summary>
        void FitToOpening()
        {
            Transform t = transform;
            Vector3 origin = t.position + t.forward * 0.05f;
            int mask = ~((1 << LayerMask.NameToLayer("Player")) | (1 << LayerMask.NameToLayer("Taser")));

            float Measure(Vector3 direction, float fallback)
            {
                return Physics.Raycast(origin, direction, out RaycastHit hit, 40f, mask, QueryTriggerInteraction.Ignore) ? hit.distance : fallback;
            }

            float halfW = t.localScale.x * 0.5f;
            float halfH = t.localScale.y * 0.5f;
            float left = Measure(-t.right, halfW);
            float right = Measure(t.right, halfW);
            float down = Measure(-t.up, halfH);
            float up = Measure(t.up, halfH);

            t.position += t.right * ((right - left) * 0.5f) + t.up * ((up - down) * 0.5f);
            t.localScale = new Vector3(Mathf.Max(0.1f, left + right), Mathf.Max(0.1f, up + down), t.localScale.z);
            Logger.Log($"[LE_World_Portal] \"{name}\" fitted to its opening: {left + right:0.00} x {up + down:0.00}.");
        }

        void ApplyProperties()
        {
            if (portal == null || properties == null) return;

            portal.linkID = GetProperty<int>("LinkID");
            portal.portalEnabled = GetProperty<bool>("Enabled");
            portal.recursionLimit = GetProperty<int>("RecursionLimit");
            portal.ApplyVisualProperties();
            WorldPortal.RebuildLinks();
        }

        public override bool SetProperty(string name, object value)
        {
            if (name == "LinkID" || name == "RecursionLimit")
            {
                int? parsed = value is int i ? i : (value is string s && int.TryParse(s, out int r) ? r : (int?)null);
                if (parsed == null) return base.SetProperty(name, value);

                properties[name] = name == "RecursionLimit" ? Mathf.Clamp(parsed.Value, 1, 6) : Mathf.Max(0, parsed.Value);
                ApplyProperties();
                return true;
            }
            else if ((name == "Enabled" || name == "FitToOpening") && value is bool)
            {
                properties[name] = value;
                ApplyProperties();
                return true;
            }

            return base.SetProperty(name, value);
        }

        // The portal draws itself, don't let the editor tint the screen material.
        public override void SetObjectColor(LEObjectContext context) { }
    }
}
