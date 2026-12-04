using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using UnityEditor;
using UnityEditor.Overlays;
using UnityEditor.Toolbars;
using UnityEngine;
using UnityEngine.Audio;
using UnityEngine.InputSystem;
using UnityEngine.UIElements;

// Overlay IDs, menu paths and persistence keys are kept exactly as before.

internal static class PlanetToolGuards
{
    internal static void Silent(Action action)
    {
        if (action == null) return;
        try { action(); } catch { }
    }

    internal static T Silent<T>(Func<T> action, T fallback)
    {
        if (action == null) return fallback;
        try { return action(); } catch { return fallback; }
    }

    internal static void SafeInvoke(Action action) => Silent(action);

    internal static void Fatal(string source, string message, Exception ex)
    {
        string detail = ex == null ? "" : "\n" + ex;
        Debug.LogError($"[PlanetSceneTools/{source}] {message}{detail}");
    }
}

#region Prefab Painter

/// <summary>Editor-only planet painting, independent of any settings window or overlay.</summary>
[InitializeOnLoad]
public static partial class PlanetPrefabPainter
{
    internal const string SettingsOverlayId = "DimensionalShift/PlanetPainterSettings";
    private const string SessionKey = "DimensionalShift.PlanetPrefabPainter.Settings";
    private const float MinimumSpacing = 0.1f;

    [Serializable]
    private sealed class SavedSettings
    {
        public List<string> prefabGuids = new List<string>();
        public string surfaceGlobalId, centerGlobalId, parentGlobalId;
        public int surfaceInstanceId, centerInstanceId, parentInstanceId;
        public bool parentWasAssigned;
        public float spacing = 2f, minScale = 0.8f, maxScale = 1.2f;
        public PaintMode mode;
        public string jumpPrefabGuid, jumpPlayerGlobalId;
        public int jumpPlayerInstanceId;
        public float jumpElevation;
    }

    private static SavedSettings settings;
    private static Collider planetSurface;
    private static Transform planetCenter;
    private static Transform instanceParent;
    private static bool enabled, strokeActive, hasLastPosition, placing;
    private static Vector3 lastPosition;
    private static int undoGroup;
    private static readonly HashSet<SceneView> initializedViews = new HashSet<SceneView>();

    internal static bool Enabled => enabled;
    internal static int PrefabCount => settings.prefabGuids.Count;
    internal static Collider PlanetSurface => planetSurface;
    internal static Transform PlanetCenter => planetCenter;
    internal static Transform InstanceParent => instanceParent;
    internal static float Spacing => settings.spacing;
    internal static float MinScale => settings.minScale;
    internal static float MaxScale => settings.maxScale;
    internal static bool ParentWasAssigned => settings.parentWasAssigned;
    internal static string SetupProblem => ValidateSetup();
    internal static event Action StateChanged;

    static PlanetPrefabPainter()
    {
        PlanetToolGuards.Silent(LoadState);
        SceneView.duringSceneGui += OnSceneGUI;
        EditorApplication.projectChanged += OnChanged;
        EditorApplication.hierarchyChanged += OnChanged;
        EditorApplication.playModeStateChanged += _ => PlanetToolGuards.Silent(() => SetEnabled(false));
        AssemblyReloadEvents.beforeAssemblyReload += () =>
        {
            PlanetToolGuards.Silent(FinishStroke);
            PlanetToolGuards.Silent(SaveState);
        };
        Undo.undoRedoPerformed += OnUndoRedo;
    }

    [MenuItem("Tools/Planet Prefab Painter")]
    private static void OpenSettings()
    {
        SceneView view = SceneView.lastActiveSceneView ?? EditorWindow.GetWindow<SceneView>();
        ShowSettings(view, 0);
    }

    private static void ShowSettings(SceneView view, int retry)
    {
        if (view == null) return;
        bool shown = PlanetToolGuards.Silent(() =>
        {
            if (!view.TryGetOverlay(SettingsOverlayId, out var overlay)) return false;
            initializedViews.Add(view);
            overlay.displayed = true;
            return true;
        }, false);
        if (shown) return;
        if (retry < 5)
            PlanetToolGuards.Silent(() => EditorApplication.delayCall += () => ShowSettings(view, retry + 1));
    }

    internal static void SetEnabled(bool value)
    {
        if (enabled == value) return;
        enabled = value;
        if (!enabled)
        {
            PlanetToolGuards.Silent(FinishStroke);
            ClearJumpOrigin();
        }
        PlanetToolGuards.SafeInvoke(StateChanged);
        foreach (SceneView view in SceneView.sceneViews)
        {
            if (view == null) continue;
            PlanetToolGuards.Silent(() =>
            {
                if (!view.TryGetOverlay(SettingsOverlayId, out var overlay)) return;
                initializedViews.Add(view);
                overlay.displayed = enabled;
            });
        }
        PlanetToolGuards.Silent(SceneView.RepaintAll);
    }

    internal static GameObject GetPrefab(int index)
    {
        if (index < 0 || index >= PrefabCount) return null;
        return PlanetToolGuards.Silent(() =>
        {
            string path = AssetDatabase.GUIDToAssetPath(settings.prefabGuids[index]);
            return string.IsNullOrEmpty(path) ? null : AssetDatabase.LoadAssetAtPath<GameObject>(path);
        }, null);
    }

    internal static bool AddPrefab(GameObject prefab)
    {
        if (!ValidPrefab(prefab)) return false;
        return PlanetToolGuards.Silent(() =>
        {
            settings.prefabGuids.Add(AssetDatabase.AssetPathToGUID(AssetDatabase.GetAssetPath(prefab)));
            FinishStroke();
            SaveState();
            NotifyChanged();
            return true;
        }, false);
    }

    internal static void SetPrefab(int index, GameObject prefab)
    {
        if (index < 0 || index >= PrefabCount) return;
        if (prefab == null) { RemovePrefab(index); return; }
        if (!ValidPrefab(prefab)) return;
        PlanetToolGuards.Silent(() =>
        {
            settings.prefabGuids[index] = AssetDatabase.AssetPathToGUID(AssetDatabase.GetAssetPath(prefab));
            FinishStroke();
            SaveState();
            NotifyChanged();
        });
    }

    internal static void RemovePrefab(int index)
    {
        if (index < 0 || index >= PrefabCount) return;
        settings.prefabGuids.RemoveAt(index);
        FinishStroke();
        SaveState();
        NotifyChanged();
    }

    internal static void ClearPrefabs()
    {
        settings.prefabGuids.Clear();
        FinishStroke();
        SaveState();
        NotifyChanged();
    }

    internal static void SetSurface(Collider value)
    {
        planetSurface = value;
        SaveReference(value, out settings.surfaceGlobalId, out settings.surfaceInstanceId);
        SettingsChanged();
    }

    internal static void SetCenter(Transform value)
    {
        planetCenter = value;
        SaveReference(value, out settings.centerGlobalId, out settings.centerInstanceId);
        SettingsChanged();
    }

    internal static void SetParent(Transform value)
    {
        instanceParent = value;
        settings.parentWasAssigned = value != null;
        SaveReference(value, out settings.parentGlobalId, out settings.parentInstanceId);
        SettingsChanged();
    }

    internal static void UseCenterAsParent() => SetParent(null);

    internal static void SetNumbers(float spacing, float minScale, float maxScale)
    {
        settings.spacing = Finite(spacing) ? Mathf.Clamp(spacing, MinimumSpacing, 100000f) : 2f;
        settings.minScale = Finite(minScale) ? Mathf.Clamp(minScale, 0.01f, 1000f) : 0.8f;
        settings.maxScale = Finite(maxScale) ? Mathf.Clamp(maxScale, settings.minScale, 1000f) :
            Mathf.Max(settings.minScale, 1.2f);
        SettingsChanged();
    }

