using FS_LevelEditor.Editor;
using FS_LevelEditor.Editor.UI;
using FS_LevelEditor.Playmode;
using HarmonyLib;
using System.Collections;
using UnityEngine;

namespace FS_LevelEditor
{
    // FUCK CHARP COMPILER FOR NOT LETTING ME MODIFY A STRUCT WHILE ITERATING A LIST!!!
    // Now I need to put this as a class!!!
    public class EditorLink
    {
        public LE_Event originalEvent;
        public LE_Object originalObject;
        public LineRenderer editorLinkRenderer;

        public EditorLink(LE_Event originalEvent, LE_Object originalObject, LineRenderer editorLinkRenderer)
        {
            this.originalEvent = originalEvent;
            this.originalObject = originalObject;
            this.editorLinkRenderer = editorLinkRenderer;
        }

        public void UpdateLinkPositions()
        {
            editorLinkRenderer.SetPosition(0, originalObject.transform.position);
            editorLinkRenderer.SetPosition(1, originalEvent.targetInstanceObject.transform.position);
        }
    }


    public class EventExecuter : MonoBehaviour
    {
        LE_Object originalObject;

        GameObject editorLinksParent;
        List<EditorLink> editorLinks = new();
        bool dontDisableLinksParentWhenCreating;

        string coroutinesID => $"EventExecuter_{originalObject.objectFullNameWithID}";

        void Awake()
        {
            originalObject = GetComponent<LE_Object>();

            CreateEditorLinksParent();
        }
        public void OnInstantiated(LEScene scene)
        {
            if (scene == LEScene.Editor)
            {
                CreateInEditorLinksToTargetObjects();
            }
            else if (scene == LEScene.Playmode)
            {
                RegisterAndLogicConnections();
            }
        }

        /// <summary>
        /// Registers all AND logic connections for this object's events.
        /// Called during playmode initialization to set up AND tracking.
        /// </summary>
        private void RegisterAndLogicConnections()
        {
            foreach (string eventKey in originalObject.GetAvailableEventsIDs())
            {
                var eventsList = originalObject.properties[eventKey] as List<LE_Event>;
                if (eventsList == null) continue;

                foreach (var @event in eventsList)
                {
                    if (!@event.useAndLogic || @event.targetObjType == null || !@event.IsValid) continue;

                    string actionType = AndLogicManager.GetActionTypeForEvent(@event);
                    if (string.IsNullOrEmpty(actionType)) continue;

                    string undoAction = AndLogicManager.GetUndoAction(actionType);
                    AndLogicManager.RegisterAndConnection(
                        originalObject,
                        eventKey,
                        @event.targetObjType,
                        @event.targetObjID,
                        actionType,
                        undoAction);
                }
            }
        }

        void Start()
        {
            ReValidateEditorLinks();
        }
        public void OnSelect()
        {
            ReValidateEditorLinks();
            editorLinksParent.SetActive(true);
            dontDisableLinksParentWhenCreating = true;
        }
        public void OnDeselect()
        {
            editorLinksParent.SetActive(false);
            dontDisableLinksParentWhenCreating = false;
        }

