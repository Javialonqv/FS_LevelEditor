using FS_LevelEditor.Editor;
using FS_LevelEditor.Playmode;
using HarmonyLib;
using UnityEngine;

namespace FS_LevelEditor
{

    public class LE_Moving_Platform : LE_Object
    {
        public MovingPlatformController script;
        bool isFakeActivated = false;
        bool objectStarted = false;
        bool? activationRequestedBeforeStart = null;

        void Awake()
        {
            if (EditorController.Instance)
            {
                // Even thought MP RigidBody doesn't affect us in editor (in gravity), it causes a visual bug where the Content obj is misplaced.
                // PD: Repeat after me, I HATE PHYSICS. - Jav.
                Destroy(gameObject.GetChild("Content").GetComponent<Rigidbody>());
            }
        }

        public static Dictionary<string, object> GetDefaultProperties()
        {
            return new Dictionary<string, object>()
            {
                { "ActivateOnStart", true }
            };
        }

        public override void OnInstantiated(LEScene scene)
        {
            if (scene == LEScene.Editor)
            {
                // Set the platform active or not.
                SetMeshOnEditor((bool)GetProperty("ActivateOnStart"));
            }

            base.OnInstantiated(scene);
        }
        public override void ObjectStart(LEScene scene)
        {
            if (scene == LEScene.Playmode)
            {
                // Deceleration set to -1 will disable it completely.
                // Do this on ObjectStart 'cause MPs seem to be reseting it on start or something, idk. - Jav.
                script.decelerationStartDistance = -1f;

                // The MP is moved by the global waypoint system (the whole object is moved), the game's MP script only handles the on/off look.
                if (waypointSupport.targetWaypointsData.Count > 0)
                {
                    // Remove the RigidBody because it causes problems.
                    Destroy(contentObject.GetComponent<Rigidbody>());
                }
            }

            base.ObjectStart(scene);

            if (scene == LEScene.Playmode)
            {
                objectStarted = true;

                // The initial movement is up to the global "Move At Start" option (the platform only looks "on" while moving).
                if (GetProperty<bool>("ActivateOnStart") && !activationRequestedBeforeStart.HasValue) ActivateMP(true, false);

                if (activationRequestedBeforeStart.HasValue)
                {
                    bool requested = activationRequestedBeforeStart.Value;
                    activationRequestedBeforeStart = null;
                    ActivateMP(requested);
                }
            }
        }

        public override void InitComponent()
        {
            GameObject content = gameObject.GetChild("Content");

            script = content.AddComponent<MovingPlatformController>();
            script.accelerationDuration = 0f;
            script.decelerationStartDistance = -1f;
            script.activated = false;
            script.activeDuringKine = true;
            script.additionalMeshFilters = new MeshFilter[0];
            script.alwaysUseLinearJumpMomentum = false;
            script.autoKillZoneEnabling = true;
            script.BlocSwitchs = new GameObject[0];
            script.controlScript = Controls.Instance;
            script.decelerationStartDistance = 1;
            script.hasOnMaterials = false;
            script.hitSound = t_movingPlatform.hitSound;
            script.isSmasher = false;
            script.m_objectsToMove = new List<GameObject>();
            script.maxVerticalJumpPositiveBoost = -1;
            script.moveSound = t_movingPlatform.moveSound;
            script.moveSound2 = t_movingPlatform.moveSound2;
            script.moveSoundLoop = t_movingPlatform.moveSoundLoop;
            script.moveSoundStop = t_movingPlatform.moveSoundStop;
            script.movingPlatform = true;
            script.movingSpeed = movingSpeed;
            script.offMesh = content.GetComponent<MeshRenderer>();
            script.onActivate = new UnityEngine.Events.UnityEvent();
            script.onDeactivate = new UnityEngine.Events.UnityEvent();
            script.onEveryStartMoving = new UnityEngine.Events.UnityEvent();
            script.onEveryStopMoving = new UnityEngine.Events.UnityEvent();
            script.onMesh = content.GetChild("OnMesh_MovingPlatform");
            script.platformCollider = content.GetComponent<BoxCollider>();
            script.playerOnThisPlatform = false;
            script.playMoveSound = true;
            script.pushPlayerSidesCollider = content.GetChild("PushPlayerTrigger").GetComponent<BoxCollider>();
            script.rb = content.GetComponent<Rigidbody>();
            script.revertIfMoving = false;
            script.speedrunModeMultiplier = 1;
            script.timerBeforeNextWaypoint = 0;
            script.useMeshSwap = false;
            script.verticalBoostMultiplier = 1;

            var scriptType = script.GetType();
            AccessTools.Field(scriptType, "accelerationMultiplier").SetValue(script, 1f);
            AccessTools.Field(scriptType, "allBlocSwitchesOn").SetValue(script, false);
            AccessTools.Field(scriptType, "audios").SetValue(script, content.GetComponents<AudioSource>());
            AccessTools.Field(scriptType, "cachedTransform").SetValue(script, content.transform);
            AccessTools.Field(scriptType, "canCallOnReachEvent").SetValue(script, false);
            AccessTools.Field(scriptType, "m_originalMovingSpeed").SetValue(script, movingSpeed);
            AccessTools.Field(scriptType, "rawUnitsPerSecond").SetValue(script, 3f);

            script.platformCollider.material = t_movingPlatform.platformCollider.material;

            script.GetComponents<AudioSource>()[0].outputAudioMixerGroup = t_movingPlatform.GetComponents<AudioSource>()[0].outputAudioMixerGroup;
            script.GetComponents<AudioSource>()[1].outputAudioMixerGroup = t_movingPlatform.GetComponents<AudioSource>()[1].outputAudioMixerGroup;

            // --------- SETUP TAGS & LAYERS ---------

            content.tag = "MovingPlatform";
            content.GetChild("PlayerLiftTrigger").tag = "MovingPlatform";
            content.GetChild("PlayerLiftTrigger").layer = LayerMask.NameToLayer("Ignore Raycast");
            content.GetChild("ObjectsMoveTrigger").tag = "ObjectsMoveTrigger";
            content.GetChild("ObjectsMoveTrigger").layer = LayerMask.NameToLayer("Ignore Raycast");
            script.pushPlayerSidesCollider.gameObject.tag = "PushPlayer";
            script.pushPlayerSidesCollider.gameObject.layer = LayerMask.NameToLayer("Ignore Raycast");

            initialized = true;
        }