    private static void SettingsChanged(bool preserveJumpOrigin = false)
    {
        PlanetToolGuards.Silent(FinishStroke);
        if (!preserveJumpOrigin) ClearJumpOrigin();
        PlanetToolGuards.Silent(SaveState);
        NotifyChanged();
    }

    private static void NotifyChanged() => PlanetToolGuards.Silent(SceneView.RepaintAll);

    private static void LoadState()
    {
        PlanetToolGuards.Silent(() =>
        {
            string json = SessionState.GetString(SessionKey, "");
            settings = string.IsNullOrEmpty(json) ? new SavedSettings() : JsonUtility.FromJson<SavedSettings>(json);
            if (settings == null) settings = new SavedSettings();
            if (settings.prefabGuids == null) settings.prefabGuids = new List<string>();
            if (!Enum.IsDefined(typeof(PaintMode), settings.mode)) settings.mode = PaintMode.Brush;
            if (!Finite(settings.jumpElevation) || settings.jumpElevation < 0f) settings.jumpElevation = 0f;
            settings.spacing = Finite(settings.spacing) ? Mathf.Clamp(settings.spacing, MinimumSpacing, 100000f) : 2f;
            settings.minScale = Finite(settings.minScale) ? Mathf.Clamp(settings.minScale, 0.01f, 1000f) : 0.8f;
            settings.maxScale = Finite(settings.maxScale) ? Mathf.Clamp(settings.maxScale, settings.minScale, 1000f) :
                Mathf.Max(settings.minScale, 1.2f);
            RestoreReferences();
        });
        if (settings == null) settings = new SavedSettings();
        if (settings.prefabGuids == null) settings.prefabGuids = new List<string>();
    }

    private static void SaveState() => PlanetToolGuards.Silent(() =>
        SessionState.SetString(SessionKey, JsonUtility.ToJson(settings)));

    private static void SaveReference(Component value, out string globalId, out int instanceId)
    {
        globalId = "";
        instanceId = 0;
        if (value == null) return;
        globalId = PlanetToolGuards.Silent(() => GlobalObjectId.GetGlobalObjectIdSlow(value).ToString(), "");
        instanceId = PlanetToolGuards.Silent(() => value.GetInstanceID(), 0);
    }

    private static T ResolveReference<T>(string globalId, int instanceId) where T : Component
    {
        return PlanetToolGuards.Silent(() =>
        {
            if (!string.IsNullOrEmpty(globalId) && GlobalObjectId.TryParse(globalId, out GlobalObjectId id))
            {
                T resolved = GlobalObjectId.GlobalObjectIdentifierToObjectSlow(id) as T;
                if (resolved != null) return resolved;
            }
            // Unsaved scene objects have no stable GlobalObjectId yet. Keep their in-session fallback.
#pragma warning disable CS0618 // Unity 6 deprecates instance IDs; saved objects use GlobalObjectId above.
            return instanceId != 0 ? Resources.InstanceIDToObject(instanceId) as T : null;
#pragma warning restore CS0618
        }, null);
    }

    private static void RestoreReferences() => PlanetToolGuards.Silent(() =>
    {
        if (planetSurface == null)
            planetSurface = ResolveReference<Collider>(settings.surfaceGlobalId, settings.surfaceInstanceId);
        if (planetCenter == null)
            planetCenter = ResolveReference<Transform>(settings.centerGlobalId, settings.centerInstanceId);
        if (instanceParent == null && settings.parentWasAssigned)
            instanceParent = ResolveReference<Transform>(settings.parentGlobalId, settings.parentInstanceId);
        if (jumpPlayer == null && (settings.jumpPlayerInstanceId != 0 ||
            !string.IsNullOrEmpty(settings.jumpPlayerGlobalId)))
            jumpPlayer = ResolveReference<PlayerController>(settings.jumpPlayerGlobalId, settings.jumpPlayerInstanceId);
    });

    private static bool Finite(float value) => !float.IsNaN(value) && !float.IsInfinity(value);
    private static bool Finite(Vector3 value) => Finite(value.x) && Finite(value.y) && Finite(value.z);
    private static bool SceneObject(Component component) =>
        component != null && !EditorUtility.IsPersistent(component) &&
        component.gameObject.scene.IsValid() && component.gameObject.scene.isLoaded;

    private static bool ValidPrefab(GameObject prefab) =>
        PlanetToolGuards.Silent(() =>
            prefab != null && EditorUtility.IsPersistent(prefab) &&
            PrefabUtility.IsPartOfPrefabAsset(prefab) && prefab.transform.parent == null &&
            PrefabUtility.GetPrefabAssetType(prefab) != PrefabAssetType.MissingAsset, false);

    private static string ValidateSetup() => ValidateSetup(out _);

    private static string ValidateSetup(out JumpSetup jumpSetup)
    {
        jumpSetup = default;
        if (EditorApplication.isPlayingOrWillChangePlaymode || EditorApplication.isCompiling)
            return "Painting is available only in Edit Mode.";
        if (PrefabCount == 0) return "Add a valid prefab asset.";
        for (int i = 0; settings.mode == PaintMode.Brush && i < PrefabCount; i++)
        {
            GameObject prefab = GetPrefab(i);
            if (prefab == null) return "A prefab asset is missing. Replace or remove its entry.";
            if (!ValidPrefab(prefab)) return "A prefab entry is not a valid prefab root asset.";
        }
        if (!SceneObject(planetSurface) || !planetSurface.enabled || !planetSurface.gameObject.activeInHierarchy)
            return "Assign an active, enabled planet collider in a loaded scene.";
        if (!SceneObject(planetCenter)) return "Assign the planet center in a loaded scene.";
        if (settings.parentWasAssigned && instanceParent == null)
            return "Parent was deleted. Reassign it or clear the parent explicitly.";
        if (instanceParent != null && !SceneObject(instanceParent)) return "Invalid parent.";
        Transform parent = instanceParent != null ? instanceParent : planetCenter;
        if (parent.gameObject.scene != planetSurface.gameObject.scene || planetCenter.gameObject.scene != planetSurface.gameObject.scene)
            return "Collider, center and parent must belong to the same scene.";
        Vector3 scale = parent.lossyScale;
        if (!Finite(scale) || Mathf.Abs(scale.x) < 0.000001f ||
            Mathf.Abs(scale.y) < 0.000001f || Mathf.Abs(scale.z) < 0.000001f)
            return "Parent has invalid or zero scale.";
        return settings.mode == PaintMode.Brush ? null : GetJumpSetup(out jumpSetup);
    }

    private static void OnChanged()
    {
        if (placing) return;
        PlanetToolGuards.Silent(() =>
        {
            RestoreReferences();
            scenePlayers = null;
            if (strokeActive && ValidateSetup() != null) FinishStroke();
            NotifyChanged();
        });
    }

    private static void OnUndoRedo() => PlanetToolGuards.Silent(() => { FinishStroke(); ClearJumpOrigin(); OnChanged(); });

