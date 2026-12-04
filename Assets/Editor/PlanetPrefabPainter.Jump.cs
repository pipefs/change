using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;
using UnityEngine.SceneManagement;

public static partial class PlanetPrefabPainter
{
    internal enum PaintMode { Brush, NormalJump, LongJump }

    private const float MinimumHeading = 0.001f;
    private const float MaximumFlightTime = 10f;
    private const string JumpUndoName = "Place Jump Platform";
    private static readonly List<Vector3> jumpPath = new();
    private static readonly RaycastHit[] jumpPickHits = new RaycastHit[64];
    private static readonly Vector3[] landingOutline = new Vector3[5];
    private static JumpOrigin jumpOrigin;
    private static PlayerController jumpPlayer;
    private static PlayerController[] scenePlayers;

    private readonly struct JumpOrigin
    {
        internal readonly Transform Anchor;
        internal readonly Collider Collider;
        internal readonly PlatformOrientationSurface Platform;
        private readonly Vector3 localPoint;
        internal Vector3 Point => Anchor.TransformPoint(localPoint);

        internal JumpOrigin(Transform anchor, Vector3 point, Collider collider = null,
            PlatformOrientationSurface platform = null)
        {
            Anchor = anchor;
            Collider = collider;
            Platform = platform;
            localPoint = anchor.InverseTransformPoint(point);
        }
    }

    private readonly struct JumpSetup
    {
        internal readonly GameObject Prefab;
        internal readonly PlatformOrientationSurface Floor;
        internal readonly Planet Planet;
        internal readonly PlayerController Player;

        internal JumpSetup(GameObject prefab, PlatformOrientationSurface floor,
            Planet planet, PlayerController player)
        {
            Prefab = prefab;
            Floor = floor;
            Planet = planet;
            Player = player;
        }
    }

    internal static PaintMode Mode => settings.mode;
    internal static float JumpElevation => settings.jumpElevation;
    internal static PlayerController JumpPlayer => jumpPlayer;

    internal static void SetMode(PaintMode mode)
    {
        bool switchingJumpType = settings.mode != PaintMode.Brush && mode != PaintMode.Brush;
        settings.mode = mode;
        SettingsChanged(preserveJumpOrigin: switchingJumpType);
    }

    internal static void SetJumpPlayer(PlayerController player)
    {
        jumpPlayer = player;
        SaveReference(player, out settings.jumpPlayerGlobalId, out settings.jumpPlayerInstanceId);
        SettingsChanged();
    }

    internal static void SetJumpElevation(float value)
    {
        if (!Finite(value)) return;
        settings.jumpElevation = Mathf.Max(0f, value);
        SaveState();
        NotifyChanged();
    }

    internal static int GetJumpPrefabIndex()
    {
        int selected = settings.prefabGuids.IndexOf(settings.jumpPrefabGuid);
        if (selected >= 0) return selected;

        for (int i = 0; i < PrefabCount; i++)
        {
            if (ValidPrefab(GetPrefab(i)))
                return i;
        }
        return PrefabCount == 0 ? -1 : 0;
    }

    internal static void SetJumpPrefab(int index)
    {
        if (index < 0 || index >= PrefabCount) return;
        settings.jumpPrefabGuid = settings.prefabGuids[index];
        SaveState();
        NotifyChanged();
    }

    internal static bool HasJumpOrigin => jumpOrigin.Anchor != null;

    internal static void ClearJumpOrigin()
    {
        if (!HasJumpOrigin && jumpPath.Count == 0) return;
        jumpOrigin = default;
        jumpPath.Clear();
        NotifyChanged();
    }

