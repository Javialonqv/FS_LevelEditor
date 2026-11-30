using FS_LevelEditor.Editor;
using HarmonyLib;
using UnityEngine;

namespace FS_LevelEditor
{
    /// <summary>
    /// The runtime side of a "World Portal" object (see LE_World_Portal for the level object itself).
    ///
    /// HOW IT WORKS (same idea as Portal 2 / Antichamber):
    ///  - Two portals with the same LinkID are connected. Looking at one of them shows what a camera standing at the OTHER one would see: for every
    ///    visible portal a virtual camera is placed at the other portal (mirrored through the pair), it renders into a RenderTexture, and the portal
    ///    surface draws that texture in SCREEN space (Misc/LevelPortal.shader.txt), so it looks like an actual opening and not a flat picture.
    ///    Since it's all computed from the transforms every frame, portals that are moved/rotated/scaled by anything are fully dynamic.
    ///  - The virtual camera uses an oblique near plane so nothing between it and the exit portal (like the wall it's placed on) gets drawn.
    ///  - Portals that can see each other (or themselves) recurse a few levels, deepest level first (RecursionLimit property).
    ///  - Crossing the portal plane teleports the player/physics objects to the exit portal, rotating position, velocity and look direction, so there's no cut.
    ///    While something is at the opening, the colliders of the wall the portal is on are ignored for it, so it can walk right through.
    /// </summary>
    public class WorldPortal : MonoBehaviour
    {
        public static readonly List<WorldPortal> All = new List<WorldPortal>();

        public int linkID = 1;
        public bool portalEnabled = true;
        public int recursionLimit = 2;

        [NonSerialized] public WorldPortal linked;
        [NonSerialized] public Transform screenT;
        [NonSerialized] public MeshRenderer screen;
        Material screenMaterial;

        // Two textures, because the portal can see ITSELF in its own virtual view (recursion) and a texture can't be read while it's being rendered into.
        RenderTexture[] viewTextures = new RenderTexture[2];

        // The colliders of whatever the portal is placed on, ignored by the player while it's at the opening.
        readonly List<Collider> ignoredByPlayer = new List<Collider>();
        bool playerInZone;
        float lastPlayerSide = float.NaN;
        Vector3 lastPlayerCenter;

        static Shader portalShader;
        static bool warnedMissingShader;

        public Vector3 Normal => transform.forward;
        // The size of the opening, it comes straight from the object's scale (X = width, Y = height).
        public Vector2 Size => new Vector2(Mathf.Abs(transform.lossyScale.x), Mathf.Abs(transform.lossyScale.y));

        // Portal transform ignoring the scale, so portals with different sizes still map positions correctly.
        public Matrix4x4 UnitMatrix => Matrix4x4.TRS(transform.position, transform.rotation, Vector3.one);

        #region Setup
        public void Setup(Transform screenTransform)
        {
            screenT = screenTransform;
            screen = screenTransform.GetComponent<MeshRenderer>();
            screen.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            screen.receiveShadows = false;

            if (portalShader == null) portalShader = AssetBundleLoader.LoadAsset<Shader>("LevelPortal", "level_fog", false);

            if (portalShader != null)
            {
                screenMaterial = new Material(portalShader);
            }
            else
            {
                if (!warnedMissingShader)
                {
                    Logger.Error("[WorldPortal] The \"LevelPortal\" shader isn't in the level_fog asset bundle (compile Misc/LevelPortal.shader.txt into it). Portals will be drawn as plain colored panels.");
                    warnedMissingShader = true;
                }
                Shader fallback = Shader.Find("Sprites/Default") ?? Shader.Find("UI/Default") ?? Shader.Find("Hidden/Internal-Colored");
                if (fallback != null) screenMaterial = new Material(fallback);
            }

            if (screenMaterial != null) screen.sharedMaterial = screenMaterial;
            ApplyVisualProperties();
        }

        public bool HasRealShader => portalShader != null;

        public void ApplyVisualProperties()
        {
            if (screenMaterial == null) return;

            // Only the fallback material (no shader in the bundle) has a color, the real one just shows the view.
            if (!HasRealShader) screenMaterial.color = new Color(0.2f, 0.9f, 1f, 0.45f);
        }

        void OnEnable()
        {
            if (!All.Contains(this)) All.Add(this);
            WorldPortalManager.EnsureExists();
            RebuildLinks();
        }

        void OnDisable()
        {
            All.Remove(this);
            RestorePlayerCollisions();
            RebuildLinks();
        }

        void OnDestroy()
        {
            All.Remove(this);
            ReleaseTextures();
            if (screenMaterial != null) Destroy(screenMaterial);
        }
        #endregion

        #region Linking
        /// <summary>
        /// Connects the portals by LinkID: a link is made only when exactly two portals share the same ID.
        /// </summary>
        public static void RebuildLinks()
        {
            foreach (var portal in All) portal.linked = null;

            foreach (var group in All.Where(p => p.linkID != 0).GroupBy(p => p.linkID))
            {
                var pair = group.ToList();
                if (pair.Count != 2) continue;

                pair[0].linked = pair[1];
                pair[1].linked = pair[0];
            }
        }
        #endregion

        #region Rendering
        /// <summary>
        /// Make sure the textures match the size of the camera that looks at this portal.
        /// </summary>
        public void EnsureTextures(int width, int height, bool hdr)
        {
            if (viewTextures[0] != null && viewTextures[0].width == width && viewTextures[0].height == height) return;

            ReleaseTextures();
            for (int i = 0; i < viewTextures.Length; i++)
            {
                viewTextures[i] = new RenderTexture(width, height, 24, hdr ? RenderTextureFormat.DefaultHDR : RenderTextureFormat.Default);
                viewTextures[i].name = "WorldPortalView";
                viewTextures[i].Create();
            }
        }

        public RenderTexture GetTexture(int index) => viewTextures[index & 1];

        void ReleaseTextures()
        {
            for (int i = 0; i < viewTextures.Length; i++)
            {
                if (viewTextures[i] == null) continue;
                viewTextures[i].Release();
                Destroy(viewTextures[i]);
                viewTextures[i] = null;
            }
        }