    private static void OnSceneGUI(SceneView view)
    {
        PlanetToolGuards.Silent(() => InitializePanel(view));
        if (!enabled || placing) return;
        try
        {
            Event e = Event.current;
            if (e == null) return;
            if (e.type == EventType.KeyDown && e.keyCode == KeyCode.Escape)
            {
                if (HasJumpOrigin) ClearJumpOrigin();
                else SetEnabled(false);
                e.Use();
                return;
            }
            if (e.type == EventType.MouseLeaveWindow || e.type == EventType.Ignore || e.alt)
            { FinishStroke(); return; }
            if (e.type == EventType.MouseUp && e.button == 0 && strokeActive)
            { FinishStroke(); e.Use(); return; }
            if (ValidateSetup(out JumpSetup jumpSetup) != null) { FinishStroke(); return; }
            if (settings.mode != PaintMode.Brush)
            {
                OnJumpSceneGUI(view, e, jumpSetup);
                return;
            }
            if (e.type == EventType.Layout)
            {
                if (planetSurface.Raycast(HandleUtility.GUIPointToWorldRay(e.mousePosition), out _, Mathf.Infinity))
                    HandleUtility.AddDefaultControl(GUIUtility.GetControlID(FocusType.Passive));
                return;
            }
            bool down = e.type == EventType.MouseDown && e.button == 0;
            bool drag = e.type == EventType.MouseDrag && e.button == 0 && strokeActive;
            if (!down && !drag && e.type != EventType.Repaint) return;
            bool onPlanet = planetSurface.Raycast(HandleUtility.GUIPointToWorldRay(e.mousePosition), out RaycastHit hit, Mathf.Infinity);
            if (e.type == EventType.Repaint)
            {
                if (onPlanet && Finite(hit.point))
                {
                    Color old = Handles.color;
                    try
                    {
                        Handles.color = new Color(0.2f, 1f, 0.6f, 0.95f);
                        Handles.DrawWireDisc(hit.point, RadialUp(hit), Mathf.Max(0.2f, settings.spacing * 0.3f));
                    }
                    finally { Handles.color = old; }
                }
                return;
            }
            if (down && onPlanet) { FinishStroke(); StartStroke(); }
            if (strokeActive && onPlanet &&
                (!hasLastPosition || (lastPosition - hit.point).sqrMagnitude >= settings.spacing * settings.spacing))
                PlacePrefab(hit);
            if (onPlanet || strokeActive) e.Use();
        }
        catch (Exception ex) { ReportFailure(ex); }
    }

    private static void InitializePanel(SceneView view)
    {
        if (view == null || initializedViews.Contains(view) ||
            !view.TryGetOverlay(SettingsOverlayId, out var overlay)) return;
        initializedViews.Add(view);
        if (enabled) overlay.displayed = true;
    }

    private static Vector3 RadialUp(RaycastHit hit)
    {
        Vector3 radial = hit.point - planetCenter.position;
        return radial.sqrMagnitude > 0.000001f ? radial.normalized : hit.normal.normalized;
    }

    private static void StartStroke(string undoName = "Paint Planet Prefabs")
    {
        bool started = PlanetToolGuards.Silent(() =>
        {
            Undo.IncrementCurrentGroup();
            undoGroup = Undo.GetCurrentGroup();
            Undo.SetCurrentGroupName(undoName);
            strokeActive = true;
            hasLastPosition = false;
            return true;
        }, false);
        if (started) return;
        strokeActive = false;
        hasLastPosition = false;
        PlanetToolGuards.Fatal("Painter", "Could not start an undo group.", null);
        PlanetToolGuards.Silent(() => SetEnabled(false));
    }

    private static void FinishStroke()
    {
        if (!strokeActive) return;
        strokeActive = false;
        hasLastPosition = false;
        PlanetToolGuards.Silent(() => Undo.CollapseUndoOperations(undoGroup));
    }

    private static void ReportFailure(Exception ex)
    {
        PlanetToolGuards.Fatal("Painter", "Painting stopped after an error.", ex);
        PlanetToolGuards.Silent(() => SetEnabled(false));
    }

    private static void PlacePrefab(RaycastHit hit)
    {
        if (ValidateSetup() != null) { FinishStroke(); return; }
        GameObject prefab = GetPrefab(UnityEngine.Random.Range(0, PrefabCount));
        if (!ValidPrefab(prefab)) { FinishStroke(); return; }
        Vector3 up = RadialUp(hit);
        Vector3 scale = prefab.transform.localScale * UnityEngine.Random.Range(settings.minScale, settings.maxScale);
        Quaternion rotation = Quaternion.FromToRotation(prefab.transform.up, up) * prefab.transform.rotation;
        SpawnPrefab(prefab, hit.point, rotation, scale, "Paint Planet Prefab");
    }

    private static GameObject SpawnPrefab(GameObject prefab, Vector3 position, Quaternion rotation,
        Vector3 scale, string undoName)
    {
        Transform parent = instanceParent != null ? instanceParent : planetCenter;
        GameObject instance = null;
        bool registered = false;
        placing = true;
        try
        {
            if (!Finite(position) || !Finite(scale) || !Finite(rotation.x) || !Finite(rotation.y) ||
                !Finite(rotation.z) || !Finite(rotation.w))
                throw new InvalidOperationException("Invalid placement position, direction or scale.");
            instance = PrefabUtility.InstantiatePrefab(prefab, parent) as GameObject;
            if (instance == null) throw new InvalidOperationException("Prefab instantiation failed.");
            Undo.RegisterCreatedObjectUndo(instance, undoName);
            registered = true;
            Undo.RegisterCompleteObjectUndo(instance.transform, "Configure Planet Prefab");
            instance.transform.SetPositionAndRotation(position, rotation);
            instance.transform.localScale = scale;
            PrefabUtility.RecordPrefabInstancePropertyModifications(instance.transform);
            lastPosition = position;
            hasLastPosition = true;
            return instance;
        }
        catch (Exception ex)
        {
            if (instance != null)
            {
                PlanetToolGuards.Silent(() =>
                {
                    if (registered) Undo.DestroyObjectImmediate(instance);
                    else UnityEngine.Object.DestroyImmediate(instance);
                });
            }
            strokeActive = false;
            hasLastPosition = false;
            ReportFailure(ex);
            return null;
        }
        finally { placing = false; }
    }
}

#endregion

#region Navigation

/// <summary>Free flight in Scene View with a horizon that follows nearby planets.</summary>
[InitializeOnLoad]
public static class PlanetSceneNavigation
{
    private const string MenuPath = "Tools/Planet Scene Navigation";
    internal const string SettingsOverlayId = "DimensionalShift/PlanetNavigationSettings";
    private const string EnabledPref = "DimensionalShift.PlanetSceneNavigation.Enabled";
    private const string SpeedPref = "DimensionalShift.PlanetSceneNavigation.Speed";
    private const string SensitivityPref = "DimensionalShift.PlanetSceneNavigation.Sensitivity";
    private const float DefaultMouseSensitivity = 0.12f;
    private const float MaximumPitch = 85f;
    private const float PlanetReach = 3f;
    private const float PlanetExitReach = 3.3f;
    private const int ControlHint = 0x504e4156;

    private static bool enabled;
    private static readonly HashSet<SceneView> initializedViews = new HashSet<SceneView>();
    private static bool looking;
    private static readonly NavigationKeys keys = new NavigationKeys();
    private static int captureControl;
    private static SceneView activeView;
    private static Planet currentPlanet;
    private static Planet[] planets;
    private static Vector3 cameraPosition;
    private static Vector3 frameUp;
    private static Vector3 heading;
    private static float pitch;
    private static double lastUpdate;
    private static SceneView savedView;
    private static Vector3 savedCameraPosition;
    private static Quaternion savedOrientation;
    private static double captureStartedAt;

    internal static bool Enabled => enabled;
    internal static event Action StateChanged;
    internal static event Action SettingsChanged;