        public void CreateEditorLinksParent()
        {
            editorLinksParent = new GameObject("EditorLinks");
            editorLinksParent.transform.parent = transform;
            editorLinksParent.transform.localPosition = Vector3.zero;
        }
        public void CreateInEditorLinksToTargetObjects()
        {
            if (EditorController.Instance == null) return;

            if (editorLinksParent == null)
            {
                CreateEditorLinksParent();
            }
            else
            {
                editorLinksParent.DeleteAllChildren();
                editorLinks.Clear();
            }

            List<(LE_Object.ObjectType? objType, int objID)> alreadyLinkedObjects = new();

            foreach (string eventKey in originalObject.GetAvailableEventsIDs())
            {
                foreach (var @event in (List<LE_Event>)originalObject.properties[eventKey])
                {
                    // For optimization purposes, also don't create a link to an already linked object in another event,
                    // doesn't matter the event type (On Activated, On Deactivated...).
                    // ALSO, only create links for events that require a target object.
                    // UPDATE: CREATE links even for INVALID objects, what if the user adds an object and the event becomes valid?
                    var objData = (@event.targetObjType, @event.targetObjID);
                    if (alreadyLinkedObjects.Contains(objData) || !@event.IsNormalEventThatRequriesTargetObject()) continue;

                    GameObject linkObj = Instantiate(Core.LoadOtherObjectInBundle("EditorLine"), editorLinksParent.transform);
                    LineRenderer linkRender = linkObj.GetComponent<LineRenderer>();
                    linkRender.startColor = Color.cyan;
                    linkRender.endColor = Color.cyan;

                    alreadyLinkedObjects.Add(objData);
                    editorLinks.Add(new EditorLink(@event, originalObject, linkRender));
                }
            }

            if (!dontDisableLinksParentWhenCreating) editorLinksParent.SetActive(false);
        }
        public void UpdateEditorLinksPositions()
        {
            foreach (var editorLink in editorLinks)
            {
                if (editorLink.originalEvent.IsValid)
                {
                    editorLink.editorLinkRenderer.gameObject.SetActive(true);
                    editorLink.UpdateLinkPositions();
                }
                else
                {
                    editorLink.editorLinkRenderer.gameObject.SetActive(false);
                }
            }
        }
        public void ReValidateEditorLinks()
        {
            // We already know that these events ARE normal ones (they target a normal obj in the level) because we're using the EDITOR LINKS.
            foreach (var editorLink in editorLinks)
            {
                // Check if the event is REALLY valid, the event may NOT be valid, but if the player already added an object that mades
                // it valid, then, check that when the object is selected, to show the links.

                editorLink.originalEvent.VerifyNormalEventValidity(editorLink.originalEvent.targetObjType, editorLink.originalEvent.targetObjID, true);
            }
        }

        void Update()
        {
            if (editorLinksParent)
            {
                if (editorLinksParent.activeSelf && !EditorUIManager.IsCurrentUIContext(EditorUIContext.EVENTS_PANEL) &&
                    !EditorUIManager.IsCurrentUIContext(EditorUIContext.SELECTING_TARGET_OBJ))
                {
                    UpdateEditorLinksPositions();
                }
            }
        }

        void OnDestroy()
        {
            CoroutineUtils.StopAllCoroutines(coroutinesID);

            originalObject = null;
            editorLinksParent = null;
            editorLinks.Clear();
            editorLinks = null;
        }

        public void StopExecuting()
        {
            CoroutineUtils.StopAllCoroutines(coroutinesID);
        }

        /// <summary>
        /// Executes events without AND logic support (legacy method).
        /// </summary>
        public void ExecuteEvents(List<LE_Event> events)
        {
            CoroutineUtils.Start(ExecuteEventsInternal(events, null, true), coroutinesID);
        }

        /// <summary>
        /// Executes events with AND logic support.
        /// </summary>
        /// <param name="events">The list of events to execute.</param>
        /// <param name="eventListName">The name of the event list (e.g., "OnDrop", "OnRemove", "WhenActivatingEvents").</param>
        /// <param name="isActivating">True if this is an activating event (OnDrop, WhenActivating), false for deactivating (OnRemove, WhenDeactivating).</param>
        public void ExecuteEventsWithAndLogic(List<LE_Event> events, string eventListName, bool isActivating)
        {
            // To fix a bug where the user can request events to be executed when the object hasn't even been active once (Awake not called), make sure the target object variable is initialized correctly.
            if (!originalObject)
                originalObject = GetComponent<LE_Object>();

            CoroutineUtils.Start(ExecuteEventsInternal(events, eventListName, isActivating), coroutinesID);
        }