        /// <summary>
        /// The level fog is a post effect on the player's camera that runs BEFORE the portal is drawn (see the queue in LevelPortal.shader.txt), so the
        /// portal surface does its own fog, by its distance to whoever is looking at it, with the same numbers and formula as LevelFog.shader.txt.
        /// </summary>
        public void SetFog(LevelFogEffect fog)
        {
            if (screenMaterial == null || !HasRealShader) return;

            if (fog == null || !fog.enabled)
            {
                screenMaterial.SetFloat("_FogOn", 0f);
                return;
            }

            Color color = QualitySettings.activeColorSpace == ColorSpace.Linear ? fog.color.linear : fog.color;
            screenMaterial.SetColor("_FogColor", color);
            screenMaterial.SetVector("_FogParams", new Vector4(fog.density, fog.startDistance, fog.endDistance, 0f));
            screenMaterial.SetFloat("_FogOn", 1f);
        }

        public void ShowTexture(RenderTexture texture, bool displayContent)
        {
            if (screenMaterial == null || !HasRealShader) return;
            screenMaterial.SetTexture("_MainTex", texture);
            screenMaterial.SetFloat("_DisplayMask", displayContent ? 1f : 0f);
        }

        /// <summary>
        /// True for a point that went through the opening while the player's view is still in front of it. The taser's muzzle and the flashlight are
        /// ahead of the camera, so when the player is very close to the portal they're already "on the other side" while the camera isn't.
        /// </summary>
        public bool IsPartlyThrough(Vector3 point)
        {
            Controls ctrl = Controls.Instance;
            if (ctrl == null || ctrl.envCamera == null) return false;

            Vector3 d = point - transform.position;
            float side = Vector3.Dot(Normal, d);
            if (side >= 0f || side < -1f) return false;
            Vector3 camPos = ctrl.envCamera.transform.position;
            if (Vector3.Dot(Normal, camPos - transform.position) <= 0f) return false;
            if ((point - camPos).sqrMagnitude > 1.5f * 1.5f) return false; // Only the player's own muzzle / flashlight, right next to the camera.

            Vector2 size = Size;
            return Mathf.Abs(Vector3.Dot(transform.right, d)) <= size.x * 0.5f && Mathf.Abs(Vector3.Dot(transform.up, d)) <= size.y * 0.5f;
        }

        public bool IsFacing(Vector3 viewPoint) => Vector3.Dot(Normal, viewPoint - transform.position) > -0.05f;

        public bool VisibleFrom(Camera cam, Plane[] frustum)
        {
            if (screen == null || !screen.enabled) return false;
            return IsFacing(cam.transform.position) && GeometryUtility.TestPlanesAABB(frustum, screen.bounds);
        }

        /// <summary>
        /// Gives the screen a thickness so the camera's near plane can never cut through it (that'd show the wall behind it for a frame), see
        /// the teleport logic: the box grows towards the camera when it's about to cross the portal.
        /// </summary>
        public void ProtectScreenFromClipping(Camera cam)
        {
            if (screenT == null) return;

            float halfHeight = cam.nearClipPlane * Mathf.Tan(cam.fieldOfView * 0.5f * Mathf.Deg2Rad);
            float halfWidth = halfHeight * cam.aspect;
            float thickness = new Vector3(halfWidth, halfHeight, cam.nearClipPlane).magnitude + 0.002f;

            bool camIsBehind = Vector3.Dot(Normal, transform.position - cam.transform.position) > 0f;
            // Parent scale in Z is not forced to be 1 by the editor, so compensate it to get the thickness in meters.
            float parentZ = Mathf.Max(0.0001f, Mathf.Abs(transform.lossyScale.z));
            // A little bigger than the opening (it hides inside the walls around it), so no thin line of the real wall can show along the borders.
            Vector2 size = Size;
            float margin = 0.04f;
            screenT.localScale = new Vector3((size.x + margin) / Mathf.Max(0.01f, size.x), (size.y + margin) / Mathf.Max(0.01f, size.y), thickness / parentZ);
            // Normally it grows INTO the wall (so the front face is flush with the portal plane), if the camera is behind it grows towards the camera.
            screenT.localPosition = new Vector3(0f, 0f, (camIsBehind ? 0.5f : -0.5f) * thickness / parentZ);
        }
        #endregion

        #region Player Collisions
        /// <summary>
        /// The colliders that actually fill the opening (the end wall / the pane the portal is on), NOT the walls around it: a slab slightly smaller than
        /// the opening, just behind the portal plane. Using everything touching the portal let the player walk through the side walls of a tunnel.
        /// </summary>
        public Collider[] GetOpeningColliders()
        {
            Vector2 size = Size;
            Vector3 center = transform.position - Normal * 0.25f;
            Vector3 halfExtents = new Vector3(Mathf.Max(0.05f, size.x * 0.5f - 0.06f), Mathf.Max(0.05f, size.y * 0.5f - 0.1f), 0.3f);
            return Physics.OverlapBox(center, halfExtents, transform.rotation, ~0, QueryTriggerInteraction.Ignore);
        }

        public void UpdatePlayerZone(CharacterController cc, Vector3 center)
        {
            Vector2 size = Size;
            Vector3 fromPortal = center - transform.position;
            float side = Vector3.Dot(Normal, fromPortal);
            float x = Vector3.Dot(transform.right, fromPortal);
            float y = Vector3.Dot(transform.up, fromPortal);

            // The whole body has to be inside of the opening sideways, so nothing can be reached that isn't the portal itself.
            float radius = cc.radius * Mathf.Max(cc.transform.lossyScale.x, cc.transform.lossyScale.z);
            // One-sided: only from the front. A short distance behind the plane only counts for the frame the player is crossing it (it was in front the
            // frame before), anyone who is behind the portal gets a normal solid wall.
            bool crossing = !float.IsNaN(lastPlayerSide) && lastPlayerSide > 0f && side > -0.3f;
            bool inFront = side > 0f || crossing;
            bool inside = Mathf.Abs(x) < size.x * 0.5f - radius
                && Mathf.Abs(y) < size.y * 0.5f
                && inFront && side < 1.2f;

            if (inside && !playerInZone)
            {
                playerInZone = true;
                ignoredByPlayer.Clear();

                foreach (var col in GetOpeningColliders())
                {
                    if (col == cc || col.attachedRigidbody != null || col.transform.IsChildOf(transform)) continue;
                    Physics.IgnoreCollision(cc, col, true);
                    ignoredByPlayer.Add(col);
                }
            }
            else if (!inside && playerInZone)
            {
                RestorePlayerCollisions();
            }
        }