    private static Bounds GetPrefabBounds(GameObject prefab)
    {
        Bounds result = default;
        bool initialized = false;
        Matrix4x4 toRoot = prefab.transform.worldToLocalMatrix;
        foreach (Collider collider in prefab.GetComponentsInChildren<Collider>())
        {
            if (!collider.enabled || collider.isTrigger) continue;
            Bounds local;
            switch (collider)
            {
                case BoxCollider box:
                    local = new Bounds(box.center, box.size);
                    break;
                case SphereCollider sphere:
                    local = new Bounds(sphere.center, Vector3.one * (2f * sphere.radius));
                    break;
                case CapsuleCollider capsule:
                    Vector3 size = Vector3.one * (2f * capsule.radius);
                    size[capsule.direction] = Mathf.Max(capsule.height, size[capsule.direction]);
                    local = new Bounds(capsule.center, size);
                    break;
                case MeshCollider mesh when mesh.sharedMesh != null:
                    local = mesh.sharedMesh.bounds;
                    break;
                default:
                    continue;
            }
            Include(local, toRoot * collider.transform.localToWorldMatrix);
        }
        if (initialized) return result;

        // Visual-only prefabs still have a placement footprint. With no usable
        // geometry, the default bounds leave the landing aligned to the pivot.
        foreach (Renderer renderer in prefab.GetComponentsInChildren<Renderer>())
        {
            if (renderer.enabled)
                Include(renderer.localBounds, toRoot * renderer.localToWorldMatrix);
        }
        return result;

        void Include(Bounds local, Matrix4x4 matrix)
        {
            Vector3 x = matrix.MultiplyVector(Vector3.right * local.extents.x);
            Vector3 y = matrix.MultiplyVector(Vector3.up * local.extents.y);
            Vector3 z = matrix.MultiplyVector(Vector3.forward * local.extents.z);
            Vector3 extents = new(Extent(Vector3.right, x, y, z),
                Extent(Vector3.up, x, y, z), Extent(Vector3.forward, x, y, z));
            Vector3 center = matrix.MultiplyPoint3x4(local.center);
            if (!Finite(center) || !Finite(extents)) return;
            if (!initialized)
            {
                result = new Bounds(center, 2f * extents);
                initialized = true;
            }
            else
            {
                result.Encapsulate(center - extents);
                result.Encapsulate(center + extents);
            }
        }
    }

    private static float Extent(Vector3 axis, Vector3 x, Vector3 y, Vector3 z) =>
        Mathf.Abs(Vector3.Dot(axis, x)) + Mathf.Abs(Vector3.Dot(axis, y)) + Mathf.Abs(Vector3.Dot(axis, z));

    private static string GetJumpSetup(out JumpSetup setup)
    {
        setup = default;
        Planet planet = planetCenter.GetComponent<Planet>();
        if (planet == null) planet = planetSurface.GetComponentInParent<Planet>();
        if (planet == null || planet.gameObject.scene != planetSurface.gameObject.scene ||
            !planet.isActiveAndEnabled || !Finite(planet.GravityStrength) || planet.GravityStrength <= 0f)
            return "Configura un planeta activo con gravedad y un collider en la misma escena.";

        PlayerController player = jumpPlayer;
        if (player == null)
        {
            scenePlayers ??= UnityEngine.Object.FindObjectsByType<PlayerController>(
                FindObjectsInactive.Exclude, FindObjectsSortMode.None);
            foreach (PlayerController candidate in scenePlayers)
            {
                if (candidate == null || !candidate.isActiveAndEnabled) continue;
                if (player != null) return "Hay varios personajes. Selecciona el PlayerController.";
                player = candidate;
            }
        }
        if (!SceneObject(player) || !player.isActiveAndEnabled)
            return "Selecciona un PlayerController activo en la escena.";
        bool longJump = settings.mode == PaintMode.LongJump;
        if (!player.GetJumpPreviewSettings(longJump).CanJump)
            return longJump ? "El salto largo está desactivado o no tiene alcance."
                : "El personaje necesita altura de salto y velocidad de movimiento.";

        GameObject prefab = GetPrefab(GetJumpPrefabIndex());
        if (!ValidPrefab(prefab)) return "Elige un prefab válido.";
        var floor = prefab.GetComponentInChildren<PlatformOrientationSurface>();
        setup = new JumpSetup(prefab, floor != null && floor.enabled ? floor : null, planet, player);
        return null;
    }

    private static void OnJumpSceneGUI(SceneView view, Event e, JumpSetup setup)
    {
        if (e.type == EventType.MouseMove || e.type == EventType.MouseDrag)
        {
            view.Repaint();
            return;
        }
        bool click = e.type == EventType.MouseDown && e.button == 0;
        if (e.type != EventType.Layout && e.type != EventType.Repaint && !click) return;

        Ray aim = HandleUtility.GUIPointToWorldRay(e.mousePosition);
        if (HasJumpOrigin && !ValidJumpOrigin()) ClearJumpOrigin();
        bool canStart = TryPickJumpOrigin(aim, setup.Planet, out JumpOrigin hovered);
        if (e.type == EventType.Layout)
        {
            if (canStart || HasJumpOrigin)
                HandleUtility.AddDefaultControl(GUIUtility.GetControlID(FocusType.Passive));
            return;
        }

        if (!HasJumpOrigin)
        {
            if (!canStart) return;
            if (click)
            {
                jumpOrigin = hovered;
                e.Use();
                view.Repaint();
            }
            else DrawJumpPoint(hovered.Point, GetOriginUp(hovered, setup.Planet), "Salida");
            return;
        }

        bool valid = TryFindLanding(setup, aim, hovered, out Pose placement, out Vector3 landing, out string reason);
        if (click)
        {
            e.Use();
            if (valid) PlaceJumpPlatform(setup, placement, landing);
            return;
        }
        DrawJumpPreview(valid, landing, reason, setup.Planet);
    }

