using FS_LevelEditor.Editor;
using UnityEngine;
using InitialState = FS_LevelEditor.LE_Door.InitialState;
using InitialStateAuto = FS_LevelEditor.LE_Door.InitialStateAuto;

namespace FS_LevelEditor
{
    internal class LE_Shaft_Door : LE_Object
    {
        const string DoorParts = "Mesh_V2/portev2/door_V2_parts/partsHolder";

        static readonly string[] CyanPartPaths =
        {
            DoorParts + "/onParts/OnTopPart/onPart1Cyan",
            DoorParts + "/onParts/OnBottomPart/onPart2Cyan",
            DoorParts + "/onParts/OnLeftPart/onPart1Cyan",
            DoorParts + "/onParts/OnRightPart/onPart1Cyan"
        };
        static readonly string[] RedPartPaths =
        {
            DoorParts + "/onParts/OnTopPart/onPart1Red",
            DoorParts + "/onParts/OnBottomPart/onPart2Red",
            DoorParts + "/onParts/OnLeftPart/onPart1Red",
            DoorParts + "/onParts/OnRightPart/onPart1Red"
        };
        static readonly string[] OffPartPaths =
        {
            DoorParts + "/offParts/offPart1_top",
            DoorParts + "/offParts/offPart1_top2",
            DoorParts + "/offParts/offPart2_bottom1",
            DoorParts + "/offParts/offPart2_bottom2"
        };
        static readonly string[] FramePaths =
        {
            "Mesh_V2/portev2/cadrefull_oneSide",
            "Mesh_V2/portev2/cadrefull_SecondSide"
        };
        static readonly string[] FrameColliderNames = { "TopCollider", "BottomCollider", "LeftCollider", "RightCollider" };

        PorteScript doorScript;
        GameObject[] cyanParts;
        GameObject[] redParts;

        void Awake()
        {
            cyanParts = new GameObject[CyanPartPaths.Length];
            redParts = new GameObject[RedPartPaths.Length];
            for (int i = 0; i < CyanPartPaths.Length; i++)
            {
                cyanParts[i] = gameObject.GetChildAt("Content/" + CyanPartPaths[i]);
                redParts[i] = gameObject.GetChildAt("Content/" + RedPartPaths[i]);
            }
        }

        public static Dictionary<string, object> GetDefaultProperties()
        {
            return new Dictionary<string, object>()
            {
                { "IsAuto", false },
                { "InitialState", InitialState.CLOSED },
                { "InitialStateAuto", InitialStateAuto.LOCKED }
            };
        }

        public override void OnInstantiated(LEScene scene)
        {
            if (scene == LEScene.Editor)
            {
                UpdateMeshInEditorAutomatically();
            }

            base.OnInstantiated(scene);
        }

        public override void ObjectStart(LEScene scene)
        {
            if (scene == LEScene.Playmode)
            {
                gameObject.GetChildAt("Content/ActivateTrigger").SetActive(GetProperty<bool>("IsAuto"));

                if (GetProperty<bool>("IsAuto"))
                {
                    if (GetProperty<InitialStateAuto>("InitialStateAuto") == InitialStateAuto.LOCKED)
                    {
                        doorScript.SetAllowOpen(false);
                        doorScript.Invoke("SetToRedColor", 0.1f);
                    }
                }
                else if (GetProperty<InitialState>("InitialState") == InitialState.OPEN)
                {
                    doorScript.Open();
                }
            }

            base.ObjectStart(scene);
        }