        public void RestorePlayerCollisions()
        {
            playerInZone = false;
            if (ignoredByPlayer.Count == 0) return;

            CharacterController cc = Controls.Instance != null ? Controls.Instance.character : null;
            if (cc != null)
            {
                foreach (var col in ignoredByPlayer)
                {
                    if (col != null) Physics.IgnoreCollision(cc, col, false);
                }
            }
            ignoredByPlayer.Clear();
        }

        /// <summary>
        /// True when the segment prevPos -> pos went through this portal's opening from the front to the back.
        /// </summary>
        public bool Crossed(Vector3 prevPos, Vector3 pos)
        {
            float prevSide = Vector3.Dot(Normal, prevPos - transform.position);
            float side = Vector3.Dot(Normal, pos - transform.position);
            if (!(prevSide > 0f && side <= 0f)) return false;

            float t = prevSide / (prevSide - side);
            Vector3 local = transform.InverseTransformPoint(Vector3.Lerp(prevPos, pos, t));
            return Mathf.Abs(local.x) <= 0.5f && Mathf.Abs(local.y) <= 0.5f;
        }
        #endregion

        #region Player Traveller State
        public void TickPlayer(Vector3 center, out bool crossed)
        {
            crossed = false;
            if (!float.IsNaN(lastPlayerSide))
            {
                crossed = Crossed(lastPlayerCenter, center);
            }
            lastPlayerSide = Vector3.Dot(Normal, center - transform.position);
            lastPlayerCenter = center;
        }

        public void ResetPlayerTracking() => lastPlayerSide = float.NaN;
        #endregion
    }

    /// <summary>
    /// Drives every portal: renders the virtual views right before the player's camera culls, and moves travellers through them.
    /// </summary>
    public class WorldPortalManager : MonoBehaviour
    {
        static WorldPortalManager instance;

        // Mirrors the position a portal "sees": through V you look out of D, rotated 180 degrees around the up axis of the portal.
        public static readonly Matrix4x4 Flip = Matrix4x4.Rotate(Quaternion.Euler(0f, 180f, 0f));

        Camera portalCam;
        bool rendering;

        // Physics objects that are crossing a portal.
        class BodyTraveller
        {
            public Rigidbody body;
            public float lastSide;
            public int lastSeenStep;
            public List<(Collider mine, Collider wall)> ignored = new List<(Collider, Collider)>();
        }
        readonly Dictionary<(WorldPortal, Rigidbody), BodyTraveller> bodyTravellers = new Dictionary<(WorldPortal, Rigidbody), BodyTraveller>();
        int physicsStep;

        public static void EnsureExists()
        {
            if (instance != null) return;

            GameObject go = new GameObject("WorldPortalManager");
            // Playmode disables every root object of the scene it replaces (DisableTheCurrentScene), that would switch the whole system off.
            DontDestroyOnLoad(go);
            instance = go.AddComponent<WorldPortalManager>();
        }

        void OnEnable()
        {
            Camera.onPreCull += OnCameraPreCull;
            // Runs after EVERY Update/LateUpdate (the game's player controller moves the camera in its own), right before the cameras render. Doing the
            // teleport earlier let the game overwrite the new camera rotation for a frame, which showed as the view turning / seeing the back rooms.
            Application.onBeforeRender += OnBeforeRender;
        }

        void OnDisable()
        {
            Camera.onPreCull -= OnCameraPreCull;
            Application.onBeforeRender -= OnBeforeRender;
            ReleaseAllBodies();
        }

        void OnDestroy()
        {
            if (instance == this) instance = null;
        }

        static Camera GetViewCamera()
        {
            if (Controls.Instance != null && Controls.Instance.envCamera != null) return Controls.Instance.envCamera;
            if (EditorController.Instance != null) return Camera.main;
            return null;
        }

        #region Rendering
        void OnCameraPreCull(Camera cam)
        {
            if (rendering || WorldPortal.All.Count == 0) return;
            if (cam != GetViewCamera()) return;

            Plane[] frustum = GeometryUtility.CalculateFrustumPlanes(cam);
            LevelFogEffect levelFog = cam.GetComponent<LevelFogEffect>();

            foreach (var portal in WorldPortal.All)
            {
                if (portal.screen == null) continue;

                bool active = portal.portalEnabled && portal.IsFacing(cam.transform.position);
                portal.screen.enabled = active;
                if (!active) continue;

                portal.ProtectScreenFromClipping(cam);
                portal.SetFog(levelFog);
            }

            // The real bounds are only right after the thickness has been applied.
            foreach (var portal in WorldPortal.All)
            {
                if (portal.screen == null || !portal.screen.enabled) continue;

                if (portal.linked == null || !portal.linked.portalEnabled || !portal.HasRealShader)
                {
                    portal.ShowTexture(null, false);
                    continue;
                }

                if (!portal.VisibleFrom(cam, frustum)) continue;

                RenderPortalView(portal, cam);
            }
        }

        void EnsureCamera()
        {
            if (portalCam != null) return;

            GameObject camObj = new GameObject("WorldPortalCamera");
            camObj.transform.SetParent(transform, false);
            portalCam = camObj.AddComponent<Camera>();
            portalCam.enabled = false;
        }