    static PlanetSceneNavigation()
    {
        enabled = PlanetToolGuards.Silent(() => EditorPrefs.GetBool(EnabledPref, false), false);
        SceneView.beforeSceneGui += OnSceneGUI;
        SceneView.duringSceneGui += InitializeSettingsOverlay;
        EditorApplication.update += OnEditorUpdate;
        EditorApplication.hierarchyChanged += InvalidatePlanets;
        EditorApplication.playModeStateChanged += _ => PlanetToolGuards.Silent(StopLooking);
        AssemblyReloadEvents.beforeAssemblyReload += () => PlanetToolGuards.Silent(StopLooking);
    }

    [MenuItem(MenuPath)]
    private static void Toggle()
    {
        SetEnabled(!enabled);
    }

    [MenuItem(MenuPath, true)]
    private static bool ValidateToggle()
    {
        PlanetToolGuards.Silent(() => Menu.SetChecked(MenuPath, enabled));
        return true;
    }

    private static void InvalidatePlanets()
    {
        planets = null;
        currentPlanet = null;
    }

    internal static void SetEnabled(bool value)
    {
        if (enabled == value) return;
        enabled = value;
        PlanetToolGuards.Silent(() => EditorPrefs.SetBool(EnabledPref, enabled));
        if (!enabled) PlanetToolGuards.Silent(StopLooking);
        PlanetToolGuards.Silent(() => Menu.SetChecked(MenuPath, enabled));
        PlanetToolGuards.SafeInvoke(StateChanged);
        bool needsRetry = PlanetToolGuards.Silent(SyncSettingsOverlays, false);
        if (needsRetry)
            PlanetToolGuards.Silent(() => EditorApplication.delayCall += () => PlanetToolGuards.Silent(() => { SyncSettingsOverlays(); }));
        PlanetToolGuards.Silent(SceneView.RepaintAll);
    }

    private static void InitializeSettingsOverlay(SceneView view)
    {
        if (view == null || initializedViews.Contains(view)) return;
        PlanetToolGuards.Silent(() =>
        {
            if (!view.TryGetOverlay(SettingsOverlayId, out var overlay)) return;
            initializedViews.Add(view);
            if (enabled) overlay.displayed = true;
        });
    }

    private static bool SyncSettingsOverlays()
    {
        bool needsRetry = false;
        foreach (SceneView view in SceneView.sceneViews)
        {
            if (view == null) continue;
            bool found = PlanetToolGuards.Silent(() =>
            {
                if (!view.TryGetOverlay(SettingsOverlayId, out var overlay)) return false;
                initializedViews.Add(view);
                overlay.displayed = enabled;
                return true;
            }, false);
            if (!found) needsRetry = true;
        }
        return needsRetry;
    }

    internal static void ShowSettings(SceneView view)
        => ShowSettings(view, 0);

    private static void ShowSettings(SceneView view, int retry)
    {
        if (view == null) return;
        bool shown = PlanetToolGuards.Silent(() =>
        {
            if (!view.TryGetOverlay(SettingsOverlayId, out var overlay)) return false;
            initializedViews.Add(view);
            overlay.displayed = true;
            return true;
        }, false);
        if (shown) return;
        if (retry < 5)
            PlanetToolGuards.Silent(() => EditorApplication.delayCall += () => ShowSettings(view, retry + 1));
    }

    internal static string GetLocation(SceneView view)
    {
        return PlanetToolGuards.Silent(() =>
        {
            if (view == null) return "Free space";
            if (looking && view == activeView)
                return currentPlanet != null ? currentPlanet.name : "Free space";

            if (planets == null)
                planets = UnityEngine.Object.FindObjectsByType<Planet>(FindObjectsInactive.Exclude, FindObjectsSortMode.None);
            Vector3 position = ReadCameraPosition(view);
            Planet closest = null;
            float closestRatio = PlanetReach;
            foreach (Planet planet in planets)
            {
                if (planet == null || !planet.isActiveAndEnabled || !planet.gameObject.scene.isLoaded)
                    continue;
                float radius = GetPlanetRadius(planet);
                if (radius <= 0f) continue;
                float ratio = Vector3.Distance(position, planet.transform.position) / radius;
                if (ratio >= closestRatio) continue;
                closestRatio = ratio;
                closest = planet;
            }
            return closest != null ? closest.name : "Free space";
        }, "Unavailable");
    }

    private static void OnSceneGUI(SceneView view)
    {
        if (!enabled || view == null) return;

        Event e = Event.current;
        if (e == null) return;
        int control = GUIUtility.GetControlID(ControlHint, FocusType.Passive);

        try
        {
            if (e.type == EventType.MouseDown && e.button == 1)
            {
                // A fresh press is a fresh capture, even if Unity lost the previous MouseUp.
                if (looking) PlanetToolGuards.Silent(StopLooking);
                if (e.alt || view.in2DMode || view.isRotationLocked || GUIUtility.hotControl != 0)
                    return;
                if (StartLooking(view, control)) e.Use();
                return;
            }

            if (!looking || view != activeView) return;
            if (GUIUtility.hotControl != captureControl)
            {
                PlanetToolGuards.Silent(StopLooking);
                return;
            }

            if (e.type == EventType.MouseUp && e.button == 1)
            {
                PlanetToolGuards.Silent(StopLooking);
                e.Use();
            }
            else if (e.type == EventType.MouseDrag && e.button == 1)
            {
                SyncFromView();
                float sensitivity = GetSensitivity();
                heading = Quaternion.AngleAxis(e.delta.x * sensitivity, frameUp) * heading;
                pitch = Mathf.Clamp(pitch - e.delta.y * sensitivity, -MaximumPitch, MaximumPitch);
                ApplyPose();
                e.Use();
            }
            else if (e.type == EventType.KeyDown || e.type == EventType.KeyUp)
            {
                if (e.keyCode == KeyCode.Escape && e.type == EventType.KeyDown)
                {
                    PlanetToolGuards.Silent(StopLooking);
                    e.Use();
                }
                else if (!e.alt && !e.control && !e.command &&
                         keys.SetKey(e.keyCode, e.type == EventType.KeyDown))
                {
                    e.Use();
                }
            }
            else if (e.type == EventType.MouseLeaveWindow || e.type == EventType.Ignore)
            {
                PlanetToolGuards.Silent(StopLooking);
            }
        }
        catch
        {
            PlanetToolGuards.Silent(StopLooking);
        }
    }

    private static bool StartLooking(SceneView view, int control)
    {
        try
        {
            Vector3 position = ReadCameraPosition(view);
            Quaternion rotation = view.rotation;
            activeView = view;
            cameraPosition = position;
            keys.BeginCapture();
            captureControl = control;
            GUIUtility.hotControl = control;
            EditorGUIUtility.SetWantsMouseJumping(1);
            looking = true;
            lastUpdate = EditorApplication.timeSinceStartup;
            captureStartedAt = lastUpdate;
            if (savedView == view &&
                Quaternion.Angle(savedOrientation, rotation) < 0.5f &&
                (savedCameraPosition - position).sqrMagnitude < 0.0001f)
                RememberPose(rotation);
            else
            {
                InitializeFrameFromView(view);
                RememberPose(rotation);
            }
            return true;
        }
        catch
        {
            PlanetToolGuards.Silent(StopLooking);
            return false;
        }
    }

    private static void InitializeFrameFromView(SceneView view)
    {
        frameUp = view.rotation * Vector3.up;
        Vector3 viewForward = view.rotation * Vector3.forward;
        heading = Vector3.ProjectOnPlane(viewForward, frameUp);
        if (heading.sqrMagnitude < 0.000001f)
            heading = Vector3.Cross(frameUp, Vector3.right);
        if (heading.sqrMagnitude < 0.000001f)
            heading = Vector3.Cross(frameUp, Vector3.forward);
        heading.Normalize();
        pitch = Mathf.Clamp(Mathf.Asin(Mathf.Clamp(Vector3.Dot(viewForward, frameUp), -1f, 1f)) * Mathf.Rad2Deg,
            -MaximumPitch, MaximumPitch);
    }

