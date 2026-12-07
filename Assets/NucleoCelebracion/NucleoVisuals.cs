using System;
using PrimeTween;
using UnityEngine;
using UnityEngine.Rendering;
using Object = UnityEngine.Object;

internal sealed class NucleoVisuals : IDisposable
{
    private static readonly int TintId = Shader.PropertyToID("_Tint");
    private static readonly int ShapeId = Shader.PropertyToID("_Shape");
    private const int MoteCount = 8;
    private const int ShardCount = 24;

    private readonly Transform root;
    private readonly Transform model;
    private readonly MeshRenderer[] originalMeshes;
    private readonly Material material;
    private readonly Mesh quad;
    private readonly MaterialPropertyBlock properties = new MaterialPropertyBlock();
    private readonly MeshRenderer beacon, aura, shell, flash, shockwave, echo;
    private readonly MeshRenderer[] motes = new MeshRenderer[MoteCount];
    private readonly MeshRenderer[] shards = new MeshRenderer[ShardCount];
    private readonly Vector3[] shardDirections = new Vector3[ShardCount];
    private readonly Color energy, accent, highlight;
    private readonly Vector3 center;
    private readonly float hover, beaconHeight, beaconWidth;
    private Tween idleTween, celebrationTween;
    private Pose shockwavePose;
    private float idlePhase, celebrationProgress;
    private bool celebrating;

    public NucleoVisuals(Transform parent, Vector3 center, Color energy, Color accent, Color highlight,
        float hover, float beaconHeight, float beaconWidth)
    {
        this.center = center;
        this.energy = energy;
        this.accent = accent;
        this.highlight = highlight;
        this.hover = hover;
        this.beaconHeight = beaconHeight;
        this.beaconWidth = beaconWidth;

        originalMeshes = Array.FindAll(parent.GetComponentsInChildren<MeshRenderer>(),
            renderer => renderer.enabled && renderer.TryGetComponent(out MeshFilter filter) && filter.sharedMesh != null);
        root = CreateChild("Presentación del núcleo", parent);
        model = CreateChild("Cristal flotante", root);
        foreach (MeshRenderer original in originalMeshes)
        {
            Transform copy = CreateChild(original.name, model);
            copy.localPosition = parent.InverseTransformPoint(original.transform.position);
            copy.localRotation = Quaternion.Inverse(parent.rotation) * original.transform.rotation;
            copy.localScale = (parent.worldToLocalMatrix * original.localToWorldMatrix).lossyScale;
            copy.gameObject.layer = original.gameObject.layer;
            copy.gameObject.AddComponent<MeshFilter>().sharedMesh = original.GetComponent<MeshFilter>().sharedMesh;
            MeshRenderer renderer = copy.gameObject.AddComponent<MeshRenderer>();
            renderer.sharedMaterials = original.sharedMaterials;
            renderer.shadowCastingMode = original.shadowCastingMode;
            renderer.receiveShadows = original.receiveShadows;
        }

        Shader shader = Resources.Load<Shader>("NucleoCelebrationGlow");
        if (shader == null || !shader.isSupported)
            return;

        material = new Material(shader);
        quad = new Mesh { name = "Quad de energía del núcleo" };
        quad.vertices = new[] { new Vector3(-0.5f, -0.5f), new Vector3(0.5f, -0.5f),
            new Vector3(0.5f, 0.5f), new Vector3(-0.5f, 0.5f) };
        quad.uv = new[] { Vector2.zero, Vector2.right, Vector2.one, Vector2.up };
        quad.triangles = new[] { 0, 1, 2, 2, 3, 0 };
        quad.UploadMeshData(true);

        beacon = CreateGlow("Baliza");
        aura = CreateGlow("Energía");
        shell = CreateGlow("Halo contenido");
        flash = CreateGlow("Destello");
        shockwave = CreateGlow("Onda");
        echo = CreateGlow("Eco");
        for (int i = 0; i < MoteCount; ++i)
            motes[i] = CreateGlow("Chispa orbital");
        for (int i = 0; i < ShardCount; ++i)
        {
            shards[i] = CreateGlow("Fragmento");
            float azimuth = i * 2.399963f;
            float elevation = Mathf.Lerp(-0.26f, 0.85f, (i + 0.5f) / ShardCount);
            float radius = Mathf.Sqrt(1f - elevation * elevation);
            shardDirections[i] = new Vector3(Mathf.Cos(azimuth) * radius, elevation, Mathf.Sin(azimuth) * radius);
        }
    }