        /// <summary>
        /// Renders what the player sees through "viewed": a camera mirrored to the exit portal draws into the textures shown by viewed's screen.
        /// </summary>
        void RenderPortalView(WorldPortal viewed, Camera playerCam)
        {
            WorldPortal exit = viewed.linked;
            int limit = Mathf.Clamp(viewed.recursionLimit, 1, 6);

            EnsureCamera();

            float resolution = 1f;
            int width = Mathf.Max(16, Mathf.RoundToInt(playerCam.pixelWidth * resolution));
            int height = Mathf.Max(16, Mathf.RoundToInt(playerCam.pixelHeight * resolution));
            viewed.EnsureTextures(width, height, playerCam.allowHDR);

            // The pose of the virtual camera for every recursion level, stored deepest first (that's the order they're drawn in).
            Vector3[] positions = new Vector3[limit];
            Quaternion[] rotations = new Quaternion[limit];
            int startIndex = limit - 1;

            Matrix4x4 view = Matrix4x4.TRS(playerCam.transform.position, playerCam.transform.rotation, Vector3.one);
            Matrix4x4 map = exit.UnitMatrix * Flip * viewed.UnitMatrix.inverse;

            portalCam.CopyFrom(playerCam);
            portalCam.enabled = false;
            portalCam.targetTexture = null;
            portalCam.transform.SetPositionAndRotation(playerCam.transform.position, playerCam.transform.rotation);

            for (int i = 0; i < limit; i++)
            {
                if (i > 0)
                {
                    // Only go deeper if the portal can be seen from the previous virtual camera.
                    if (!GeometryUtility.TestPlanesAABB(GeometryUtility.CalculateFrustumPlanes(portalCam), viewed.screen.bounds)) break;
                }

                view = map * view;
                int order = limit - i - 1;
                positions[order] = view.GetColumn(3);
                rotations[order] = view.rotation;
                startIndex = order;

                portalCam.transform.SetPositionAndRotation(positions[order], rotations[order]);
            }

            rendering = true;
            // The virtual camera is placed right at the exit portal, it'd see the back of its own screen.
            bool exitScreenWasEnabled = exit.screen.enabled;
            exit.screen.enabled = false;

            // Deepest level: the portal can't show anything real yet (the texture has no picture), so it's drawn as a dark panel with the rim.
            viewed.ShowTexture(viewed.GetTexture(1), false);

            int textureIndex = 0;
            for (int i = startIndex; i < limit; i++)
            {
                portalCam.transform.SetPositionAndRotation(positions[i], rotations[i]);
                SetObliqueNearPlane(portalCam, playerCam, exit);

                RenderTexture target = viewed.GetTexture(textureIndex);
                portalCam.targetTexture = target;
                portalCam.Render();

                // The next (shallower) level sees this one through the portal, so from now on it can show a real picture.
                viewed.ShowTexture(target, true);
                textureIndex++;
            }

            exit.screen.enabled = exitScreenWasEnabled;
            portalCam.targetTexture = null;
            rendering = false;
        }

        /// <summary>
        /// Clips everything that's behind the exit portal (the wall it's on, whatever is in the way) using an oblique near plane.
        /// </summary>
        static void SetObliqueNearPlane(Camera cam, Camera playerCam, WorldPortal exit)
        {
            Transform t = exit.transform;
            int dot = Math.Sign(Vector3.Dot(exit.Normal, t.position - cam.transform.position));

            Vector3 camSpacePos = cam.worldToCameraMatrix.MultiplyPoint(t.position);
            Vector3 camSpaceNormal = cam.worldToCameraMatrix.MultiplyVector(exit.Normal) * dot;
            float camSpaceDst = -Vector3.Dot(camSpacePos, camSpaceNormal) + 0.03f;

            // Start from the player camera's own projection every time (a level before may have changed it).
            cam.ResetProjectionMatrix();
            cam.nearClipPlane = playerCam.nearClipPlane;
            cam.projectionMatrix = playerCam.projectionMatrix;

            if (camSpaceDst > 0.25f)
            {
                // Clips everything behind the exit portal (the wall it's on, whatever is in the way) at exactly the portal plane.
                Vector4 clipPlane = new Vector4(camSpaceNormal.x, camSpaceNormal.y, camSpaceNormal.z, camSpaceDst);
                cam.projectionMatrix = playerCam.CalculateObliqueMatrix(clipPlane);
            }
            else
            {
                // Too close for an oblique plane (it breaks the projection). The game's world camera has a near plane of 0.1m, so the wall behind the exit
                // would show for the last bit of the approach, so the near plane itself is moved to the portal plane instead.
                cam.ResetProjectionMatrix();
                cam.nearClipPlane = Mathf.Clamp(camSpaceDst, 0.01f, playerCam.farClipPlane * 0.5f);
            }
        }
        #endregion

        #region Travelling
        void OnBeforeRender()
        {
            if (WorldPortal.All.Count == 0) return;

            TravelPlayer();
            UpdateTaserLine();
            UpdateLaserLines();
            UpdatePowerBeams();
            UpdateFlashlightClones();
        }

        void TravelPlayer()
        {

            Controls ctrl = Controls.Instance;
            if (ctrl == null || ctrl.character == null || !ctrl.character.enabled || ctrl.envCamera == null) return;

            // The center of the body, a bit above the feet.
            Vector3 center = ctrl.character.bounds.center;

            foreach (var portal in WorldPortal.All.ToArray())
            {
                if (!portal.portalEnabled || portal.linked == null || !portal.linked.portalEnabled)
                {
                    portal.RestorePlayerCollisions();
                    portal.ResetPlayerTracking();
                    continue;
                }

                portal.UpdatePlayerZone(ctrl.character, center);
                portal.TickPlayer(center, out bool crossed);

                if (crossed)
                {
                    TeleportPlayer(ctrl, portal, portal.linked);
                    // The exit portal doesn't need to remember where the player was before.
                    portal.linked.ResetPlayerTracking();
                    break; // The portal list is stale for this frame now, the next one starts clean.
                }
            }
        }