    private static bool TryPickJumpOrigin(Ray aim, Planet planet, out JumpOrigin origin)
    {
        origin = default;
        float nearest = float.PositiveInfinity;
        if (planetSurface.Raycast(aim, out RaycastHit terrainHit, Mathf.Infinity))
        {
            origin = new JumpOrigin(planetSurface.transform, terrainHit.point, planetSurface);
            nearest = terrainHit.distance;
        }

        PhysicsScene physicsScene = planetSurface.gameObject.scene.GetPhysicsScene();
        int count = physicsScene.Raycast(aim.origin, aim.direction, jumpPickHits, nearest,
            Physics.AllLayers, QueryTriggerInteraction.Ignore);
        for (int i = 0; i < count; i++)
        {
            RaycastHit hit = jumpPickHits[i];
            if (hit.distance >= nearest || hit.collider.gameObject.scene != planetSurface.gameObject.scene ||
                hit.collider.GetComponentInParent<PlayerController>() != null)
                continue;
            var floor = hit.collider.GetComponentInParent<PlatformOrientationSurface>();
            if (floor != null && !floor.isActiveAndEnabled) floor = null;
            bool walkable = floor != null
                ? floor.TryGetFloorUp(hit.normal, hit.point, hit.point + floor.FloorUp, out _)
                : Vector3.Dot(hit.normal, planet.GetUpDirection(hit.point)) > 0.5f;
            if (!walkable) continue;
            nearest = hit.distance;
            origin = new JumpOrigin(hit.collider.transform, hit.point, hit.collider, floor);
        }
        return origin.Anchor != null;
    }

    private static bool ValidJumpOrigin() =>
        jumpOrigin.Anchor.gameObject.activeInHierarchy &&
        (jumpOrigin.Collider == null || jumpOrigin.Collider.enabled);

    private static Vector3 GetOriginUp(JumpOrigin origin, Planet planet) =>
        origin.Platform != null && origin.Platform.isActiveAndEnabled
            ? origin.Platform.FloorUp : planet.GetUpDirection(origin.Point);