        private IEnumerator ExecuteEventsInternal(List<LE_Event> events, string eventListName, bool isActivating)
        {
            foreach (LE_Event @event in events)
            {
                if (!@event.IsValid)
                {
                    Logger.Warning($"Event of name \"{@event.eventName}\" is NOT valid! Type: {@event.targetObjType}. ID: {@event.targetObjID}." +
                        $"Text: \"{@event.targetObjName}\"");
                    continue;
                }

                // Handle AND logic if enabled and we have a valid event list name
                if (@event.useAndLogic && eventListName != null && @event.targetObjType != null)
                {
                    var (shouldExecute, action, isUndo) = AndLogicManager.CheckAndCondition(
                        originalObject,
                        eventListName,
                        @event,
                        isActivating);

                    if (!shouldExecute)
                    {
                        // AND condition not met or no state change, skip this event
                        continue;
                    }

                    // For AND logic events, we use the action returned by the manager
                    if (action != null)
                    {
                        // Execute the action (either the main action or undo action) on target object
                        LE_Object targetObj = PlayModeController.Instance.currentInstantiatedObjects.Find(
                            x => x.objectType == @event.targetObjType && x.objectID == @event.targetObjID);
                        if (targetObj != null)
                        {
                            if (@event.delay > 0 && !isUndo)
                            {
                                // Apply delay only for non-undo actions
                                CoroutineUtils.Start(ExecuteActionWithDelay(targetObj, action, @event.delay), coroutinesID);
                            }
                            else
                            {
                                targetObj.TriggerAction(action);
                            }
                        }
                        continue;
                    }
                }

                if (@event.isForWait) // Evaluate for wait events first.
                {
                    // Wait the designed time AND WAIT UNTIL IT FINISHES.
                    if (@event.waitTimeUnits == LE_Event.WaitTimeUnit.Seconds)
                        yield return new WaitForSeconds(@event.waitTime);
                    else
                        yield return new WaitForSeconds(@event.waitTime / 1000f);
                }
                else if (@event.delay > 0)
                {
                    // Execute with delay, but only this event, other events can continue executing without having to wait.
                    CoroutineUtils.Start(ExecuteEventWithDelay(@event, @event.delay), coroutinesID);
                }
                else
                {
                    // Execute the method directly, immediately.
                    ExecuteSingleEvent(@event);
                }
            }
        }

        private IEnumerator ExecuteActionWithDelay(LE_Object targetObj, string action, float delay)
        {
            yield return new WaitForSeconds(delay);
            targetObj.TriggerAction(action);
        }

        private IEnumerator ExecuteEventWithDelay(LE_Event @event, float delay)
        {
            yield return new WaitForSeconds(delay);
            ExecuteSingleEvent(@event);
        }