        #region Taser / Flashlight Through Portals
        LineRenderer extraTaserLine;
        readonly List<(Vector3 start, Vector3 end)> taserSegments = new List<(Vector3, Vector3)>();

        /// <summary>
        /// The taser's aim laser is a single line from the gun to the hit point. When the aim goes through a portal the game's line would cross the
        /// whole level (the hit is on the other side), so it's cut at the portal and the rest is drawn at the exit, where it's seen through the portal.
        /// </summary>
        void UpdateTaserLine()
        {
            Controls ctrl = Controls.Instance;
            GunController gun = ctrl != null ? ctrl.gunController : null;
            LineRenderer laser = gun != null ? gun.laser : null;

            if (laser == null || !laser.enabled || ctrl.envCamera == null || laser.positionCount < 2)
            {
                if (extraTaserLine != null) extraTaserLine.enabled = false;
                return;
            }

            taserSegments.Clear();
            PortalPhysics.Trace(laser.GetPosition(0), ctrl.envCamera.transform.forward, out _, 1000f, gun.shootLayer, taserSegments);

            if (taserSegments.Count < 2)
            {
                if (extraTaserLine != null) extraTaserLine.enabled = false;
                return;
            }

            laser.SetPosition(1, taserSegments[0].end);

            if (extraTaserLine == null)
            {
                GameObject go = new GameObject("WorldPortalTaserLine");
                go.transform.SetParent(transform, false);
                extraTaserLine = go.AddComponent<LineRenderer>();
                extraTaserLine.useWorldSpace = true;
                extraTaserLine.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                extraTaserLine.receiveShadows = false;
            }

            // Same look as the real one.
            extraTaserLine.sharedMaterial = laser.sharedMaterial;
            extraTaserLine.startWidth = laser.startWidth;
            extraTaserLine.endWidth = laser.endWidth;
            extraTaserLine.colorGradient = laser.colorGradient;
            extraTaserLine.textureMode = laser.textureMode;
            extraTaserLine.alignment = laser.alignment;
            extraTaserLine.numCapVertices = laser.numCapVertices;
            extraTaserLine.positionCount = 2;
            extraTaserLine.SetPosition(0, taserSegments[1].start);
            extraTaserLine.SetPosition(1, taserSegments[1].end);
            extraTaserLine.enabled = true;
        }

        static readonly AccessTools.FieldRef<Laser_H_Controller, Vector3> laserHitPointRef = AccessTools.FieldRefAccess<Laser_H_Controller, Vector3>("currentHitPoint");
        Laser_H_Controller[] allLasers = new Laser_H_Controller[0];
        float nextLaserScan;
        readonly Dictionary<Laser_H_Controller, LineRenderer> laserExtraLines = new Dictionary<Laser_H_Controller, LineRenderer>();
        readonly HashSet<Laser_H_Controller> overriddenLasers = new HashSet<Laser_H_Controller>();
        readonly List<(Vector3 start, Vector3 end)> laserSegments = new List<(Vector3, Vector3)>();

        /// <summary>
        /// Laser traps: their hit (and so the damage / impact) already goes through portals (see PortalRaycastPatch), this draws the beam: it's cut
        /// at the portal and the rest is drawn at the exit, where it's seen through the portal.
        /// </summary>
        void UpdateLaserLines()
        {
            if (Time.unscaledTime >= nextLaserScan)
            {
                nextLaserScan = Time.unscaledTime + 1f;
                allLasers = FindObjectsOfType<Laser_H_Controller>();

                // Forget the lasers that don't exist anymore.
                var gone = new List<Laser_H_Controller>();
                foreach (var pair in laserExtraLines) if (pair.Key == null) gone.Add(pair.Key);
                foreach (var key in gone)
                {
                    if (laserExtraLines[key] != null) Destroy(laserExtraLines[key].gameObject);
                    laserExtraLines.Remove(key);
                }
                overriddenLasers.RemoveWhere(x => x == null);
            }

            foreach (var laser in allLasers)
            {
                if (laser == null) continue;

                LineRenderer line = laser.Line;
                bool crossed = false;

                if (line != null && line.enabled && line.positionCount >= 2 && laser.activated && !laser.tempOff
                    && laser.currentForward != Vector3.zero && PortalPhysics.AnyCrossing(line.GetPosition(0), laser.currentForward, 200f))
                {
                    laserSegments.Clear();
                    PortalPhysics.Trace(line.GetPosition(0), laser.currentForward, out _, 200f, laser.layer, laserSegments);

                    if (laserSegments.Count > 1)
                    {
                        crossed = true;
                        overriddenLasers.Add(laser);
                        line.SetPosition(1, laserSegments[0].end);

                        if (!laserExtraLines.TryGetValue(laser, out LineRenderer extra) || extra == null)
                        {
                            GameObject go = new GameObject("WorldPortalLaserLine");
                            go.transform.SetParent(transform, false);
                            extra = go.AddComponent<LineRenderer>();
                            extra.useWorldSpace = true;
                            extra.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                            extra.receiveShadows = false;
                            laserExtraLines[laser] = extra;
                        }

                        extra.gameObject.layer = line.gameObject.layer;
                        extra.sharedMaterial = line.sharedMaterial;
                        extra.startWidth = line.startWidth;
                        extra.endWidth = line.endWidth;
                        extra.colorGradient = line.colorGradient;
                        extra.textureMode = line.textureMode;
                        extra.alignment = line.alignment;
                        extra.numCapVertices = line.numCapVertices;
                        extra.positionCount = 2;
                        extra.SetPosition(0, laserSegments[1].start);
                        extra.SetPosition(1, laserSegments[1].end);
                        extra.enabled = true;
                    }
                }

                if (!crossed)
                {
                    // It stopped going through a portal: put the real end point back (the game only rewrites it when it changes).
                    if (overriddenLasers.Remove(laser) && line != null && line.positionCount >= 2) line.SetPosition(1, laserHitPointRef(laser));
                    if (laserExtraLines.TryGetValue(laser, out LineRenderer unused) && unused != null) unused.enabled = false;
                }
            }
        }