    private static bool TryFindLanding(JumpSetup setup, Ray aim, JumpOrigin hovered, out Pose placement,
        out Vector3 landing, out string reason)
    {
        placement = default;
        landing = default;
        jumpPath.Clear();
        Vector3 origin = jumpOrigin.Point;
        Vector3 launchUp = GetOriginUp(jumpOrigin, setup.Planet);
        jumpPath.Add(origin);

        // Use the point on the planet or platform under the cursor. When aiming
        // beyond the silhouette, use the tangent plane at the departure.
        Vector3 target;
        if (hovered.Anchor != null) target = hovered.Point;
        else if (new Plane(launchUp, origin).Raycast(aim, out float distance)) target = aim.GetPoint(distance);
        else
        {
            reason = "Apunta en la dirección del salto.";
            return false;
        }
        Vector3 forward = Vector3.ProjectOnPlane(target - origin, launchUp);
        if (forward.sqrMagnitude < MinimumHeading * MinimumHeading)
        {
            reason = "Aleja el cursor de la salida para apuntar.";
            return false;
        }
        forward.Normalize();

        Bounds prefabBounds = GetPrefabBounds(setup.Prefab);
        var tuning = setup.Player.GetJumpPreviewSettings(settings.mode == PaintMode.LongJump);
        CapsuleCollider capsule = setup.Player.GetComponent<CapsuleCollider>();
        Rigidbody body = setup.Player.GetComponent<Rigidbody>();
        float halfHeight = PlayerGround.CapsuleGeometry.FromCollider(capsule, capsule.height,
            capsule.center).HalfHeight;
        float dt = Time.fixedDeltaTime;
        float gravity = setup.Planet.GravityStrength;
        float damping = Mathf.Max(0f, 1f - body.linearDamping * dt);
        Vector3 center = origin + launchUp * halfHeight;
        Vector3 up = launchUp;
        Vector3 velocity = forward * tuning.ForwardSpeed + up * tuning.TakeoffSpeed(gravity);
        Vector3 foot = origin;
        var launchPlatform = jumpOrigin.Platform;
        if (launchPlatform != null && !launchPlatform.isActiveAndEnabled) launchPlatform = null;
        Collider[] floorColliders = launchPlatform != null
            ? launchPlatform.GetComponentsInChildren<Collider>()
            : jumpOrigin.Collider != planetSurface ? jumpOrigin.Anchor.GetComponentsInChildren<Collider>()
                : Array.Empty<Collider>();
        float withoutFloor = 0f;

        var terrainBounds = planetSurface.bounds;
        float rayStart = Vector3.Distance(terrainBounds.center, setup.Planet.transform.position) +
            terrainBounds.extents.magnitude + 1f;
        float previousClearance = float.NaN;
        if (TryGetLandingSurface(setup, prefabBounds, foot, rayStart, out _, out _, out float clearance))
            previousClearance = clearance;
        int steps = Mathf.Min(2048, Mathf.CeilToInt(MaximumFlightTime / dt));
        for (int i = 0; i < steps; i++)
        {
            if (i > 0 && launchPlatform != null)
            {
                withoutFloor = tuning.HasLaunchFloorBelow(launchPlatform, floorColliders, center, halfHeight)
                    ? 0f : withoutFloor + dt;
                if (withoutFloor >= tuning.PlatformExitDelay) launchPlatform = null;
            }
            Vector3 nextUp = launchPlatform != null ? launchUp : setup.Planet.GetUpDirection(center);
            forward = Vector3.ProjectOnPlane(Quaternion.FromToRotation(up, nextUp) * forward, nextUp).normalized;
            up = nextUp;
            float verticalSpeed = Vector3.Dot(velocity, up);
            if (i > 0) velocity = tuning.ApplyAirControl(velocity, forward, up, dt);
            velocity = (velocity - up * (gravity * tuning.GravityMultiplier(verticalSpeed, i == 0) * dt)) * damping;
            center += velocity * dt;

            Vector3 nextFoot = center - up * halfHeight;
            Vector3 segment = nextFoot - foot;
            float length = segment.magnitude;
            if (length < 0.000001f) continue;
            Ray step = new Ray(foot, segment / length);
            bool touchesTerrain = planetSurface.Raycast(step, out RaycastHit hit, length);
            Vector3 end = touchesTerrain ? hit.point : nextFoot;
            jumpPath.Add(end);

            bool canLand = TryGetLandingSurface(setup, prefabBounds, end, rayStart, out _, out _, out clearance);
            if (canLand && previousClearance >= 0f && clearance <= (touchesTerrain ? 0.002f : 0f)
                && Vector3.Dot(velocity, setup.Planet.GetUpDirection(end)) < 0f)
            {
                Vector3 low = foot;
                Vector3 high = end;
                for (int refine = 0; refine < 8; refine++)
                {
                    Vector3 middle = (low + high) * 0.5f;
                    if (!TryGetLandingSurface(setup, prefabBounds, middle, rayStart, out _, out _, out float gap) ||
                        gap > 0f)
                        low = middle;
                    else
                        high = middle;
                }
                if (HitsLaunchFloor(floorColliders, step, Vector3.Distance(foot, high), up))
                {
                    reason = "El salto vuelve a tocar la plataforma de salida.";
                    return false;
                }
                // The landing point and outline are evaluated from the same pose.
                TryGetLandingSurface(setup, prefabBounds, high, rayStart, out placement, out landing, out _);
                jumpPath[jumpPath.Count - 1] = landing;
                reason = null;
                return true;
            }
            if (touchesTerrain || HitsLaunchFloor(floorColliders, step, length, up))
                break;
            previousClearance = canLand ? clearance : float.NaN;
            foot = nextFoot;
        }
        reason = "El salto no alcanza un aterrizaje a esta elevación.";
        return false;
    }

    private static bool HitsLaunchFloor(Collider[] colliders, Ray step, float distance, Vector3 up)
    {
        if (Vector3.Dot(step.direction, up) >= 0f) return false;
        foreach (Collider collider in colliders)
        {
            if (collider != null && collider.enabled && !collider.isTrigger &&
                collider.Raycast(step, out RaycastHit hit, distance) && Vector3.Dot(hit.normal, up) > 0.5f)
                return true;
        }
        return false;
    }

