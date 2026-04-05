using System;
using BepInEx;
using BepInEx.Configuration;
using BepInEx.Logging;
using UnityEngine;

namespace CameraPresets
{
    [BepInPlugin(MyPluginInfo.PLUGIN_GUID, MyPluginInfo.PLUGIN_NAME, MyPluginInfo.PLUGIN_VERSION)]
    public class Plugin : BaseUnityPlugin
    {
        internal static new ManualLogSource Logger;

        private static readonly KeyCode[] Keys =
        {
            KeyCode.Alpha1, KeyCode.Alpha2, KeyCode.Alpha3,
            KeyCode.Alpha4, KeyCode.Alpha5, KeyCode.Alpha6,
            KeyCode.Alpha7, KeyCode.Alpha8, KeyCode.Alpha9
        };

        private ConfigEntry<bool> modEnabled;
        private ConfigEntry<string>[] slots;

        private void Awake()
        {
            Logger = base.Logger;

            modEnabled = Config.Bind("General", "Enabled", true);

            slots = new ConfigEntry<string>[9];
            for (int i = 0; i < 9; i++)
            {
                slots[i] = Config.Bind("Presets", $"Slot{i + 1}", "");
            }

            Logger.LogInfo($"Plugin {MyPluginInfo.PLUGIN_GUID} is loaded!");
        }

        private void Update()
        {
            if (!modEnabled.Value)
                return;

            CameraStateManager cam = SceneSingleton<CameraStateManager>.i;
            if (cam == null)
                return;

            bool save = Input.GetKey(KeyCode.LeftControl) || Input.GetKey(KeyCode.RightControl);

            for (int i = 0; i < 9; i++)
            {
                if (!Input.GetKeyDown(Keys[i]))
                    continue;

                if (save)
                    Save(i, cam);
                else
                    Load(i, cam);

                break;
            }
        }

        private void Save(int index, CameraStateManager cam)
        {
            PresetState state = GetState(cam);
            if (state == PresetState.Unknown)
            {
                Logger.LogWarning($"Slot {index + 1}: unsupported camera state.");
                return;
            }

            CameraPreset preset = new()
            {
                state = state,
                camPos = cam.transform.localPosition,
                camEuler = cam.transform.localEulerAngles,
                pivotPos = cam.followingUnit != null ? cam.cameraPivot.localPosition : cam.cameraPivot.position,
                pivotEuler = cam.followingUnit != null ? cam.cameraPivot.localEulerAngles : cam.cameraPivot.eulerAngles,
                fov = cam.mainCamera != null ? cam.mainCamera.fieldOfView : cam.desiredFOV,
                fovSpeed = cam.fovChangeSpeed,
                fovInertia = cam.fovChangeInertia,
                allowInputs = cam.allowInputs,
                lookAtTarget = cam.currentState == cam.controlledState &&
                               cam.followingUnit != null &&
                               cam.controlledState.IsLookingAt()
            };

            slots[index].Value = JsonUtility.ToJson(preset, false);
            Config.Save();

            Logger.LogInfo($"Saved preset {index + 1} ({preset.state}).");
        }

        private void Load(int index, CameraStateManager cam)
        {
            string json = slots[index].Value;
            if (string.IsNullOrWhiteSpace(json))
            {
                Logger.LogWarning($"Slot {index + 1} is empty.");
                return;
            }

            CameraPreset preset;
            try
            {
                preset = JsonUtility.FromJson<CameraPreset>(json);
            }
            catch (Exception ex)
            {
                Logger.LogError($"Slot {index + 1} parse failed: {ex}");
                return;
            }

            if (preset == null || preset.state == PresetState.Unknown)
            {
                Logger.LogWarning($"Slot {index + 1} is invalid.");
                return;
            }

            if (!SwitchToPresetState(cam, preset.state))
            {
                Logger.LogWarning($"Slot {index + 1}: could not switch to required state {preset.state}.");
                return;
            }

            cam.SetDesiredFoV(preset.fov, 0f);
            cam.fovChangeSpeed = Mathf.Clamp(preset.fovSpeed, 0.001f, 1f);
            cam.fovChangeInertia = Mathf.Clamp(preset.fovInertia, 0f, 1f);
            cam.allowInputs = preset.allowInputs;

            ApplyTransform(cam, preset);

            Logger.LogInfo($"Loaded preset {index + 1} ({preset.state}).");
        }

        private static void ApplyTransform(CameraStateManager cam, CameraPreset preset)
        {
            if (cam.currentState == cam.controlledState)
            {
                cam.controlledState.SetCustomTransform(preset.camPos, preset.camEuler);
                cam.controlledState.SetCustomPivot(preset.pivotPos, preset.pivotEuler);

                if (cam.followingUnit != null)
                    cam.controlledState.SetLookAt(preset.lookAtTarget ? cam.followingUnit.transform : null);

                return;
            }

            if (cam.currentState == cam.chaseState)
            {
                cam.chaseState.SetCustomTransform(preset.camPos, preset.camEuler);
                return;
            }

            if (cam.currentState == cam.TVState)
            {
                cam.TVState.SetCustomTransform(preset.camPos, preset.camEuler);
                return;
            }

            if (cam.currentState == cam.freeState)
            {
                cam.transform.localPosition = preset.camPos;
                cam.transform.localEulerAngles = preset.camEuler;
            }
        }

        private static bool SwitchToPresetState(CameraStateManager cam, PresetState state)
        {
            switch (state)
            {
                case PresetState.Cockpit:
                    if (cam.followingUnit == null || cam.followingUnit.cockpitViewPoint == null)
                        return false;
                    cam.SwitchState(cam.cockpitState);
                    return true;

                case PresetState.Orbit:
                    if (cam.followingUnit == null)
                        return false;
                    cam.SwitchState(cam.orbitState);
                    return true;

                case PresetState.Chase:
                    if (cam.followingUnit == null)
                        return false;
                    cam.SwitchState(cam.chaseState);
                    return true;

                case PresetState.Controlled:
                    cam.SwitchState(cam.controlledState);
                    return true;

                case PresetState.Free:
                    cam.SwitchState(cam.freeState);
                    return true;

                case PresetState.Flyby:
                    if (cam.followingUnit == null || cam.followingRB == null || cam.followingRB.velocity.magnitude <= 0f)
                        return false;
                    cam.SwitchState(cam.TVState);
                    return true;

                default:
                    return false;
            }
        }

        private static PresetState GetState(CameraStateManager cam)
        {
            if (cam.currentState == cam.cockpitState) return PresetState.Cockpit;
            if (cam.currentState == cam.orbitState) return PresetState.Orbit;
            if (cam.currentState == cam.chaseState) return PresetState.Chase;
            if (cam.currentState == cam.controlledState) return PresetState.Controlled;
            if (cam.currentState == cam.freeState) return PresetState.Free;
            if (cam.currentState == cam.TVState) return PresetState.Flyby;
            return PresetState.Unknown;
        }

        [Serializable]
        private class CameraPreset
        {
            public PresetState state;
            public Vector3 camPos;
            public Vector3 camEuler;
            public Vector3 pivotPos;
            public Vector3 pivotEuler;
            public float fov;
            public float fovSpeed;
            public float fovInertia;
            public bool allowInputs;
            public bool lookAtTarget;
        }

        private enum PresetState
        {
            Unknown = 0,
            Cockpit = 1,
            Orbit = 2,
            Chase = 3,
            Controlled = 4,
            Free = 5,
            Flyby = 6
        }
    }
}