        public override void InitComponent()
        {
            GameObject content = gameObject.GetChild("Content");
            content.SetActive(false);

            Animation animation = content.GetChildAt("Mesh_V2").GetComponent<Animation>();

            var colliders = new List<Collider>();
            foreach (string path in OffPartPaths)
                colliders.AddRange(content.GetChildAt(path).GetComponents<Collider>());
            foreach (string path in CyanPartPaths)
                colliders.AddRange(content.GetChildAt(path).GetComponents<Collider>());
            foreach (string path in RedPartPaths)
                colliders.AddRange(content.GetChildAt(path).GetComponents<Collider>());
            colliders.AddRange(content.GetChildAt("Mesh_V2/PhysicsSimplifiedCollider").GetComponents<Collider>());

            doorScript = content.AddComponent<PorteScript>();
            doorScript.isImportant = true;
            doorScript.activationTrigger = content.GetChild("ActivateTrigger").transform;
            doorScript.activationTriggerCollider = content.GetChild("ActivateTrigger").GetComponent<BoxCollider>();
            doorScript.allCollidersExceptInstant = colliders.ToArray();
            doorScript.allowOpen = true;
            doorScript.animationSpeed = 1.5f;
            doorScript.speedrunModeMultiplier = 2f;
            doorScript.BlocSwitchs = new GameObject[0];
            doorScript.closeSound = t_doorV2.closeSound;
            doorScript.openSound = t_doorV2.openSound;
            doorScript.defaultIsRed = false;
            doorScript.defaultTriggerState = true;
            doorScript.doorEditorState = false;
            doorScript.doorMesh = content.GetChild("Mesh").transform;
            doorScript.doorMeshV2 = content.GetChild("Mesh_V2").transform;
            doorScript.forceTeleportGO_MeshV2 = content.GetChildAt("Mesh_V2/ForceTeleport_Holder/ForceTeleport_Vent");
            doorScript.instantCollider = gameObject.GetChild("InstantCollider").GetComponent<BoxCollider>();
            doorScript.isRed = false;
            doorScript.isSkinV2 = true;
            doorScript.lockingBarsMeshes = new List<MeshFilter>();
            doorScript.lockingDeviceIsLocked = true;
            doorScript.m_animation_v2 = animation;
            doorScript.m_animationToUse = animation;
            doorScript.m_audioSource = content.GetComponent<AudioSource>();
            doorScript.m_audioSource.outputAudioMixerGroup = t_doorV2.m_audioSource.outputAudioMixerGroup;
            doorScript.m_greenRenderers = new List<GameObject>();
            doorScript.m_redRenderers = new List<GameObject>();
            for (int i = 0; i < CyanPartPaths.Length; i++)
            {
                doorScript.m_greenRenderers.Add(content.GetChildAt(CyanPartPaths[i]));
                doorScript.m_redRenderers.Add(content.GetChildAt(RedPartPaths[i]));
            }
            doorScript.m_onClose = new UnityEngine.Events.UnityEvent();
            doorScript.m_onLock = new UnityEngine.Events.UnityEvent();
            doorScript.m_onOpen = new UnityEngine.Events.UnityEvent();
            doorScript.m_onUnlock = new UnityEngine.Events.UnityEvent();
            doorScript.m_switchList = new InterrupteurController[0];
            doorScript.open = false;
            doorScript.openAtStart = false;
            doorScript.portal = content.GetChildAt("Mesh/porte1").GetComponent<OcclusionPortal>();

            ForceTeleport teleport = doorScript.forceTeleportGO_MeshV2.AddComponent<ForceTeleport>();
            teleport.considerPlayer = false;
            teleport.considerCubes = false;
            teleport.considerCubesZeroG = true;
            teleport.considerBooks = true;
            teleport.considerEncKeys = true;
            teleport.considerPowerCores = true;
            teleport.considerTablets = true;
            teleport.LocalXAxisOnly = true;
            teleport.takeClosest = true;
            teleport.teleportPoints = new List<Transform>();
            teleport.teleportPoints.Add(content.GetChildAt("Mesh_V2/TeleportPoint1_Inside").transform);
            teleport.teleportPoints.Add(content.GetChildAt("Mesh_V2/TeleportPoint2_Outside").transform);
            teleport.teleportX = true;
            teleport.teleportY = true;
            teleport.teleportZ = true;
            teleport.useListOfPoints = true;

            content.tag = "ShaftDoor";
            teleport.gameObject.layer = LayerMask.NameToLayer("Ignore Raycast");
            doorScript.activationTrigger.tag = "ActivateTrigger";
            doorScript.activationTrigger.gameObject.layer = LayerMask.NameToLayer("Ignore Raycast");
            doorScript.instantCollider.gameObject.layer = LayerMask.NameToLayer("PlayerCollisionOnly");
            content.GetChildAt("Mesh_V2/PhysicsSimplifiedCollider").layer = LayerMask.NameToLayer("ActiveElement");
            foreach (string framePath in FramePaths)
            {
                GameObject frame = content.GetChildAt(framePath);
                frame.layer = LayerMask.NameToLayer("AllExceptPlayer");
                foreach (string colliderName in FrameColliderNames)
                    frame.GetChildAt("OtherCollision/" + colliderName).layer = LayerMask.NameToLayer("PlayerCollisionOnly");
            }

            content.SetActive(true);

            initialized = true;
        }

        public override bool SetProperty(string name, object value)
        {
            if (name == "IsAuto")
            {
                if (value is bool)
                {
                    properties["IsAuto"] = (bool)value;
                    UpdateMeshInEditorAutomatically();
                }
            }
            else if (name == "InitialState")
            {
                if (value is int)
                {
                    properties["InitialState"] = (InitialState)value;
                    UpdateMeshInEditorAutomatically();
                    return true;
                }
                else if (value is InitialState)
                {
                    properties["InitialState"] = value;
                    UpdateMeshInEditorAutomatically();
                    return true;
                }
            }
            else if (name == "InitialStateAuto")
            {
                if (value is int)
                {
                    properties["InitialStateAuto"] = (InitialStateAuto)value;
                    UpdateMeshInEditorAutomatically();
                    return true;
                }
                else if (value is InitialStateAuto)
                {
                    properties["InitialStateAuto"] = value;
                    UpdateMeshInEditorAutomatically();
                    return true;
                }
            }

            return base.SetProperty(name, value);
        }

        public override bool TriggerAction(string actionName)
        {
            if (actionName == "Activate")
            {
                if (GetProperty<bool>("IsAuto"))
                {
                    doorScript.SetAllowOpen(true);
                    doorScript.SetToGreenColor();
                }
                else
                {
                    doorScript.Open();
                }
                return true;
            }
            else if (actionName == "Deactivate")
            {
                if (GetProperty<bool>("IsAuto"))
                {
                    doorScript.SetAllowOpen(false);
                    doorScript.SetToRedColor();
                    if (doorScript.open) doorScript.Close();
                }
                else
                {
                    doorScript.Close();
                }
                return true;
            }
            else if (actionName == "InvertState")
            {
                bool isActive = GetProperty<bool>("IsAuto") ? doorScript.allowOpen : doorScript.open;
                TriggerAction(isActive ? "Deactivate" : "Activate");
                return true;
            }
            else if (actionName == "CloseFast")
            {
                if (GetProperty<bool>("IsAuto"))
                {
                    doorScript.SetAllowOpen(false);
                    doorScript.SetToRedColor();
                }
                doorScript.CloseFast();
            }

            return base.TriggerAction(actionName);
        }

        void UpdateMeshInEditorAutomatically()
        {
            if (!EditorController.Instance) return;

            bool open = GetProperty<bool>("IsAuto")
                ? GetProperty<InitialStateAuto>("InitialStateAuto") == InitialStateAuto.UNLOCKED
                : GetProperty<InitialState>("InitialState") == InitialState.OPEN;

            for (int i = 0; i < cyanParts.Length; i++)
            {
                cyanParts[i].SetActive(open);
                redParts[i].SetActive(!open);
            }
        }
    }
}