    private static void StopLooking()
    {
        PlanetToolGuards.Silent(() => { if (looking) EditorGUIUtility.SetWantsMouseJumping(0); });
        PlanetToolGuards.Silent(() =>
        {
            if (captureControl != 0 && GUIUtility.hotControl == captureControl)
                GUIUtility.hotControl = 0;
        });
        captureControl = 0;
        looking = false;
        activeView = null;
        currentPlanet = null;
        PlanetToolGuards.Silent(keys.EndCapture);
    }

    private static void OnEditorUpdate()
    {
        if (!enabled || !looking) return;
        try
        {
            if (activeView == null || EditorWindow.focusedWindow != activeView)
            {
                PlanetToolGuards.Silent(StopLooking);
                return;
            }

            double now = EditorApplication.timeSinceStartup;
            Mouse mouse = Mouse.current;
            if (mouse != null && now - captureStartedAt > 0.15 && !mouse.rightButton.isPressed)
            {
                PlanetToolGuards.Silent(StopLooking);
                return;
            }
            float dt = Mathf.Clamp((float)(now - lastUpdate), 0f, 0.05f);
            lastUpdate = now;
            if (dt <= 0f) return;

            SyncFromView();
            keys.SyncKeyboard(Keyboard.current);
            Quaternion beforeAlignment = GetOrientation();
            Planet nearest = FindNearestPlanet(cameraPosition);
            if (nearest != null)
            {
                Vector3 radial = cameraPosition - nearest.transform.position;
                float safeRadius = GetPlanetRadius(nearest) * 0.1f;
                if (radial.sqrMagnitude > safeRadius * safeRadius)
                {
                    Vector3 desiredUp = radial.normalized;
                    Quaternion transport = Quaternion.Slerp(Quaternion.identity,
                        Quaternion.FromToRotation(frameUp, desiredUp), 1f - Mathf.Exp(-8f * dt));
                    frameUp = (transport * frameUp).normalized;
                    heading = Vector3.ProjectOnPlane(transport * heading, frameUp).normalized;
                }
            }

            Quaternion orientation = GetOrientation();
            Vector3 motion = orientation * Vector3.forward * keys.ForwardAxis +
                orientation * Vector3.right * keys.RightAxis + frameUp * keys.UpAxis;
            if (motion.sqrMagnitude > 1f) motion.Normalize();
            if (motion.sqrMagnitude > 0f)
            {
                float speed = GetSpeed(activeView);
                cameraPosition += motion * speed * (keys.Fast ? 3f : 1f) * dt;
            }
            if (motion.sqrMagnitude > 0f || Quaternion.Angle(beforeAlignment, orientation) > 0.01f)
                ApplyPose();
        }
        catch
        {
            PlanetToolGuards.Silent(StopLooking);
        }
    }

    internal static Vector3 CameraPositionFromView(Vector3 pivot, Quaternion rotation, float distance)
        => pivot - rotation * Vector3.forward * distance;

    private static Vector3 ReadCameraPosition(SceneView view)
        => CameraPositionFromView(view.pivot, view.rotation, view.cameraDistance);

    private static void SyncFromView()
    {
        if (activeView == null) return;
        Vector3 actualPosition = ReadCameraPosition(activeView);
        Quaternion actualRotation = activeView.rotation;
        if (savedView != activeView ||
            (actualPosition - savedCameraPosition).sqrMagnitude > 0.0001f ||
            Quaternion.Angle(actualRotation, savedOrientation) > 0.5f)
        {
            cameraPosition = actualPosition;
            if (savedView != activeView || Quaternion.Angle(actualRotation, savedOrientation) > 0.5f)
                InitializeFrameFromView(activeView);
            RememberPose(actualRotation);
        }
    }

    private static void RememberPose(Quaternion orientation)
    {
        savedView = activeView;
        savedCameraPosition = cameraPosition;
        savedOrientation = orientation;
    }

    private static Quaternion GetOrientation()
    {
        Vector3 tangent = Vector3.ProjectOnPlane(heading, frameUp);
        if (tangent.sqrMagnitude < 0.000001f)
            tangent = Vector3.Cross(frameUp, Vector3.right);
        if (tangent.sqrMagnitude < 0.000001f)
            tangent = Vector3.Cross(frameUp, Vector3.forward);
        heading = tangent.normalized;
        float radians = pitch * Mathf.Deg2Rad;
        return Quaternion.LookRotation(heading * Mathf.Cos(radians) + frameUp * Mathf.Sin(radians), frameUp);
    }

    private static void ApplyPose()
    {
        if (activeView == null) return;
        Quaternion orientation = GetOrientation();
        Vector3 pivot = cameraPosition + orientation * Vector3.forward * activeView.cameraDistance;
        activeView.LookAtDirect(pivot, orientation);
        RememberPose(orientation);
        activeView.Repaint();
    }

    private static Planet FindNearestPlanet(Vector3 position)
    {
        if (planets == null)
            planets = UnityEngine.Object.FindObjectsByType<Planet>(FindObjectsInactive.Exclude, FindObjectsSortMode.None);

        Planet nearest = null;
        float nearestRatio = PlanetReach;
        float currentRatio = float.PositiveInfinity;
        foreach (Planet planet in planets)
        {
            if (planet == null || !planet.isActiveAndEnabled || !planet.gameObject.scene.isLoaded)
                continue;
            float radius = GetPlanetRadius(planet);
            if (radius <= 0f) continue;
            float ratio = Vector3.Distance(position, planet.transform.position) / radius;
            if (planet == currentPlanet) currentRatio = ratio;
            if (ratio < nearestRatio)
            {
                nearestRatio = ratio;
                nearest = planet;
            }
        }

        if (currentPlanet != null && currentRatio < PlanetExitReach &&
            (nearest == null || nearest == currentPlanet || nearestRatio >= currentRatio * 0.85f))
            return currentPlanet;

        currentPlanet = nearest;
        return nearest;
    }

    private static float GetPlanetRadius(Planet planet)
    {
        return PlanetToolGuards.Silent(() =>
        {
            if (planet == null) return 0f;
            SerializedProperty property = new SerializedObject(planet).FindProperty("planetCollider");
            Collider collider = property != null ? property.objectReferenceValue as Collider : null;
            if (collider == null)
            {
                foreach (Collider candidate in planet.GetComponentsInChildren<Collider>())
                {
                    if ((candidate is SphereCollider || candidate is MeshCollider) &&
                        (collider == null || candidate.bounds.extents.sqrMagnitude > collider.bounds.extents.sqrMagnitude))
                        collider = candidate;
                }
            }
            if (collider == null || !collider.enabled || !collider.gameObject.activeInHierarchy)
                return 0f;
            if (collider is SphereCollider sphere)
            {
                Vector3 scale = sphere.transform.lossyScale;
                return sphere.radius * Mathf.Max(Mathf.Abs(scale.x), Mathf.Abs(scale.y), Mathf.Abs(scale.z));
            }
            return collider.bounds.extents.magnitude;
        }, 0f);
    }

    internal static float GetSpeed(SceneView view)
    {
        return PlanetToolGuards.Silent(() =>
        {
            float sceneSpeed = view != null ? view.cameraSettings.speed : 5f;
            float value = EditorPrefs.GetFloat(SpeedPref, sceneSpeed);
            return float.IsNaN(value) || float.IsInfinity(value) ? Mathf.Max(0.01f, sceneSpeed) :
                Mathf.Clamp(value, 0.01f, 100000f);
        }, 5f);
    }