        private void ExecuteSingleEvent(LE_Event @event, bool onlyGlobalOptions = false)
        {
            if (@event.isForPlayer)
            {
                // Only one of these can be enabled, it's either Zero-G or Inverse Gravity.
                switch (@event.enableOrDisableZeroG)
                {
                    case LE_Event.PlayerSettingState.Enable:
                        if (!Controls.Instance.IsInZeroGravity()) Controls.Instance.EnableZeroGravityFromButton();
                        break;
                    case LE_Event.PlayerSettingState.Disable:
                        if (Controls.Instance.IsInZeroGravity()) Controls.Instance.DisableZeroGravityFromButton();
                        break;
                    case LE_Event.PlayerSettingState.Toggle:
                        if (Controls.Instance.IsInZeroGravity()) Controls.Instance.DisableZeroGravityFromButton();
                        else Controls.Instance.EnableZeroGravityFromButton();
                        break;
                }
                switch (@event.invertGravity)
                {
                    case LE_Event.PlayerSettingState.Enable:
                        PlayModeController.Instance.InvertPlayerGravity();
                        break;
                    case LE_Event.PlayerSettingState.Disable:
                        PlayModeController.Instance.InvertPlayerGravity();
                        break;
                    case LE_Event.PlayerSettingState.Toggle:
                        PlayModeController.Instance.InvertPlayerGravity();
                        break;
                }

                if (!@event.flashlightEnabled)
                    Controls.Instance.SetFlashlightNotAllowed();
                else
                    Controls.Instance.SetFlashlightAllowed();

                return;
            }
            if(@event.isForUpgrades)
            {
                PlaymodeUpgrades.ApplyUpgrades(@event.upgrades);
                return;
            }
            if (@event.isForTaser)
            {
                // Handle giving/taking the taser
                switch (@event.taserState)
                {
                    case LE_Event.TaserState.Give:
                        if (!(bool)AccessTools.Field(typeof(Controls), "gunActivated").GetValue(Controls.Instance))
                        {
                            Controls.Instance.ActivateWeapon();
                        }
                        break;

                    case LE_Event.TaserState.Take_Away:
                        if ((bool)AccessTools.Field(typeof(Controls), "gunActivated").GetValue(Controls.Instance))
                        {
                            Controls.Instance.DeactivateWeaponInstant();
                        }
                        break;
                }

                // Handle ammo changes (only if gun is activated)
                if ((bool)AccessTools.Field(typeof(Controls), "gunActivated").GetValue(Controls.Instance))
                {
                    LE_Gun.isCurrentlyInfinite = @event.infiniteTaser;
                    if (@event.infiniteTaser)
                    {
                        GunController.Instance.SetTutorialMode(true);
                        GunController.Instance.RequestLaserOnNow();
                    }
                    else
                    {
                        GunController.Instance.SetTutorialMode(false);

                        if (@event.changeAmmo)
                        {
                            GunController.Instance.SetAmmos(@event.newAmmo);
                            if (@event.newAmmo > 0)
                            {
                                GunController.Instance.RequestLaserOnNow();
                            }
                        }
                    }
                }
                return;
            }
            if (@event.isForJetpack)
            {
                switch (@event.jetpackState)
                {
                    case LE_Event.JetpackState.Give:
                        Controls.Instance.ActivateJetPack(true, false);
                        break;
                    case LE_Event.JetpackState.Take_Away:
                        Controls.Instance.BreakJetPack();
                        InGameUIManager.Instance.StartCoroutine("HideFuelBarRoutine", 0f);
                        break;
                }
                return;
            }
            if (@event.isForObjective)
            {
                switch (@event.objectiveState)
                {
                    case LE_Event.ObjectiveState.Create:
                        PlayModeController.Instance.CreateObjective(@event.objectiveName);
                        break;

                    case LE_Event.ObjectiveState.Accomplish:
                        PlayModeController.Instance.AccomplishObjective(@event.objectiveName);
                        break;

                    case LE_Event.ObjectiveState.Fail:
                        PlayModeController.Instance.FailObjective(@event.objectiveName);
                        break;
                }
                return;
            }
            if (@event.isForMusic)
            {
                switch (@event.musicAction)
                {
                    case LE_Event.MusicAction.Play:
                        PlayModeController.Instance.SetupLevelMusic(@event.newMusicTrackID);
                        break;

                    case LE_Event.MusicAction.Stop:
                        PlayModeController.Instance.StopLevelMusic();
                        break;

                    case LE_Event.MusicAction.Do_Nothing:
                        break;
                }
                return;
            }
            if (@event.isForFog)
            {
                // The runtime copy of the global properties is the live state of the fog, the same one the Global Properties panel configured at the start.
                var props = PlayModeController.Instance.globalProperties;
                if (@event.fogChangeSettings)
                {
                    props["GlobalFogColor"] = @event.fogColor;
                    props["GlobalFogDensity"] = @event.fogDensity;
                    props["GlobalFogStartDistance"] = @event.fogStartDistance;
                    props["GlobalFogEndDistance"] = @event.fogEndDistance;
                }

                bool currentlyEnabled = LevelFog.IsEnabled(props);
                bool newState = @event.fogState switch
                {
                    LE_Event.FogState.Enable => true,
                    LE_Event.FogState.Disable => false,
                    LE_Event.FogState.Toggle => !currentlyEnabled,
                    _ => currentlyEnabled
                };
                props["GlobalFog"] = newState;

                // Apply() removes the fog when it's disabled, and updates it when it's enabled.
                if (@event.fogState != LE_Event.FogState.Do_Nothing || @event.fogChangeSettings) LevelFog.Apply(props);
                return;
            }
            if (@event.isForSnow)
            {
                switch (@event.snowState)
                {
                    case LE_Event.SnowState.Enable:
                        LevelSnow.SetEnabled(true);
                        break;
                    case LE_Event.SnowState.Disable:
                        LevelSnow.SetEnabled(false);
                        break;
                    case LE_Event.SnowState.Toggle:
                        LevelSnow.SetEnabled(!LevelSnow.IsRunning);
                        break;
                }
                return;
            }
            if (@event.isForRain)
            {
                switch (@event.rainState)
                {
                    case LE_Event.RainState.Enable:
                        LevelRain.SetEnabled(true);
                        break;
                    case LE_Event.RainState.Disable:
                        LevelRain.SetEnabled(false);
                        break;
                    case LE_Event.RainState.Toggle:
                        LevelRain.SetEnabled(!LevelRain.IsRunning);
                        break;
                }
                return;
            }
            if (@event.isForDeathY)
            {
                switch (@event.deathYAction)
                {
                    case LE_Event.DeathYAction.Change:
                        PlayModeController.Instance.globalProperties["DeathYLimit"] = @event.newDeathYLevel;
                        break;
                    case LE_Event.DeathYAction.Do_Nothing:
                        break;
                }
                return;
            }
            // Logic for wait events is on ExecuteEventsInternal().
            if (@event.isForGroup)
            {
                var objects = LE_Object.objectsPerGroup[@event.targetGroupID];

                bool allObjectsInGroupAreTheSame = @event.allObjectsInGroupAreTheSame;
                if (allObjectsInGroupAreTheSame)
                {
                    allObjectsInGroupAreTheSame = LE_Object.ObjectsAreOfTheSameType(objects); // Verify.
                    if (!allObjectsInGroupAreTheSame)
                    {
                        Logger.Warning($"The objects on the event \"{@event.eventName}\" are NOT of the same type {@event.sameObjectType}.");
                    }
                }

                foreach (var obj in objects)
                {
                    LE_Event newEvent = null;
                    if (allObjectsInGroupAreTheSame)
                        newEvent = new LE_Event(@event); // Copy all of the values from the main event, even object-specific ones.
                    else
                        newEvent = new LE_Event(); // Create a new one from scratch, assign the global values manually.

                    newEvent.targetObjType = obj.objectType;
                    newEvent.targetObjID = obj.objectID;
                    newEvent.isForGroup = false;

                    // Only setup global options values manually.
                    newEvent.spawn = @event.spawn;
                    newEvent.colliderState = @event.colliderState;
                    newEvent.invisibleMesh = @event.invisibleMesh;
                    newEvent.moveState = @event.moveState;
                    newEvent.resetMovement = @event.resetMovement;

                    bool onlyExecuteGlobalOptions = !allObjectsInGroupAreTheSame;
                    ExecuteSingleEvent(newEvent, onlyExecuteGlobalOptions);
                }

                return;
            }

            LE_Object targetObj =
                PlayModeController.Instance.currentInstantiatedObjects.Find(x => x.objectType == @event.targetObjType && x.objectID == @event.targetObjID);

            #region Global Options
            switch (@event.spawn)
            {
                case LE_Event.SpawnState.Spawn:
                    targetObj.TriggerAction("SetActive_True");
                    break;

                case LE_Event.SpawnState.Despawn:
                    targetObj.TriggerAction("SetActive_False");
                    break;

                case LE_Event.SpawnState.Toggle:
                    if (targetObj.gameObject.activeSelf)
                    {
                        targetObj.TriggerAction("SetActive_False");
                    }
                    else
                    {
                        targetObj.TriggerAction("SetActive_True");
                    }
                    break;
            }
            switch (@event.colliderState)
            {
                case LE_Event.ColliderState.Enable:
                    targetObj.TriggerAction("SetColliderState_True");
                    break;

                case LE_Event.ColliderState.Disable:
                    targetObj.TriggerAction("SetColliderState_False");
                    break;

                case LE_Event.ColliderState.Toggle:
                    if (targetObj.currentCollisionState)
                    {
                        targetObj.TriggerAction("SetColliderState_False");
                    }
                    else
                    {
                        targetObj.TriggerAction("SetColliderState_True");
                    }
                    break;
            }
            switch (@event.invisibleMesh)
            {
                case LE_Event.InvisibleMesh.Enable:
                    targetObj.TriggerAction("SetInvisibleMeshState_True");
                    break;

                case LE_Event.InvisibleMesh.Disable:
                    targetObj.TriggerAction("SetInvisibleMeshState_False");
                    break;

                case LE_Event.InvisibleMesh.Toggle:
                    targetObj.TriggerAction("SetInvisibleMeshState_Toggle");
                    break;
            }
            if (targetObj.TryGetComponent<WaypointSupport>(out var waypointSupport))
            {
                if (@event.resetMovement)
                    waypointSupport.ResetMovement();

                switch (@event.moveState)
                {
                    case LE_Event.MoveState.Start_Moving:
                        waypointSupport.StartObjectMovement();
                        break;

                    case LE_Event.MoveState.Stop_Moving:
                        waypointSupport.StopObjectMovement();
                        break;

                    case LE_Event.MoveState.Start_Or_Stop_Moving:
                        if (waypointSupport.IsCurrentlyMoving)
                            waypointSupport.StopObjectMovement();
                        else
                            waypointSupport.StartObjectMovement();
                        break;
                }
            }
            #endregion

            if (onlyGlobalOptions)
                return;

            if (targetObj is LE_Saw)
            {
                switch (@event.sawState)
                {
                    case LE_Event.SawState.Activate:
                        targetObj.TriggerAction("Activate");
                        break;

                    case LE_Event.SawState.Deactivate:
                        targetObj.TriggerAction("Deactivate");
                        break;

                    case LE_Event.SawState.Toggle_State:
                        targetObj.TriggerAction("ToggleActivated");
                        break;
                }
            }
            else if (targetObj is LE_Directional_Light || targetObj is LE_Point_Light)
            {
                if (@event.changeLightColor)
                {
                    targetObj.SetProperty("Color", Utils.HexToColor(@event.newLightColor, false, null));
                }

                if (@event.changeLightIntensity)
                {
                    targetObj.SetProperty("Intensity", @event.newLightIntensity);
                }
            }
            else if (targetObj is LE_Cube)
            {
                if (@event.respawnCube)
                {
                    if (@event.respawnCubeOnLastSwitch)
                    {
                        targetObj.TriggerAction("RespawnCube");
                    }
                    else
                    {
                        targetObj.TriggerAction("RespawnCubeFromStartPoint");
                    }
                }
            }
            else if (targetObj is LE_Laser)
            {
                switch (@event.laserState)
                {
                    case LE_Event.LaserState.Activate:
                        targetObj.TriggerAction("Activate");
                        break;

                    case LE_Event.LaserState.Deactivate:
                        targetObj.TriggerAction("Deactivate");
                        break;

                    case LE_Event.LaserState.Toggle_State:
                        targetObj.TriggerAction("ToggleActivated");
                        break;
                }
            }
            else if (targetObj is LE_Laser_Field)
            {
                switch (@event.laserFieldState)
                {
                    case LE_Event.LaserFieldState.Activate:
                        targetObj.TriggerAction("Activate");
                        break;

                    case LE_Event.LaserFieldState.Deactivate:
                        targetObj.TriggerAction("Deactivate");
                        break;

                    case LE_Event.LaserFieldState.Toggle_State:
                        targetObj.TriggerAction("ToggleActivated");
                        break;
                }
            }
            else if (targetObj is LE_Power_Beam)
            {
                if (@event.powerBeamChangeThickness)
                    targetObj.SetProperty("BeamThickness", @event.powerBeamThickness);

                switch (@event.powerBeamState)
                {
                    case LE_Event.PowerBeamState.Activate:
                        targetObj.TriggerAction("Activate");
                        break;

                    case LE_Event.PowerBeamState.Deactivate:
                        targetObj.TriggerAction("Deactivate");
                        break;

                    case LE_Event.PowerBeamState.Toggle_State:
                        targetObj.TriggerAction("ToggleActivated");
                        break;
                }
            }
            else if (targetObj is LE_Mine)
            {
                if (@event.mineState == LE_Event.MineState.Activate)
                    targetObj.TriggerAction("Activate");
                else if (@event.mineState == LE_Event.MineState.Deactivate)
                    targetObj.TriggerAction("Deactivate");
                else if (@event.mineState == LE_Event.MineState.Toggle_State)
                    targetObj.TriggerAction("ToggleActivated");
            }
            else if (targetObj is LE_Directional_Light || targetObj is LE_Point_Light)
            {
                if (@event.changeLightColor)
                {
                    targetObj.SetProperty("Color", Utils.HexToColor(@event.newLightColor, false, null));
                }
            }
            else if (targetObj is LE_Ceiling_Light)
            {
                switch (@event.ceilingLightState)
                {
                    case LE_Event.CeilingLightState.On:
                        targetObj.TriggerAction("Activate");
                        break;

                    case LE_Event.CeilingLightState.Off:
                        targetObj.TriggerAction("Deactivate");
                        break;

                    case LE_Event.CeilingLightState.ToggleOnOff:
                        targetObj.TriggerAction("ToggleActivated");
                        break;
                }

                if (@event.changeCeilingLightColor)
                {
                    targetObj.SetProperty("Color", Utils.HexToColor(@event.newCeilingLightColor, false, null));
                }
            }
            else if (targetObj is LE_Health_Pack || targetObj is LE_Ammo_Pack)
            {
                if (@event.changePackRespawnTime)
                {
                    targetObj.SetProperty("RespawnTime", @event.packRespawnTime);
                }

                if (@event.spawnPackNow)
                {
                    targetObj.TriggerAction("SpawnNow");
                }
            }
            else if (targetObj is LE_Switch switchObj)
            {
                switchObj.alreadyChangedStateThroughtEvents = true;

                if (@event.stopExecuting)
                {
                    // Trigger the action if LE_Switch handles it
                    targetObj.TriggerAction("StopExecuting");

                    // Directly stop the EventExecuter on the target switch
                    if (targetObj.TryGetComponent<EventExecuter>(out var targetExecuter))
                    {
                        targetExecuter.StopExecuting();
                    }
                }
                switch (@event.switchState)
                {
                    case LE_Event.SwitchState.Activated:
                        targetObj.TriggerAction("Activate");
                        if (@event.executeSwitchActions) targetObj.TriggerAction("ExecuteWhenActivatingActions");
                        break;

                    case LE_Event.SwitchState.Deactivated:
                        targetObj.TriggerAction("Deactivate");
                        if (@event.executeSwitchActions) targetObj.TriggerAction("ExecuteWhenDeactivatingActions");
                        break;

                    case LE_Event.SwitchState.Toggle:
                        targetObj.TriggerAction("ToggleActivated");
                        if (@event.executeSwitchActions) targetObj.TriggerAction("ExecuteWhenInvertingActions");
                        break;
                }

                switch (@event.switchUsableState)
                {
                    case LE_Event.SwitchUsableState.Usable:
                        targetObj.TriggerAction("SetUsable");
                        break;

                    case LE_Event.SwitchUsableState.Unusable:
                        targetObj.TriggerAction("SetUnusable");
                        break;

                    case LE_Event.SwitchUsableState.Toggle:
                        targetObj.TriggerAction("ToggleUsable");
                        break;
                }

                switch (@event.canBeUsedState)
                {
                    case LE_Event.CanBeUsedState.Enable:
                        targetObj.TriggerAction("SetCanBeUsed_True");
                        break;

                    case LE_Event.CanBeUsedState.Disable:
                        targetObj.TriggerAction("SetCanBeUsed_False");
                        break;

                    case LE_Event.CanBeUsedState.Toggle:
                        targetObj.TriggerAction("ToggleCanBeUsed");
                        break;
                }
            }
            else if (targetObj is LE_Keypad || targetObj is LE_Power_Reciever)
            {
                switch (@event.canBeUsedState)
                {
                    case LE_Event.CanBeUsedState.Enable:
                        targetObj.TriggerAction("SetCanBeUsed_True");
                        break;

                    case LE_Event.CanBeUsedState.Disable:
                        targetObj.TriggerAction("SetCanBeUsed_False");
                        break;

                    case LE_Event.CanBeUsedState.Toggle:
                        targetObj.TriggerAction("ToggleCanBeUsed");
                        break;
                }
            }
            else if (targetObj is LE_Pressure_Plate)
            {
                switch (@event.pressurePlateUsableState)
                {
                    case LE_Event.PressurePlateUsableState.Usable:
                        targetObj.TriggerAction("SetUsable");
                        break;

                    case LE_Event.PressurePlateUsableState.Unusable:
                        targetObj.TriggerAction("SetUnusable");
                        break;

                    case LE_Event.PressurePlateUsableState.Toggle:
                        targetObj.TriggerAction("ToggleUsable");
                        break;
                }
            }
            else if (targetObj is LE_Flame_Trap)
            {
                switch (@event.flameTrapState)
                {
                    case LE_Event.FlameTrapState.Activate:
                        targetObj.TriggerAction("Activate");
                        break;

                    case LE_Event.FlameTrapState.Deactivate:
                        targetObj.TriggerAction("Deactivate");
                        break;

                    case LE_Event.FlameTrapState.Toggle_State:
                        targetObj.TriggerAction("ToggleActivated");
                        break;
                }
            }
            else if (targetObj is LE_Screen || targetObj is LE_Small_Screen)
            {
                if (@event.changeScreenColorType)
                {
                    targetObj.SetProperty("ColorType", @event.screenColorType);
                }

                if (@event.changeScreenText)
                {
                    targetObj.SetProperty("Text", @event.screenNewText);
                }
            }
            else if (targetObj is LE_Door || targetObj is LE_Door_V2 || targetObj is LE_Shaft_Door)
            {
                switch (@event.doorState)
                {
                    case LE_Event.DoorState.Close:
                        targetObj.TriggerAction("Deactivate");
                        break;
                    case LE_Event.DoorState.CloseFast:
                        targetObj.TriggerAction("CloseFast");
                        break;
                    case LE_Event.DoorState.Open:
                        targetObj.TriggerAction("Activate");
                        break;
                    case LE_Event.DoorState.Toggle:
                        targetObj.TriggerAction("InvertState");
                        break;
                }
            }
            else if (targetObj is LE_Moving_Platform)
            {
                switch (@event.movingPlatformState)
                {
                    case LE_Event.MovingPlatformState.Activate:
                        targetObj.TriggerAction("Activate");
                        break;
                    case LE_Event.MovingPlatformState.Deactivate:
                        targetObj.TriggerAction("Deactivate");
                        break;
                    case LE_Event.MovingPlatformState.Toggle:
                        targetObj.TriggerAction("InvertState");
                        break;
                }
            }
            else if (targetObj is LE_Bridge)
            {
                switch (@event.bridgeState)
                {
                    case LE_Event.BridgeState.Extend:
                        targetObj.TriggerAction("Deploy");
                        break;
                    case LE_Event.BridgeState.Retract:
                        targetObj.TriggerAction("Retract");
                        break;
                    case LE_Event.BridgeState.Toggle:
                        targetObj.TriggerAction("Toggle");
                        break;
                }
            }
            else if (targetObj is LE_Destructible_Wall)
            {
                if (@event.destructibleWallBreakNow)
                {
                    targetObj.TriggerAction("BreakNow");
                }
            }
            else if (targetObj is LE_Breakable_Window)
            {
                if (@event.fragileWindowBreakNow)
                {
                    targetObj.TriggerAction("BreakNow");
                }
            }
            else if (targetObj is LE_Upgrade_Terminal)
            {
                switch (@event.terminalActiveState)
                {
                    case LE_Event.TerminalActiveState.Active:
                        targetObj.TriggerAction("ActiveState_True");
                        break;
                    case LE_Event.TerminalActiveState.Deactive:
                        targetObj.TriggerAction("ActiveState_False");
                        break;
                    case LE_Event.TerminalActiveState.Toggle:
                        targetObj.TriggerAction("ActiveState_Toggle");
                        break;
                }
            }
        }
    }
}