    public void StartIdle()
    {
        foreach (MeshRenderer renderer in originalMeshes)
            renderer.enabled = false;
        root.gameObject.SetActive(true);
        model.gameObject.SetActive(true);
        idleTween = Tween.Custom(this, 0f, 2f * Mathf.PI, 6f, (target, phase) => target.idlePhase = phase,
            Ease.Linear, cycles: -1);
    }

    public void Celebrate(Pose ground)
    {
        shockwavePose = ground;
        if (idleTween.isAlive) idleTween.Stop();
        celebrating = true;
        celebrationProgress = 0f;
        celebrationTween = Tween.Custom(this, 0f, 1f, Nucleo.CelebrationDuration,
            (target, progress) => target.celebrationProgress = progress, Ease.Linear, useUnscaledTime: true);
    }

    public void Render(float near, bool showBeacon, Camera camera)
    {
        float bob = hover * Mathf.Sin(idlePhase * 2f);
        model.localPosition = Vector3.up * bob;
        model.localRotation = Quaternion.Euler(0f, idlePhase * Mathf.Rad2Deg, 0f);

        if (!celebrating)
        {
            if (beacon != null)
            {
                if (camera != null)
                    RenderIdle(near, showBeacon, camera.transform, bob);
                else
                    beacon.enabled = false;
            }
            return;
        }

        const float burstAt = 0.17f;
        float gather = Mathf.Clamp01(celebrationProgress / burstAt);
        float burst = Mathf.InverseLerp(burstAt, 1f, celebrationProgress);
        float expansion = 1f - Mathf.Pow(1f - burst, 3f);
        model.localPosition += Vector3.up * (0.65f * gather);
        model.localScale = Vector3.one * Mathf.Lerp(1f, 0.22f, gather);
        model.gameObject.SetActive(gather < 1f);
        if (beacon == null || camera == null) return;

        Quaternion billboard = camera.transform.rotation;
        Vector3 origin = center + model.localPosition;
        float remaining = 1f - burst;
        beacon.enabled = false;
        shell.enabled = false;
        SetGlow(aura, 0f, origin, billboard, Vector2.one * Mathf.Lerp(8f, 1.7f, gather), accent, 0.9f * (1f - gather));
        for (int i = 0; i < MoteCount; i++)
        {
            float angle = idlePhase + i * (2f * Mathf.PI / MoteCount) + gather * 4f;
            Vector3 inward = new Vector3(Mathf.Cos(angle), 0.45f * Mathf.Sin(angle * 2f), Mathf.Sin(angle));
            SetGlow(motes[i], 3f, origin + inward * Mathf.Lerp(4f, 0.18f, gather), billboard,
                new Vector2(0.32f, 0.7f), highlight, 1f - gather);
        }

        bool erupted = gather >= 1f;
        SetGlow(flash, 0f, origin, billboard, Vector2.one * Mathf.Lerp(11f, 18f, expansion),
            highlight, erupted ? Mathf.Pow(remaining, 7f) * 0.92f : 0f);

        Vector3 ground = root.InverseTransformPoint(shockwavePose.position);
        SetGlow(shockwave, 4f, ground, shockwavePose.rotation, Vector2.one * Mathf.Lerp(2f, 22f, expansion),
            accent, erupted ? remaining * remaining : 0f);
        float echoProgress = Mathf.InverseLerp(0.10f, 1f, burst);
        SetGlow(echo, 4f, ground, shockwavePose.rotation,
            Vector2.one * Mathf.Lerp(2f, 17f, 1f - Mathf.Pow(1f - echoProgress, 3f)),
            energy, echoProgress > 0f ? remaining * remaining * 0.65f : 0f);

        for (int i = 0; i < ShardCount; i++)
        {
            Vector3 position = origin + shardDirections[i] * (0.25f + expansion * (5.5f + i % 4)) -
                Vector3.up * (burst * burst * 3.2f);
            Color color = i % 3 == 0 ? highlight : i % 3 == 1 ? energy : accent;
            Quaternion rotation = billboard * Quaternion.Euler(0f, 0f, i * 101f + burst * 140f);
            SetGlow(shards[i], 3f, position, rotation,
                new Vector2(0.28f, 1.15f) * (0.25f + remaining), color, erupted ? remaining : 0f);
        }
    }