        static readonly AccessTools.FieldRef<LightLaserController, LineRenderer> beamLineRef = AccessTools.FieldRefAccess<LightLaserController, LineRenderer>("Line");
        static readonly AccessTools.FieldRef<LightLaserController, List<Vector3>> beamPointsRef = AccessTools.FieldRefAccess<LightLaserController, List<Vector3>>("laserHitPoints");
        static readonly AccessTools.FieldRef<LightLaserController, List<Vector3>> beamDirectionsRef = AccessTools.FieldRefAccess<LightLaserController, List<Vector3>>("hitNormals");

        LightLaserController[] allBeams = new LightLaserController[0];
        float nextBeamScan;
        readonly Dictionary<LightLaserController, List<LineRenderer>> beamExtraLines = new Dictionary<LightLaserController, List<LineRenderer>>();
        readonly List<List<Vector3>> beamRuns = new List<List<Vector3>>();
        readonly List<(Vector3 start, Vector3 end)> beamSegments = new List<(Vector3, Vector3)>();

        /// <summary>
        /// Power beams (the big light lasers with mirrors): their rays already go through portals (see PortalRaycastPatch), so mirrors and receivers
        /// on the other side work. The game draws the whole path as ONE polyline from its hit points, which would cross the level in a straight line
        /// to the exit side, so the path is rebuilt here and split into one line per piece between portals.
        /// </summary>
        void UpdatePowerBeams()
        {
            if (Time.unscaledTime >= nextBeamScan)
            {
                nextBeamScan = Time.unscaledTime + 1f;
                allBeams = FindObjectsOfType<LightLaserController>();

                var gone = new List<LightLaserController>();
                foreach (var pair in beamExtraLines) if (pair.Key == null) gone.Add(pair.Key);
                foreach (var key in gone)
                {
                    foreach (var extra in beamExtraLines[key]) if (extra != null) Destroy(extra.gameObject);
                    beamExtraLines.Remove(key);
                }
            }

            foreach (var beam in allBeams)
            {
                if (beam == null || !beam.activated) continue;

                LineRenderer line = beamLineRef(beam);
                List<Vector3> points = beamPointsRef(beam);
                List<Vector3> directions = beamDirectionsRef(beam);
                if (line == null || points == null || directions == null || points.Count < 2) continue;

                // Leg i goes from points[i], in direction directions[i], to points[i + 1].
                beamRuns.Clear();
                var run = new List<Vector3> { points[0] };
                bool crossed = false;

                for (int i = 0; i < points.Count - 1 && i < directions.Count; i++)
                {
                    if (PortalPhysics.AnyCrossing(points[i], directions[i], 2000f))
                    {
                        beamSegments.Clear();
                        PortalPhysics.Trace(points[i], directions[i], out _, 2000f, beam.m_layer, beamSegments);

                        if (beamSegments.Count > 1)
                        {
                            crossed = true;
                            for (int k = 0; k < beamSegments.Count; k++)
                            {
                                if (k > 0)
                                {
                                    beamRuns.Add(run);
                                    run = new List<Vector3> { beamSegments[k].start };
                                }
                                // The very last piece ends at the game's own hit point (same thing, keeps mirrors/particles in sync).
                                run.Add(k == beamSegments.Count - 1 ? points[i + 1] : beamSegments[k].end);
                            }
                            continue;
                        }
                    }

                    run.Add(points[i + 1]);
                }
                beamRuns.Add(run);

                if (!crossed)
                {
                    if (beamExtraLines.TryGetValue(beam, out var unused)) foreach (var l in unused) if (l != null) l.enabled = false;
                    continue; // The game's own line is right.
                }

                ApplyRun(line, beamRuns[0]);

                if (!beamExtraLines.TryGetValue(beam, out var extras)) beamExtraLines[beam] = extras = new List<LineRenderer>();
                for (int r = 1; r < beamRuns.Count; r++)
                {
                    if (extras.Count < r)
                    {
                        GameObject go = new GameObject("WorldPortalBeamLine");
                        go.transform.SetParent(transform, false);
                        LineRenderer extra = go.AddComponent<LineRenderer>();
                        extra.useWorldSpace = true;
                        extra.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                        extra.receiveShadows = false;
                        extras.Add(extra);
                    }

                    LineRenderer extraLine = extras[r - 1];
                    if (extraLine == null) continue;
                    extraLine.gameObject.layer = line.gameObject.layer;
                    extraLine.sharedMaterial = line.sharedMaterial;
                    extraLine.startWidth = line.startWidth;
                    extraLine.endWidth = line.endWidth;
                    extraLine.widthCurve = line.widthCurve;
                    extraLine.colorGradient = line.colorGradient;
                    extraLine.textureMode = line.textureMode;
                    extraLine.alignment = line.alignment;
                    extraLine.numCapVertices = line.numCapVertices;
                    extraLine.numCornerVertices = line.numCornerVertices;
                    ApplyRun(extraLine, beamRuns[r]);
                    extraLine.enabled = true;
                }
                for (int r = beamRuns.Count; r <= extras.Count; r++)
                    if (extras[r - 1] != null) extras[r - 1].enabled = false;
            }
        }

        static void ApplyRun(LineRenderer line, List<Vector3> run)
        {
            line.positionCount = run.Count;
            for (int i = 0; i < run.Count; i++) line.SetPosition(i, run[i]);
        }

        readonly Dictionary<Light, Light> lightClones = new Dictionary<Light, Light>();

        /// <summary>
        /// The flashlight only lights what the real beam reaches, so what's seen through a portal stayed dark. When the beam points at a portal opening,
        /// a copy of the light is placed where the beam comes out of the exit portal, so it keeps going on the other side (in both directions).
        /// </summary>
        void UpdateFlashlightClones()
        {
            FlashlightController flashlight = FlashlightController.Instance;
            if (flashlight == null)
            {
                foreach (var clone in lightClones.Values) if (clone != null) clone.enabled = false;
                return;
            }

            UpdateLightClone(flashlight.m_dynamicFlashlight);
            UpdateLightClone(flashlight.m_dynamicSecondaryLight);
        }