    private static bool TryGetLandingSurface(JumpSetup setup, Bounds prefabBounds, Vector3 point, float rayStart,
        out Pose pose, out Vector3 landing, out float clearance)
    {
        pose = default;
        landing = default;
        clearance = float.NaN;
        Vector3 center = setup.Planet.transform.position;
        Vector3 radial = point - center;
        float radius = radial.magnitude;
        if (radius < 0.001f) return false;
        Vector3 up = radial / radius;
        float castStart = Mathf.Max(rayStart, radius + 1f);
        if (!planetSurface.Raycast(new Ray(center + up * castStart, -up), out RaycastHit ground, castStart))
            return false;

        Transform root = setup.Prefab.transform;
        Transform parent = instanceParent != null ? instanceParent : planetCenter;
        Vector3 prefabUp = setup.Floor != null ? setup.Floor.FloorUp : root.up;
        Quaternion rotation = Quaternion.FromToRotation(prefabUp, up) * root.rotation;
        Quaternion localRotation = Quaternion.Inverse(parent.rotation) * rotation;
        Matrix4x4 basis = parent.localToWorldMatrix *
            Matrix4x4.TRS(Vector3.zero, localRotation, root.localScale);
        Vector3 extents = prefabBounds.extents;
        Vector3 x = basis.MultiplyVector(Vector3.right * extents.x);
        Vector3 y = basis.MultiplyVector(Vector3.up * extents.y);
        Vector3 z = basis.MultiplyVector(Vector3.forward * extents.z);
        float halfHeight = Extent(up, x, y, z);
        Vector3 right = Vector3.ProjectOnPlane(rotation * Vector3.right, up).normalized;
        if (right.sqrMagnitude < 0.001f)
            right = Vector3.ProjectOnPlane(rotation * Vector3.forward, up).normalized;
        Vector3 forward = Vector3.Cross(right, up);
        Vector3 width = right * Mathf.Max(0.05f, Extent(right, x, y, z));
        Vector3 depth = forward * Mathf.Max(0.05f, Extent(forward, x, y, z));

        Vector3 boundsCenterOffset = basis.MultiplyVector(prefabBounds.center);
        Vector3 bottom = ground.point + up * settings.jumpElevation;
        landing = bottom + 2f * halfHeight * up;
        pose = new Pose(landing - boundsCenterOffset - halfHeight * up, rotation);
        clearance = Vector3.Dot(point - landing, up);
        landingOutline[0] = landing - width - depth;
        landingOutline[1] = landing + width - depth;
        landingOutline[2] = landing + width + depth;
        landingOutline[3] = landing - width + depth;
        landingOutline[4] = landingOutline[0];
        return true;
    }

    private static void PlaceJumpPlatform(JumpSetup setup, Pose pose, Vector3 landing)
    {
        StartStroke(JumpUndoName);
        if (!strokeActive) return;
        GameObject instance = SpawnPrefab(setup.Prefab, pose.position, pose.rotation,
            setup.Prefab.transform.localScale, JumpUndoName);
        FinishStroke();
        if (instance != null)
        {
            Physics.SyncTransforms();
            var floor = instance.GetComponentInChildren<PlatformOrientationSurface>();
            jumpOrigin = new JumpOrigin(instance.transform, landing, platform: floor);
        }
        else
            ClearJumpOrigin();
        NotifyChanged();
    }

    private static void DrawJumpPoint(Vector3 point, Vector3 up, string label)
    {
        Handles.DrawWireDisc(point, up, HandleUtility.GetHandleSize(point) * 0.07f);
        Handles.Label(point, label);
    }

    private static void DrawJumpPreview(bool valid, Vector3 landing, string reason, Planet planet)
    {
        Color previous = Handles.color;
        Handles.color = valid
            ? (settings.mode == PaintMode.LongJump ? new Color(1f, 0.7f, 0.25f) : Color.cyan)
            : new Color(1f, 0.38f, 0.3f);
        try
        {
            Vector3 origin = jumpOrigin.Point;
            DrawJumpPoint(origin, GetOriginUp(jumpOrigin, planet), "Salida");
            for (int i = 1; i < jumpPath.Count; i++)
                Handles.DrawLine(jumpPath[i - 1], jumpPath[i], 2f);
            if (valid)
            {
                Handles.DrawAAPolyLine(3f, landingOutline);
                Handles.Label(landing, $"Aterrizaje · {Vector3.Distance(origin, landing):0.0} m");
            }
            else
                Handles.Label(jumpPath[jumpPath.Count - 1], reason);
        }
        finally { Handles.color = previous; }
    }
}