    internal static bool HasCustomSpeed => PlanetToolGuards.Silent(() => EditorPrefs.HasKey(SpeedPref), false);

    internal static void SetSpeed(float value)
    {
        if (float.IsNaN(value) || float.IsInfinity(value)) return;
        PlanetToolGuards.Silent(() => EditorPrefs.SetFloat(SpeedPref, Mathf.Clamp(value, 0.01f, 100000f)));
        PlanetToolGuards.SafeInvoke(SettingsChanged);
        PlanetToolGuards.Silent(SceneView.RepaintAll);
    }

    internal static void ResetSpeed()
    {
        PlanetToolGuards.Silent(() => EditorPrefs.DeleteKey(SpeedPref));
        PlanetToolGuards.SafeInvoke(SettingsChanged);
        PlanetToolGuards.Silent(SceneView.RepaintAll);
    }

    internal static float GetSensitivity()
    {
        return PlanetToolGuards.Silent(() =>
        {
            float value = EditorPrefs.GetFloat(SensitivityPref, DefaultMouseSensitivity);
            return float.IsNaN(value) || float.IsInfinity(value) ? DefaultMouseSensitivity :
                Mathf.Clamp(value, 0.01f, 2f);
        }, DefaultMouseSensitivity);
    }

    internal static void SetSensitivity(float value)
    {
        if (float.IsNaN(value) || float.IsInfinity(value)) return;
        PlanetToolGuards.Silent(() => EditorPrefs.SetFloat(SensitivityPref, Mathf.Clamp(value, 0.01f, 2f)));
        PlanetToolGuards.SafeInvoke(SettingsChanged);
        PlanetToolGuards.Silent(SceneView.RepaintAll);
    }
}

internal sealed class NavigationKeys
{
    private bool forward, backward, left, right, down, up, fast;

    internal float ForwardAxis => (forward ? 1f : 0f) - (backward ? 1f : 0f);
    internal float RightAxis => (right ? 1f : 0f) - (left ? 1f : 0f);
    internal float UpAxis => (up ? 1f : 0f) - (down ? 1f : 0f);
    internal bool Fast => fast;

    internal void BeginCapture() => Clear();
    internal void EndCapture() => Clear();

    private void Clear() => forward = backward = left = right = down = up = fast = false;

    internal bool SetKey(KeyCode key, bool pressed)
    {
        switch (key)
        {
            case KeyCode.W: forward = pressed; return true;
            case KeyCode.S: backward = pressed; return true;
            case KeyCode.A: left = pressed; return true;
            case KeyCode.D: right = pressed; return true;
            case KeyCode.Q: down = pressed; return true;
            case KeyCode.E: up = pressed; return true;
            case KeyCode.LeftShift:
            case KeyCode.RightShift: fast = pressed; return true;
            default: return false;
        }
    }

    internal void SyncKeyboard(Keyboard keyboard)
    {
        if (keyboard == null) return;
        bool shortcutModifier = keyboard.leftCtrlKey.isPressed || keyboard.rightCtrlKey.isPressed ||
            keyboard.leftAltKey.isPressed || keyboard.rightAltKey.isPressed ||
            keyboard.leftMetaKey.isPressed || keyboard.rightMetaKey.isPressed;
        forward = !shortcutModifier && keyboard.wKey.isPressed;
        backward = !shortcutModifier && keyboard.sKey.isPressed;
        left = !shortcutModifier && keyboard.aKey.isPressed;
        right = !shortcutModifier && keyboard.dKey.isPressed;
        down = !shortcutModifier && keyboard.qKey.isPressed;
        up = !shortcutModifier && keyboard.eKey.isPressed;
        fast = keyboard.leftShiftKey.isPressed || keyboard.rightShiftKey.isPressed;
    }
}

#endregion

#region Overlays

[Overlay(typeof(SceneView), "DimensionalShift/PlanetPainterToolbar", "Planet Prefab Painter",
    defaultDockZone = DockZone.LeftToolbar, defaultDockPosition = DockPosition.Top,
    defaultLayout = Layout.VerticalToolbar, defaultDisplay = true)]
internal sealed class PlanetPrefabPainterToolbarOverlay : ToolbarOverlay
{
    internal const string ToggleId = "DimensionalShift/PlanetPainterToggle";

    public PlanetPrefabPainterToolbarOverlay() : base(ToggleId) { }
}

[EditorToolbarElement(PlanetPrefabPainterToolbarOverlay.ToggleId)]
internal sealed class PlanetPrefabPainterToggle : EditorToolbarToggle
{
    public PlanetPrefabPainterToggle()
    {
        textIcon = "B";
        tooltip = "Planet Prefab Painter: toggle left-click painting";
        PlanetToolGuards.Silent(Refresh);
        this.RegisterValueChangedCallback(evt => PlanetToolGuards.Silent(() => PlanetPrefabPainter.SetEnabled(evt.newValue)));
        RegisterCallback<AttachToPanelEvent>(_ =>
        {
            PlanetPrefabPainter.StateChanged += Refresh;
            PlanetToolGuards.Silent(Refresh);
        });
        RegisterCallback<DetachFromPanelEvent>(_ => PlanetToolGuards.Silent(() => PlanetPrefabPainter.StateChanged -= Refresh));
    }

    private void Refresh() => SetValueWithoutNotify(PlanetPrefabPainter.Enabled);
}

[Overlay(typeof(SceneView), PlanetPrefabPainter.SettingsOverlayId, "Planet Prefab Painter Settings",
    defaultDockZone = DockZone.RightColumn, defaultDockPosition = DockPosition.Bottom,
    defaultLayout = Layout.Panel, defaultWidth = 300f, minHeight = 180f,
    defaultDisplay = false)]
internal sealed class PlanetPrefabPainterSettingsOverlay : IMGUIOverlay
{
    private static readonly string[] ModeLabels = { "Pincel", "Salto normal", "Salto largo" };
    private Vector2 scroll;