        void UpdateLightClone(Light source)
        {
            if (source == null) return;

            lightClones.TryGetValue(source, out Light clone);

            WorldPortal best = null;
            float bestDistance = float.MaxValue;
            float bestMaxAngle = 0f;

            bool throughAlready = false;

            if (source.enabled && source.gameObject.activeInHierarchy && source.intensity > 0.01f && source.type == LightType.Spot)
            {
                Vector3 position = source.transform.position;
                Vector3 forward = source.transform.forward;

                // The light itself already went through (the player is right at the portal): the whole beam is on the other side.
                foreach (var portal in WorldPortal.All)
                {
                    if (!portal.portalEnabled || portal.linked == null || !portal.linked.portalEnabled) continue;
                    if (!portal.IsPartlyThrough(position)) continue;

                    best = portal;
                    throughAlready = true;
                    break;
                }

                if (!throughAlready)
                foreach (var portal in WorldPortal.All)
                {
                    if (!portal.portalEnabled || portal.linked == null || !portal.linked.portalEnabled) continue;
                    if (Vector3.Dot(portal.Normal, position - portal.transform.position) <= 0f) continue; // Only from the front.

                    // Does the beam reach any part of the opening? (center, corners and edge middles)
                    bool reached = false;
                    float maxAngle = 0f;
                    for (int ix = -1; ix <= 1; ix++)
                    {
                        for (int iy = -1; iy <= 1; iy++)
                        {
                            Vector3 to = portal.transform.TransformPoint(new Vector3(ix * 0.5f, iy * 0.5f, 0f)) - position;
                            float angle = Vector3.Angle(forward, to);
                            maxAngle = Mathf.Max(maxAngle, angle);
                            if (to.magnitude < source.range && angle < source.spotAngle * 0.5f) reached = true;
                        }
                    }
                    if (!reached) continue;

                    float distance = Vector3.Distance(position, portal.transform.position);
                    if (distance < bestDistance)
                    {
                        best = portal;
                        bestDistance = distance;
                        bestMaxAngle = maxAngle;
                    }
                }
            }

            if (best == null)
            {
                if (clone != null) clone.enabled = false;
                return;
            }

            if (clone == null)
            {
                GameObject go = new GameObject("WorldPortalLight");
                go.transform.SetParent(transform, false);
                clone = go.AddComponent<Light>();
                lightClones[source] = clone;
            }

            Matrix4x4 map = best.linked.UnitMatrix * Flip * best.UnitMatrix.inverse;
            Quaternion delta = best.linked.transform.rotation * Quaternion.Euler(0f, 180f, 0f) * Quaternion.Inverse(best.transform.rotation);
            clone.transform.SetPositionAndRotation(map.MultiplyPoint3x4(source.transform.position), delta * source.transform.rotation);

            clone.type = LightType.Spot;
            clone.color = source.color;
            clone.intensity = source.intensity;
            clone.cookie = source.cookie;
            clone.cullingMask = source.cullingMask;
            clone.renderMode = source.renderMode;
            clone.bounceIntensity = 0f;
            clone.shadows = LightShadows.None;
            // The part of the beam that's left after reaching the portal, and no wider than needed to cover the opening, so the light doesn't spill
            // around it (the exit wall isn't a shadow caster for this copy).
            clone.range = throughAlready ? source.range : Mathf.Max(0.5f, source.range - bestDistance);
            clone.spotAngle = throughAlready ? source.spotAngle : Mathf.Min(source.spotAngle, bestMaxAngle * 2f + 4f);
            clone.enabled = true;
        }
        #endregion

        // Private state of the game's player controller (Controls.Update): it smooths the look rotation with SmoothDampAngle, which keeps a velocity
        // between frames, and it feeds (yaw - previousYaw) into the taser's sway. After a teleport both have to be reset, or the camera keeps turning for
        // a few frames and the taser swings wildly.
        static readonly AccessTools.FieldRef<Controls, Vector3> playerRotationRef = AccessTools.FieldRefAccess<Controls, Vector3>("m_currentPlayerRotationRef");
        static readonly AccessTools.FieldRef<Controls, Vector3> playerYRotationRef = AccessTools.FieldRefAccess<Controls, Vector3>("m_currentPlayerYRotationRef");
        static readonly AccessTools.FieldRef<Controls, float> previousYawRef = AccessTools.FieldRefAccess<Controls, float>("previousYaw");
        static readonly AccessTools.FieldRef<Controls, float> previousPitchRef = AccessTools.FieldRefAccess<Controls, float>("previousPitch");

