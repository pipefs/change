using UnityEngine;
using UnityEngine.UI;

[RequireComponent(typeof(CanvasRenderer))]
public sealed class NucleoHudTrail : MaskableGraphic
{
    [SerializeField, Min(1f)] private float width = 12f;
    [SerializeField, Range(0.05f, 0.5f)] private float length = 0.3f;

    private const int Segments = 20;
    private RectTransform source;
    private RectTransform destination;
    private Color tint;
    private float progress;

    public void Prepare(RectTransform from, RectTransform to, Color accent)
    {
        source = from;
        destination = to;
        tint = accent;
        SetProgress(0f);
    }

    public void SetProgress(float value)
    {
        progress = value;
        SetVerticesDirty();
    }

    public void Clear()
    {
        source = null;
        destination = null;
        SetProgress(0f);
    }

    protected override void OnPopulateMesh(VertexHelper mesh)
    {
        mesh.Clear();
        if (source == null || destination == null || progress <= 0f) return;

        Vector2 start = LocalCenter(source);
        Vector2 end = LocalCenter(destination);
        Vector2 control = (start + end) * 0.5f + Vector2.up * Mathf.Min(110f, Vector2.Distance(start, end) * 0.22f);
        float tail = Mathf.Max(0f, progress - length);

        Vector2 point = start;
        Vector2 direction = Vector2.right;
        for (int i = 0; i <= Segments; i++)
        {
            float fraction = i / (float)Segments;
            float t = Mathf.Lerp(tail, progress, fraction);
            Vector2 from = Vector2.Lerp(start, control, t);
            Vector2 to = Vector2.Lerp(control, end, t);
            point = Vector2.Lerp(from, to, t);
            direction = (to - from).normalized;
            Vector2 normal = Vector2.Perpendicular(direction) * (width * 0.5f * fraction);

            Color core = Color.Lerp(tint, Color.white, fraction * 0.65f);
            core.a = fraction * fraction;
            Color edge = core;
            edge.a = 0f;

            int index = mesh.currentVertCount;
            mesh.AddVert(point - normal, edge, Vector2.zero);
            mesh.AddVert(point, core, Vector2.zero);
            mesh.AddVert(point + normal, edge, Vector2.zero);
            if (i == 0) continue;
            mesh.AddTriangle(index - 3, index, index + 1);
            mesh.AddTriangle(index - 3, index + 1, index - 2);
            mesh.AddTriangle(index - 2, index + 1, index + 2);
            mesh.AddTriangle(index - 2, index + 2, index - 1);
        }

        Vector2 head = direction * (width * 0.65f);
        Vector2 side = Vector2.Perpendicular(direction) * (width * 0.38f);
        int headIndex = mesh.currentVertCount;
        mesh.AddVert(point + head, Color.white, Vector2.zero);
        mesh.AddVert(point + side, tint, Vector2.zero);
        mesh.AddVert(point - head, tint, Vector2.zero);
        mesh.AddVert(point - side, tint, Vector2.zero);
        mesh.AddTriangle(headIndex, headIndex + 1, headIndex + 2);
        mesh.AddTriangle(headIndex, headIndex + 2, headIndex + 3);
    }

    private Vector2 LocalCenter(RectTransform rect) =>
        rectTransform.InverseTransformPoint(rect.TransformPoint(rect.rect.center));
}
