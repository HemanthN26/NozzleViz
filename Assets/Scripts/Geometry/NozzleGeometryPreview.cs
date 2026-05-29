using UnityEngine;
using UnityEngine.UI;

public class NozzleGeometryPreview : MaskableGraphic
{
    [Header("Geometry")]
    [SerializeField] private float inletDiameter = 0.7f;
    [SerializeField] private float throatDiameter = 0.25f;
    [SerializeField] private float outletDiameter = 0.9f;
    [SerializeField] private float convergingLength = 0.6f;
    [SerializeField] private float divergingLength = 1.0f;
    [SerializeField] private GeometryProfileType profileType = GeometryProfileType.SuperElliptical;

    [Header("Style")]
    [SerializeField] private Color nozzleFillColor = new Color(0.05f, 0.25f, 0.45f, 0.78f);
    [SerializeField] private Color nozzleOutlineColor = new Color(0.1f, 0.85f, 1f, 0.95f);
    [SerializeField] private Color centerlineColor = new Color(0.85f, 0.95f, 1f, 0.8f);
    [SerializeField] private Color throatMarkerColor = new Color(1f, 0.82f, 0.18f, 1f);
    [SerializeField, Min(12)] private int curveResolution = 48;

    private const float LineWidth = 2.5f;

    public void SetGeometry(NozzleGeometryData geometry)
    {
        inletDiameter = geometry.inletDiameter;
        throatDiameter = geometry.throatDiameter;
        outletDiameter = geometry.outletDiameter;
        convergingLength = geometry.convergingLength;
        divergingLength = geometry.divergingLength;
        profileType = geometry.profileType;
        SetVerticesDirty();
    }

    protected override void OnPopulateMesh(VertexHelper vh)
    {
        vh.Clear();

        Rect rect = GetPixelAdjustedRect();
        float totalLength = Mathf.Max(convergingLength + divergingLength, 0.001f);
        float maxDiameter = Mathf.Max(inletDiameter, throatDiameter, outletDiameter, 0.001f);
        float throatX = Mathf.Lerp(rect.xMin, rect.xMax, convergingLength / totalLength);
        float verticalScale = rect.height * 0.42f / maxDiameter;
        float centerY = rect.center.y;

        Vector2[] top = new Vector2[curveResolution + 1];
        Vector2[] bottom = new Vector2[curveResolution + 1];

        for (int i = 0; i <= curveResolution; i++)
        {
            float t = i / (float)curveResolution;
            float x = Mathf.Lerp(rect.xMin, rect.xMax, t);
            float axialLength = t * totalLength;
            float diameter = EvaluateDiameter(axialLength);
            float halfHeight = diameter * verticalScale * 0.5f;

            top[i] = new Vector2(x, centerY + halfHeight);
            bottom[i] = new Vector2(x, centerY - halfHeight);
        }

        AddNozzleFill(vh, top, bottom);

        for (int i = 0; i < curveResolution; i++)
        {
            AddLine(vh, top[i], top[i + 1], LineWidth, nozzleOutlineColor);
            AddLine(vh, bottom[i], bottom[i + 1], LineWidth, nozzleOutlineColor);
        }

        AddLine(vh, new Vector2(rect.xMin, centerY), new Vector2(rect.xMax, centerY), 1.5f, centerlineColor);
        AddLine(vh, new Vector2(throatX, centerY - rect.height * 0.42f), new Vector2(throatX, centerY + rect.height * 0.42f), 2.5f, throatMarkerColor);
    }

    private float EvaluateDiameter(float axialLength)
    {
        float totalLength = Mathf.Max(convergingLength + divergingLength, 0.001f);

        if (axialLength <= convergingLength)
        {
            float t = Mathf.InverseLerp(0f, Mathf.Max(convergingLength, 0.001f), axialLength);
            return Mathf.Lerp(inletDiameter, throatDiameter, ShapeCurve(t, true));
        }

        float divergingT = Mathf.InverseLerp(convergingLength, totalLength, axialLength);
        return Mathf.Lerp(throatDiameter, outletDiameter, ShapeCurve(divergingT, false));
    }

    private float ShapeCurve(float t, bool converging)
    {
        t = Mathf.Clamp01(t);

        switch (profileType)
        {
            case GeometryProfileType.SuperElliptical:
                return 1f - Mathf.Pow(1f - Mathf.Pow(t, 2.4f), 1f / 2.4f);
            case GeometryProfileType.Elliptical:
                return Mathf.Sin(t * Mathf.PI * 0.5f);
            case GeometryProfileType.InverseSin:
                return Mathf.Asin(t) / (Mathf.PI * 0.5f);
            case GeometryProfileType.CubicHermite:
            default:
                return Smooth(t);
        }
    }

    private static float Smooth(float t)
    {
        return t * t * (3f - 2f * t);
    }

    private void AddNozzleFill(VertexHelper vh, Vector2[] top, Vector2[] bottom)
    {
        int startIndex = vh.currentVertCount;

        for (int i = 0; i < top.Length; i++)
        {
            vh.AddVert(top[i], nozzleFillColor, Vector2.zero);
            vh.AddVert(bottom[i], nozzleFillColor, Vector2.zero);
        }

        for (int i = 0; i < top.Length - 1; i++)
        {
            int a = startIndex + i * 2;
            int b = a + 1;
            int c = a + 2;
            int d = a + 3;

            vh.AddTriangle(a, c, b);
            vh.AddTriangle(c, d, b);
        }
    }

    private void AddLine(VertexHelper vh, Vector2 start, Vector2 end, float width, Color lineColor)
    {
        Vector2 direction = (end - start).normalized;
        Vector2 normal = new Vector2(-direction.y, direction.x) * width * 0.5f;

        int index = vh.currentVertCount;
        vh.AddVert(start - normal, lineColor, Vector2.zero);
        vh.AddVert(start + normal, lineColor, Vector2.zero);
        vh.AddVert(end + normal, lineColor, Vector2.zero);
        vh.AddVert(end - normal, lineColor, Vector2.zero);

        vh.AddTriangle(index, index + 1, index + 2);
        vh.AddTriangle(index, index + 2, index + 3);
    }
}