        void TeleportPlayer(Controls ctrl, WorldPortal from, WorldPortal to)
        {
            Matrix4x4 map = to.UnitMatrix * Flip * from.UnitMatrix.inverse;
            Quaternion delta = to.transform.rotation * Quaternion.Euler(0f, 180f, 0f) * Quaternion.Inverse(from.transform.rotation);

            Transform body = ctrl.transform;
            Vector3 center = ctrl.character.bounds.center;
            float centerHeightOverFeet = center.y - body.position.y;

            Vector3 newCenter = map.MultiplyPoint3x4(center);
            Vector3 newPos = new Vector3(newCenter.x, newCenter.y - centerHeightOverFeet, newCenter.z);
            Vector3 newForward = delta * ctrl.envCamera.transform.forward;

            // The game's own teleport (it also moves the zero-g rigidbody), with the character controller off so it doesn't fight the move.
            ctrl.character.enabled = false;
            ctrl.TeleportPlayerToPosition(newPos);
            ctrl.character.enabled = true;

            // Look direction: the body stays upright, only yaw/pitch change (like Portal does for vertical portals). Set exactly what Controls.Update sets.
            Vector3 euler = Quaternion.LookRotation(newForward, Vector3.up).eulerAngles;
            ctrl.Angle = new Vector2(euler.y, euler.x);
            ctrl.m_CurrentYaw = ctrl.m_Yaw;
            ctrl.m_CurrentPitch = ctrl.m_Pitch;
            body.eulerAngles = new Vector3(body.eulerAngles.x, ctrl.m_Yaw, body.eulerAngles.z);
            ctrl.gameCamera.transform.localEulerAngles = new Vector3(-ctrl.m_Pitch, 0f, 0f);

            playerRotationRef(ctrl) = Vector3.zero;
            playerYRotationRef(ctrl) = Vector3.zero;
            previousYawRef(ctrl) = ctrl.m_Yaw;
            previousPitchRef(ctrl) = ctrl.m_Pitch;

            // Keep the momentum.
            ctrl.m_jumpingMovement = delta * ctrl.m_jumpingMovement;
            ctrl.m_gravityMovement = delta * ctrl.m_gravityMovement;
            ctrl.m_walkingMovement = delta * ctrl.m_walkingMovement;
            ctrl.m_jetpackMovement = delta * ctrl.m_jetpackMovement;
            ctrl.m_hoverMovement = delta * ctrl.m_hoverMovement;
            ctrl.m_movingPlatformMomentumMovement = delta * ctrl.m_movingPlatformMomentumMovement;

            // The flashlight follows the camera with smoothing, so right after the jump it'd still be at the old place/rotation and slide to the new
            // one over a few frames (the lit half / dark half flicker when going through quickly).
            FlashlightController flashlight = FlashlightController.Instance;
            if (flashlight != null) flashlight.SnapToViewInstantly();

            // Don't let the old exit zone keep ignoring walls from the wrong side.
            from.RestorePlayerCollisions();
            Physics.SyncTransforms();
        }

        void FixedUpdate()
        {
            physicsStep++;
            if (WorldPortal.All.Count == 0)
            {
                ReleaseAllBodies();
                return;
            }

            foreach (var portal in WorldPortal.All.ToArray())
            {
                if (!portal.portalEnabled || portal.linked == null || !portal.linked.portalEnabled) continue;

                Vector2 size = portal.Size;
                Vector3 halfExtents = new Vector3(size.x * 0.5f + 0.3f, size.y * 0.5f, 1.2f);
                foreach (var col in Physics.OverlapBox(portal.transform.position, halfExtents, portal.transform.rotation, ~0, QueryTriggerInteraction.Ignore))
                {
                    Rigidbody rb = col.attachedRigidbody;
                    if (rb == null || rb.isKinematic) continue;
                    if (Controls.Instance != null && rb == Controls.Instance.GetRigidbody()) continue;

                    var key = (portal, rb);
                    if (!bodyTravellers.TryGetValue(key, out var traveller))
                    {
                        traveller = new BodyTraveller { body = rb, lastSide = Vector3.Dot(portal.Normal, rb.worldCenterOfMass - portal.transform.position) };
                        bodyTravellers.Add(key, traveller);
                        // One-sided: a body behind the portal is just against a wall.
                        if (traveller.lastSide > 0f) IgnoreWallFor(portal, traveller);
                    }
                    traveller.lastSeenStep = physicsStep;

                    float side = Vector3.Dot(portal.Normal, rb.worldCenterOfMass - portal.transform.position);
                    if (traveller.lastSide > 0f && side <= 0f)
                    {
                        Vector3 local = portal.transform.InverseTransformPoint(rb.worldCenterOfMass);
                        if (Mathf.Abs(local.x) <= 0.5f && Mathf.Abs(local.y) <= 0.5f)
                        {
                            TeleportBody(rb, portal, portal.linked);
                            traveller.lastSide = float.NaN;
                            continue;
                        }
                    }
                    traveller.lastSide = side;
                }
            }

            // Forget the bodies that left the zone and give their collisions back.
            List<(WorldPortal, Rigidbody)> toRemove = null;
            foreach (var pair in bodyTravellers)
            {
                if (pair.Value.lastSeenStep == physicsStep) continue;
                (toRemove ??= new List<(WorldPortal, Rigidbody)>()).Add(pair.Key);
            }
            if (toRemove != null)
            {
                foreach (var key in toRemove)
                {
                    RestoreWallFor(bodyTravellers[key]);
                    bodyTravellers.Remove(key);
                }
            }
        }

        void IgnoreWallFor(WorldPortal portal, BodyTraveller traveller)
        {
            if (traveller.body == null) return;

            Collider[] walls = portal.GetOpeningColliders();
            Collider[] mine = traveller.body.GetComponentsInChildren<Collider>();

            foreach (var wall in walls)
            {
                if (wall.attachedRigidbody != null || wall.transform.IsChildOf(portal.transform)) continue;
                foreach (var m in mine)
                {
                    if (m == null || m.isTrigger) continue;
                    Physics.IgnoreCollision(m, wall, true);
                    traveller.ignored.Add((m, wall));
                }
            }
        }

        static void RestoreWallFor(BodyTraveller traveller)
        {
            foreach (var (mine, wall) in traveller.ignored)
            {
                if (mine != null && wall != null) Physics.IgnoreCollision(mine, wall, false);
            }
            traveller.ignored.Clear();
        }

        void ReleaseAllBodies()
        {
            foreach (var traveller in bodyTravellers.Values) RestoreWallFor(traveller);
            bodyTravellers.Clear();
        }

        static void TeleportBody(Rigidbody rb, WorldPortal from, WorldPortal to)
        {
            Matrix4x4 map = to.UnitMatrix * Flip * from.UnitMatrix.inverse;
            Quaternion delta = to.transform.rotation * Quaternion.Euler(0f, 180f, 0f) * Quaternion.Inverse(from.transform.rotation);

            Vector3 newPos = map.MultiplyPoint3x4(rb.position);
            Quaternion newRot = delta * rb.rotation;
            Vector3 vel = delta * rb.linearVelocity;
            Vector3 angVel = delta * rb.angularVelocity;

            rb.position = newPos;
            rb.rotation = newRot;
            rb.transform.SetPositionAndRotation(newPos, newRot);
            rb.linearVelocity = vel;
            rb.angularVelocity = angVel;
        }
        #endregion
    }
}