    public override void OnGUI()
    {
        try
        {
            scroll = EditorGUILayout.BeginScrollView(scroll);
            var mode = (PlanetPrefabPainter.PaintMode)EditorGUILayout.Popup("Modo",
                (int)PlanetPrefabPainter.Mode, ModeLabels);
            if (mode != PlanetPrefabPainter.Mode) PlanetPrefabPainter.SetMode(mode);
            bool jumpMode = mode != PlanetPrefabPainter.PaintMode.Brush;
            EditorGUILayout.LabelField("Prefabs", EditorStyles.boldLabel);
            for (int i = 0; i < PlanetPrefabPainter.PrefabCount; i++)
            {
                EditorGUILayout.BeginHorizontal();
                GameObject previous = PlanetPrefabPainter.GetPrefab(i);
                GameObject prefab = (GameObject)EditorGUILayout.ObjectField(previous, typeof(GameObject), false);
                if (prefab != previous) PlanetPrefabPainter.SetPrefab(i, prefab);
                if (GUILayout.Button("Remove", GUILayout.Width(65f)))
                {
                    PlanetPrefabPainter.RemovePrefab(i);
                    EditorGUILayout.EndHorizontal();
                    break;
                }
                EditorGUILayout.EndHorizontal();
                if (previous == null)
                    EditorGUILayout.HelpBox("Missing prefab asset. Replace or remove this entry.", MessageType.Warning);
            }

            GameObject add = (GameObject)EditorGUILayout.ObjectField("Add Prefab", null, typeof(GameObject), false);
            if (add != null) PlanetPrefabPainter.AddPrefab(add);
            if (GUILayout.Button("Clear Prefabs")) PlanetPrefabPainter.ClearPrefabs();

            EditorGUILayout.Space();
            Collider surface = (Collider)EditorGUILayout.ObjectField("Planet Collider", PlanetPrefabPainter.PlanetSurface, typeof(Collider), true);
            if (surface != PlanetPrefabPainter.PlanetSurface) PlanetPrefabPainter.SetSurface(surface);
            Transform center = (Transform)EditorGUILayout.ObjectField("Planet Center", PlanetPrefabPainter.PlanetCenter, typeof(Transform), true);
            if (center != PlanetPrefabPainter.PlanetCenter) PlanetPrefabPainter.SetCenter(center);
            Transform parent = (Transform)EditorGUILayout.ObjectField("Parent (Optional)", PlanetPrefabPainter.InstanceParent, typeof(Transform), true);
            if (parent != PlanetPrefabPainter.InstanceParent) PlanetPrefabPainter.SetParent(parent);
            if (GUILayout.Button("Use Planet Center as Parent")) PlanetPrefabPainter.UseCenterAsParent();

            EditorGUILayout.Space();
            if (jumpMode)
            {
                int count = PlanetPrefabPainter.PrefabCount;
                if (count > 0)
                {
                    string[] prefabNames = new string[count];
                    for (int i = 0; i < count; i++)
                    {
                        GameObject prefab = PlanetPrefabPainter.GetPrefab(i);
                        prefabNames[i] = prefab != null ? prefab.name : "(Prefab perdido)";
                    }
                    int current = PlanetPrefabPainter.GetJumpPrefabIndex();
                    int selected = EditorGUILayout.Popup("Prefab de salto", current, prefabNames);
                    if (selected != current) PlanetPrefabPainter.SetJumpPrefab(selected);
                }
                var player = (PlayerController)EditorGUILayout.ObjectField("Personaje (auto si hay uno)",
                    PlanetPrefabPainter.JumpPlayer, typeof(PlayerController), true);
                if (player != PlanetPrefabPainter.JumpPlayer) PlanetPrefabPainter.SetJumpPlayer(player);
                float elevation = EditorGUILayout.DelayedFloatField("Elevación (m)", PlanetPrefabPainter.JumpElevation);
                if (elevation != PlanetPrefabPainter.JumpElevation) PlanetPrefabPainter.SetJumpElevation(elevation);
                if (PlanetPrefabPainter.HasJumpOrigin && GUILayout.Button("Borrar salida"))
                    PlanetPrefabPainter.ClearJumpOrigin();
            }
            else
            {
                EditorGUI.BeginChangeCheck();
                float spacing = EditorGUILayout.DelayedFloatField("Drag Spacing", PlanetPrefabPainter.Spacing);
                float minScale = EditorGUILayout.DelayedFloatField("Min Scale", PlanetPrefabPainter.MinScale);
                float maxScale = EditorGUILayout.DelayedFloatField("Max Scale", PlanetPrefabPainter.MaxScale);
                if (EditorGUI.EndChangeCheck()) PlanetPrefabPainter.SetNumbers(spacing, minScale, maxScale);
            }

            string reason = PlanetPrefabPainter.SetupProblem;
            if (reason != null)
                EditorGUILayout.HelpBox(reason, MessageType.Warning);
            else if (PlanetPrefabPainter.Enabled && jumpMode)
                EditorGUILayout.HelpBox(PlanetPrefabPainter.HasJumpOrigin
                    ? "Apunta con el cursor y haz clic para colocar. Esc borra la salida."
                    : "Haz clic en el terreno o en el piso de una plataforma para marcar la salida.",
                    MessageType.Info);
            else if (PlanetPrefabPainter.Enabled)
                EditorGUILayout.HelpBox("Painting active. Left click or drag on the planet.", MessageType.Info);
            else
                EditorGUILayout.HelpBox("Enable the B toggle to paint.", MessageType.Info);
            EditorGUILayout.HelpBox(jumpMode
                ? "Alt para orbitar. Ctrl+Z deshace una colocación."
                : "Alt to orbit. Escape to stop painting. Ctrl+Z undoes a stroke. Right-click navigation stays available.",
                MessageType.None);
        }
        catch { }
        finally { PlanetToolGuards.Silent(EditorGUILayout.EndScrollView); }
    }
}

[Overlay(typeof(SceneView), "DimensionalShift/PlanetNavigationToolbar", "Planet Navigation",
    defaultDockZone = DockZone.LeftToolbar, defaultDockPosition = DockPosition.Top,
    defaultLayout = Layout.VerticalToolbar, defaultDisplay = true)]
internal sealed class PlanetSceneNavigationToolbarOverlay : ToolbarOverlay
{
    internal const string ToggleId = "DimensionalShift/PlanetNavigationToggle";

    public PlanetSceneNavigationToolbarOverlay() : base(ToggleId) { }
}

[EditorToolbarElement(PlanetSceneNavigationToolbarOverlay.ToggleId)]
internal sealed class PlanetSceneNavigationToggle : EditorToolbarToggle
{
    public PlanetSceneNavigationToggle()
    {
        textIcon = "P";
        tooltip = "Planet Navigation: toggle curved-horizon Scene View flight";
        PlanetToolGuards.Silent(Refresh);
        this.RegisterValueChangedCallback(evt => PlanetToolGuards.Silent(() => PlanetSceneNavigation.SetEnabled(evt.newValue)));
        RegisterCallback<AttachToPanelEvent>(_ =>
        {
            PlanetSceneNavigation.StateChanged += Refresh;
            PlanetToolGuards.Silent(Refresh);
        });
        RegisterCallback<DetachFromPanelEvent>(_ => PlanetToolGuards.Silent(() => PlanetSceneNavigation.StateChanged -= Refresh));
    }

    private void Refresh() => SetValueWithoutNotify(PlanetSceneNavigation.Enabled);
}

[Overlay(typeof(SceneView), PlanetSceneNavigation.SettingsOverlayId, "Planet Navigation Settings",
    defaultDockZone = DockZone.RightColumn, defaultDockPosition = DockPosition.Bottom,
    defaultLayout = Layout.Panel, defaultWidth = 265f, defaultDisplay = false)]
internal sealed class PlanetSceneNavigationSettingsOverlay : Overlay
{
    private FloatField speedField;
    private Label status;

    [MenuItem("Tools/Planet Scene Navigation Settings")]
    private static void OpenSettings()
    {
        SceneView view = SceneView.lastActiveSceneView ?? EditorWindow.GetWindow<SceneView>();
        PlanetSceneNavigation.ShowSettings(view);
    }

    public override void OnCreated()
    {
        base.OnCreated();
        PlanetSceneNavigation.SettingsChanged += RefreshSettings;
        PlanetSceneNavigation.StateChanged += RefreshStatus;
    }

    public override void OnWillBeDestroyed()
    {
        PlanetToolGuards.Silent(() => PlanetSceneNavigation.SettingsChanged -= RefreshSettings);
        PlanetToolGuards.Silent(() => PlanetSceneNavigation.StateChanged -= RefreshStatus);
        base.OnWillBeDestroyed();
    }

    public override VisualElement CreatePanelContent()
    {
        var root = new VisualElement();
        root.style.minWidth = 245f;
        root.style.paddingLeft = 6f;
        root.style.paddingRight = 6f;
        root.style.paddingTop = 5f;
        root.style.paddingBottom = 5f;

        status = new Label();
        root.Add(status);

        speedField = new FloatField("Speed (units/s)") { isDelayed = true };
        speedField.RegisterValueChangedCallback(evt => PlanetToolGuards.Silent(() => PlanetSceneNavigation.SetSpeed(evt.newValue)));
        root.Add(speedField);

        PlanetToolGuards.Silent(RefreshSettings);
        root.schedule.Execute(() => PlanetToolGuards.Silent(RefreshStatus)).Every(200);
        return root;
    }