    private void RenderIdle(float near, bool showBeacon, Transform camera, float bob)
    {
        float pulse = 0.86f + 0.14f * Mathf.Cos(idlePhase * 3f);
        Vector3 floatingCenter = center + Vector3.up * bob;
        if (showBeacon)
        {
            Vector3 towardCamera = Vector3.ProjectOnPlane(camera.position - root.position, root.up);
            Quaternion beaconRotation = towardCamera.sqrMagnitude > 0.01f
                ? Quaternion.LookRotation(towardCamera, root.up) : root.rotation;
            Vector3 beaconCenter = center + Vector3.up * (beaconHeight * 0.42f);
            SetGlow(beacon, 2f, beaconCenter, beaconRotation, new Vector2(beaconWidth, beaconHeight),
                Color.Lerp(energy, highlight, 0.38f), (1f - near) * pulse);
        }
        else
            beacon.enabled = false;
        SetGlow(aura, 0f, floatingCenter, camera.rotation, Vector2.one * (4.5f + pulse),
            energy, near * pulse * 0.85f);
        SetGlow(shell, 1f, floatingCenter, camera.rotation * Quaternion.Euler(25f, 30f, idlePhase * Mathf.Rad2Deg),
            Vector2.one * (2.55f + pulse), accent, near * pulse * 0.5f);

        for (int i = 0; i < MoteCount; i++)
        {
            float angle = 2f * idlePhase + i * (2f * Mathf.PI / MoteCount);
            float radius = 1.18f + 0.24f * Mathf.Sin(idlePhase + i);
            Vector3 position = floatingCenter + new Vector3(Mathf.Cos(angle) * radius,
                0.75f * Mathf.Sin(angle + i), Mathf.Sin(angle) * radius);
            SetGlow(motes[i], 3f, position, camera.rotation * Quaternion.Euler(0f, 0f, i * 43f),
                new Vector2(0.17f, 0.38f), i % 2 == 0 ? highlight : accent, near * pulse);
        }
    }

    private MeshRenderer CreateGlow(string name)
    {
        Transform child = CreateChild(name, root);
        child.gameObject.AddComponent<MeshFilter>().sharedMesh = quad;
        MeshRenderer renderer = child.gameObject.AddComponent<MeshRenderer>();
        renderer.sharedMaterial = material;
        renderer.shadowCastingMode = ShadowCastingMode.Off;
        renderer.receiveShadows = false;
        renderer.lightProbeUsage = LightProbeUsage.Off;
        renderer.reflectionProbeUsage = ReflectionProbeUsage.Off;
        renderer.enabled = false;
        return renderer;
    }

    private void SetGlow(MeshRenderer renderer, float shape, Vector3 position, Quaternion rotation,
        Vector2 size, Color color, float alpha)
    {
        renderer.enabled = alpha > 0.004f;
        if (!renderer.enabled) return;

        Transform target = renderer.transform;
        target.localPosition = position;
        target.rotation = rotation;
        target.localScale = new Vector3(size.x, size.y, 1f);
        color.a = Mathf.Clamp01(alpha);
        properties.SetColor(TintId, color);
        properties.SetFloat(ShapeId, shape);
        renderer.SetPropertyBlock(properties);
    }

    private static Transform CreateChild(string name, Transform parent)
    {
        Transform child = new GameObject(name).transform;
        child.gameObject.layer = parent.gameObject.layer;
        child.SetParent(parent, false);
        return child;
    }

    public void Hide(bool collected)
    {
        if (idleTween.isAlive) idleTween.Stop();
        if (celebrationTween.isAlive) celebrationTween.Stop();
        if (root != null)
            root.gameObject.SetActive(false);
        if (!collected)
        {
            foreach (MeshRenderer renderer in originalMeshes)
                if (renderer != null) renderer.enabled = true;
        }
    }

    public void Dispose()
    {
        if (root != null)
            Object.Destroy(root.gameObject);
        Object.Destroy(material);
        Object.Destroy(quad);
    }
}
