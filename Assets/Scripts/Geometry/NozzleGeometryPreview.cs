using UnityEngine;
using UnityEngine.UI;

public class NozzleGeometryPreview : MaskableGraphic
{
    [Header("User Geometry")]
    [SerializeField] private float outletDiameter = 10f;
    [SerializeField] private float diffuserLength = 50f;
    [SerializeField] private DiffuserProfileType diffuserProfile = DiffuserProfileType.Superelliptical;

    [Header("Fixed Preview Geometry")]
    [SerializeField] private float fixedInletDiameter;
    [SerializeField] private float fixedThroatDiameter;
    [SerializeField] private float fixedConvergingLength;

    [Header("Style")]
    [SerializeField] private Color nozzleFillColor = new Color(0.05f, 0.25f, 0.45f, 0.78f);
    [SerializeField] private Color nozzleOutlineColor = new Color(0.1f, 0.85f, 1f, 0.95f);
    [SerializeField] private Color centerlineColor = new Color(0.85f, 0.95f, 1f, 0.8f);
    [SerializeField] private Color throatMarkerColor = new Color(1f, 0.82f, 0.18f, 1f);
    [SerializeField, Min(12)] private int curveResolution = 48;

    private const float LineWidth = 2.5f;

    public void SetGeometry(NozzleGeometryData geometry)
    {
        outletDiameter = geometry.outletDiameter;
        diffuserLength = geometry.diffuserLength;
        diffuserProfile = geometry.diffuserProfile;
        fixedInletDiameter = geometry.inletDiameter > 0f ? geometry.inletDiameter : NozzleFixedGeometryConfig.InletDiameter;
        fixedThroatDiameter = geometry.throatDiameter > 0f ? geometry.throatDiameter : NozzleFixedGeometryConfig.ThroatDiameter;
        fixedConvergingLength = geometry.convergingLength > 0f ? geometry.convergingLength : NozzleFixedGeometryConfig.ConvergingLength;
        SetVerticesDirty();
    }

    protected override void OnPopulateMesh(VertexHelper vh)
    {
        vh.Clear();

        Rect rect = GetPixelAdjustedRect();
        float inletDiameter = ResolveInletDiameter();
        float throatDiameter = ResolveThroatDiameter();
        float convergingLength = ResolveConvergingLength();
        float totalLength = Mathf.Max(convergingLength + diffuserLength, 0.001f);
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
        float inletDiameter = ResolveInletDiameter();
        float throatDiameter = ResolveThroatDiameter();
        float convergingLength = ResolveConvergingLength();
        float totalLength = Mathf.Max(convergingLength + diffuserLength, 0.001f);

        if (axialLength <= convergingLength)
        {
            float t = Mathf.InverseLerp(0f, Mathf.Max(convergingLength, 0.001f), axialLength);
            return Mathf.Lerp(inletDiameter, throatDiameter, Smooth(t));
        }

        float diffuserT = Mathf.InverseLerp(convergingLength, totalLength, axialLength);
        return Mathf.Lerp(throatDiameter, outletDiameter, ShapeCurve(diffuserT));
    }

    private float ResolveInletDiameter()
    {
        return fixedInletDiameter > 0f ? fixedInletDiameter : NozzleFixedGeometryConfig.InletDiameter;
    }

    private float ResolveThroatDiameter()
    {
        return fixedThroatDiameter > 0f ? fixedThroatDiameter : NozzleFixedGeometryConfig.ThroatDiameter;
    }

    private float ResolveConvergingLength()
    {
        return fixedConvergingLength > 0f ? fixedConvergingLength : NozzleFixedGeometryConfig.ConvergingLength;
    }

    private float ShapeCurve(float t)
    {
        t = Mathf.Clamp01(t);

        switch (diffuserProfile)
        {
            case DiffuserProfileType.Superelliptical:
                return 1f - Mathf.Pow(1f - Mathf.Pow(t, 2.4f), 1f / 2.4f);
            case DiffuserProfileType.Cosine:
                return 0.5f * (1f - Mathf.Cos(Mathf.PI * t));
            case DiffuserProfileType.Conical:
                return t;
            default:
                return 1f - Mathf.Pow(1f - Mathf.Pow(t, 2.4f), 1f / 2.4f);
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