    private void RefreshSettings()
    {
        PlanetToolGuards.Silent(() =>
        {
            if (speedField == null) return;
            speedField.SetValueWithoutNotify(PlanetSceneNavigation.GetSpeed(containerWindow as SceneView));
            PlanetToolGuards.Silent(RefreshStatus);
        });
    }

    private void RefreshStatus()
    {
        PlanetToolGuards.Silent(() =>
        {
            if (status == null) return;
            status.text = PlanetSceneNavigation.GetLocation(containerWindow as SceneView);
        });
    }
}

#endregion

#region Audio Setup

/// <summary>
/// Configures the runtime mixer asset. Group names are the contract used by
/// AudioRouting; no scene or prefab is modified.
/// </summary>
public static class PlanetAudioSetup
{
    private const string MixerPath = "Assets/Resources/Audio/Mixer.mixer";
    private const string MusicGroupName = "Music";
    private const string SfxGroupName = "SFX";
    private const float MusicGroupDb = -3f;

    private const BindingFlags Flags = BindingFlags.Public | BindingFlags.NonPublic |
                                       BindingFlags.Instance | BindingFlags.Static;

    [MenuItem("Tools/Dimensional Shift/Configure Audio Mixer")]
    private static void Configure()
    {
        ConfigureFromBatch();
    }

    /// <summary>Entry point for headless validation and menu invocation.</summary>
    public static void ConfigureFromBatch()
    {
        AudioMixer mixer = AssetDatabase.LoadAssetAtPath<AudioMixer>(MixerPath);
        if (mixer == null)
        {
            PlanetToolGuards.Fatal("Audio", "Mixer asset not found at " + MixerPath + ".", null);
            return;
        }

        try
        {
            object controller = mixer;
            object snapshot = GetMember(controller, "TargetSnapshot") ?? GetMember(controller, "targetSnapshot");
            object master = GetMember(controller, "masterGroup");
            if (snapshot == null || master == null)
            {
                PlanetToolGuards.Fatal("Audio", "Mixer controller could not be read.", null);
                return;
            }

            object music = FindGroup(controller, MusicGroupName, "Musica");
            if (music == null)
            {
                music = Call(controller, "CreateNewGroup", MusicGroupName, false);
                if (music != null) Call(controller, "AddChildToParent", music, master);
            }
            else
            {
                SetMember(music, "name", MusicGroupName);
            }

            object sfx = FindGroup(controller, SfxGroupName);
            if (sfx == null)
            {
                sfx = Call(controller, "CreateNewGroup", SfxGroupName, false);
                if (sfx != null) Call(controller, "AddChildToParent", sfx, master);
            }

            if (music != null) SetVolume(snapshot, music, MusicGroupDb);
            if (sfx != null) SetVolume(snapshot, sfx, 0f);
            EnsureSafetyEffect(mixer, snapshot, master);

            EditorUtility.SetDirty(mixer);
            AssetDatabase.SaveAssets();
            AssetDatabase.ImportAsset(MixerPath);
        }
        catch (Exception ex)
        {
            PlanetToolGuards.Fatal("Audio", "Could not configure the audio mixer.", ex);
        }
    }

    private static void EnsureSafetyEffect(UnityEngine.Object mixer, object snapshot, object master)
    {
        if (HasEffect(master, "Compressor")) return;

        object effect = CreateEffect("Compressor");
        if (effect == null) return;

        Call(effect, "PreallocateGUIDs");
        AssetDatabase.AddObjectToAsset((UnityEngine.Object)effect, mixer);
        Call(master, "InsertEffect", effect, 1);

        SetEffectParameter(snapshot, effect, "Threshold", -6f);
        SetEffectParameter(snapshot, effect, "Attack", 10f);
        SetEffectParameter(snapshot, effect, "Release", 150f);
        SetEffectParameter(snapshot, effect, "Ratio", 20f);
        SetEffectParameter(snapshot, effect, "Gain", 0f);
    }

    private static object CreateEffect(string effectName)
    {
        Type type = typeof(Editor).Assembly.GetType("UnityEditor.Audio.AudioMixerEffectController");
        return type == null ? null : Activator.CreateInstance(type, new object[] { effectName });
    }

    private static bool HasEffect(object group, string effectName)
    {
        IEnumerable effects = GetMember(group, "effects") as IEnumerable;
        if (effects == null) return false;

        foreach (object effect in effects)
        {
            if (effect != null && GetMember(effect, "effectName") as string == effectName)
                return true;
        }

        return false;
    }

    private static void SetVolume(object snapshot, object group, float decibels)
    {
        object guid = Call(group, "GetGUIDForVolume");
        if (!HasGuid(guid)) return;
        PlanetToolGuards.Silent(() => Call(snapshot, "SetValue", guid, decibels));
    }

    private static void SetEffectParameter(object snapshot, object effect, string name, float value)
    {
        object guid = Call(effect, "GetGUIDForParameter", name);
        if (!HasGuid(guid)) return;
        PlanetToolGuards.Silent(() => Call(snapshot, "SetValue", guid, value));
    }

    private static bool HasGuid(object guid)
    {
        if (guid == null) return false;
        string text = guid.ToString();
        return text.IndexOf("00000000000000000000000000000000", StringComparison.Ordinal) < 0;
    }

    private static object FindGroup(object controller, params string[] names)
    {
        IEnumerable groups = Call(controller, "GetAllAudioGroupsSlow") as IEnumerable;
        if (groups == null) return null;

        foreach (object group in groups)
        {
            string name = GetMember(group, "name") as string;
            if (name == null) continue;
            for (int i = 0; i < names.Length; i++)
            {
                if (name == names[i]) return group;
            }
        }

        return null;
    }

    private static object GetMember(object target, string memberName)
    {
        if (target == null) return null;

        for (Type type = target.GetType(); type != null; type = type.BaseType)
        {
            FieldInfo field = type.GetField(memberName, Flags);
            if (field != null) return field.GetValue(target);

            PropertyInfo property = type.GetProperty(memberName, Flags);
            if (property != null && property.CanRead && property.GetIndexParameters().Length == 0)
                return property.GetValue(target, null);
        }

        return null;
    }

    private static void SetMember(object target, string memberName, object value)
    {
        if (target == null) return;

        for (Type type = target.GetType(); type != null; type = type.BaseType)
        {
            PropertyInfo property = type.GetProperty(memberName, Flags);
            if (property != null && property.CanWrite && property.GetIndexParameters().Length == 0)
            {
                property.SetValue(target, value, null);
                return;
            }

            FieldInfo field = type.GetField(memberName, Flags);
            if (field != null)
            {
                field.SetValue(target, value);
                return;
            }
        }
    }

    private static object Call(object target, string methodName, params object[] args)
    {
        if (target == null) return null;

        for (Type type = target.GetType(); type != null; type = type.BaseType)
        {
            MethodInfo[] methods = type.GetMethods(Flags);
            for (int i = 0; i < methods.Length; i++)
            {
                MethodInfo method = methods[i];
                if (method.Name != methodName || method.GetParameters().Length != args.Length) continue;

                ParameterInfo[] parameters = method.GetParameters();
                bool compatible = true;
                for (int p = 0; p < parameters.Length; p++)
                {
                    if (args[p] != null && !parameters[p].ParameterType.IsInstanceOfType(args[p]))
                    {
                        compatible = false;
                        break;
                    }
                }

                if (compatible) return method.Invoke(target, args);
            }
        }

        return null;
    }
}

#endregion