        public override bool SetProperty(string name, object value)
        {
            if (name == "ActivateOnStart")
            {
                if (value is bool)
                {
                    if (EditorController.Instance != null) SetMeshOnEditor((bool)value);
                    properties["ActivateOnStart"] = (bool)value;
                    return true;
                }
            }

            return base.SetProperty(name, value);
        }
        public override bool TriggerAction(string actionName)
        {
            if (actionName == "Activate")
            {
                ActivateMP(true);
                return true;
            }
            else if (actionName == "Deactivate")
            {
                ActivateMP(false);
                return true;
            }
            else if (actionName == "InvertState")
            {
                // Check if the platform is currently active
                bool isActive;
                if (!objectStarted && PlayModeController.Instance) isActive = activationRequestedBeforeStart ?? GetProperty<bool>("ActivateOnStart");
                else isActive = isFakeActivated;
                if (isActive)
                {
                    TriggerAction("Deactivate");
                }
                else
                {
                    TriggerAction("Activate");
                }
                return true;
            }

            return base.TriggerAction(actionName);
        }

        /// <param name="activate">True to turn the platform on, false to turn it off.</param>
        /// <param name="affectMovement">If true, activating also (re)starts the waypoint movement and deactivating pauses it.</param>
        void ActivateMP(bool activate, bool affectMovement = true)
        {
            // Spawned (or activated) before its waypoints exist: they're set up in ObjectStart, which for objects that start disabled only runs on the next frame after spawning.
            if (!objectStarted && PlayModeController.Instance)
            {
                activationRequestedBeforeStart = activate;
                return;
            }

            // The global waypoint system moves the platform. The "on" look is only shown while it is moving (see OnWaypointMovementLeg...).
            isFakeActivated = activate;

            if (affectMovement && PlayModeController.Instance && waypointSupport && waypointSupport.targetWaypointsData.Count > 0)
            {
                if (activate)
                    waypointSupport.StartObjectMovement();
                else
                    waypointSupport.StopObjectMovement();
            }
        }

        // Like the game's MovingPlatformController: the platform looks "on" (and plays its sounds) only while it's moving, and "off" when it stops
        // (waits at a waypoint, Stop Here, or the final waypoint without looping back). Going straight to the next waypoint keeps it on.
        bool lookingMoving = false;

        public override void OnWaypointMovementLegStarted()
        {
            if (!PlayModeController.Instance || !script || lookingMoving) return;
            lookingMoving = true;

            script.SetOnMaterials();

            if (!script.playMoveSound) return;
            AudioSource[] audios = contentObject.GetComponents<AudioSource>();
            if (audios.Length > 0 && audios[0] && audios[0].isActiveAndEnabled && script.moveSound)
            {
                audios[0].Stop();
                audios[0].clip = script.moveSound;
                audios[0].loop = false;
                audios[0].Play();
            }
            script.PlayMoveLoopSound();
        }
        public override void OnWaypointMovementLegFinished(bool movementContinuesImmediately)
        {
            if (!PlayModeController.Instance || !script || movementContinuesImmediately || !lookingMoving) return;
            lookingMoving = false;

            script.SetOffMaterials();

            if (!script.playMoveSound) return;
            AudioSource[] audios = contentObject.GetComponents<AudioSource>();
            if (audios.Length > 1 && audios[1]) audios[1].Stop();
            if (audios.Length > 0 && audios[0] && audios[0].isActiveAndEnabled && script.moveSoundStop)
            {
                audios[0].Stop();
                audios[0].clip = script.moveSoundStop;
                audios[0].loop = false;
                audios[0].Play();
            }
        }

        void SetMeshOnEditor(bool isPlatformActive)
        {
            gameObject.GetChildAt("Content/OnMesh_MovingPlatform").SetActive(isPlatformActive);
        }
    }
}
