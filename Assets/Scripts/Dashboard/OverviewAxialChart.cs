using UnityEngine;
using UnityEngine.UI;

[RequireComponent(typeof(RectTransform))]
[RequireComponent(typeof(CanvasRenderer))]
public class OverviewAxialChart : Graphic
{
    private float[] xValues;
    private float[] yValues;
    private float inletX;
    private float throatX;
    private float outletX;
    private bool hasStations;
    private bool hasDisplayYRange;
    private float displayMinY;
    private float displayMaxY;

    public void SetData(float[] x, float[] y, float inlet, float throat, float outlet)
    {
        SetData(x, y, inlet, throat, outlet, 0f, 0f, false);
    }

    public void SetData(float[] x, float[] y, float inlet, float throat, float outlet, float minY, float maxY)
    {
        SetData(x, y, inlet, throat, outlet, minY, maxY, true);
    }

    private void SetData(float[] x, float[] y, float inlet, float throat, float outlet, float minDisplayY, float maxDisplayY, bool useDisplayYRange)
    {
        xValues = x;
        yValues = y;
        inletX = inlet;
        throatX = throat;
        outletX = outlet;
        displayMinY = minDisplayY;
        displayMaxY = maxDisplayY;
        hasDisplayYRange = useDisplayYRange && !Mathf.Approximately(displayMinY, displayMaxY);
        hasStations = xValues != null && yValues != null && xValues.Length > 1 && xValues.Length == yValues.Length;
        SetVerticesDirty();
    }

    protected override void OnPopulateMesh(VertexHelper vh)
    {
        vh.Clear();

        Rect rect = GetPaddedRect(rectTransform.rect);
        DrawGrid(vh, rect);

        if (!hasStations)
            return;

        float minX;
        float maxX;
        float minY;
        float maxY;
        GetRanges(out minX, out maxX, out minY, out maxY);

        DrawStation(vh, rect, inletX, minX, maxX, new Color(0.45f, 0.9f, 1f, 0.42f), 1.7f);
        DrawStation(vh, rect, throatX, minX, maxX, new Color(1f, 1f, 1f, 0.82f), 2.7f);
        DrawStation(vh, rect, outletX, minX, maxX, new Color(0.45f, 0.9f, 1f, 0.42f), 1.7f);

        Vector2 previous = ToChartPoint(rect, xValues[0], yValues[0], minX, maxX, minY, maxY);
        for (int i = 1; i < xValues.Length; i++)
        {
            Vector2 current = ToChartPoint(rect, xValues[i], yValues[i], minX, maxX, minY, maxY);
            AddLine(vh, previous, current, 3.4f, new Color(0.1f, 0.9f, 1f, 1f));
            previous = current;
        }
    }

    private Rect GetPaddedRect(Rect rect)
    {
        const float horizontalPadding = 12f;
        const float verticalPadding = 10f;
        return new Rect(
            rect.xMin + horizontalPadding,
            rect.yMin + verticalPadding,
            Mathf.Max(1f, rect.width - horizontalPadding * 2f),
            Mathf.Max(1f, rect.height - verticalPadding * 2f));
    }

    private void DrawGrid(VertexHelper vh, Rect rect)
    {
        Color gridColor = new Color(0.65f, 0.85f, 1f, 0.12f);
        for (int i = 0; i <= 4; i++)
        {
            float x = Mathf.Lerp(rect.xMin, rect.xMax, i / 4f);
            AddLine(vh, new Vector2(x, rect.yMin), new Vector2(x, rect.yMax), 1f, gridColor);

            float y = Mathf.Lerp(rect.yMin, rect.yMax, i / 4f);
            AddLine(vh, new Vector2(rect.xMin, y), new Vector2(rect.xMax, y), 1f, gridColor);
        }
    }

    private void DrawStation(VertexHelper vh, Rect rect, float x, float minX, float maxX, Color stationColor, float thickness)
    {
        float t = Mathf.InverseLerp(minX, maxX, x);
        float chartX = Mathf.Lerp(rect.xMin, rect.xMax, t);
        AddLine(vh, new Vector2(chartX, rect.yMin), new Vector2(chartX, rect.yMax), thickness, stationColor);
    }

    private Vector2 ToChartPoint(Rect rect, float x, float y, float minX, float maxX, float minY, float maxY)
    {
        float xT = Mathf.InverseLerp(minX, maxX, x);
        float yT = Mathf.Clamp01(Mathf.InverseLerp(minY, maxY, y));
        return new Vector2(
            Mathf.Lerp(rect.xMin, rect.xMax, xT),
            Mathf.Lerp(rect.yMin, rect.yMax, yT));
    }

    private void GetRanges(out float minX, out float maxX, out float minY, out float maxY)
    {
        minX = maxX = xValues[0];
        minY = maxY = yValues[0];

        for (int i = 1; i < xValues.Length; i++)
        {
            minX = Mathf.Min(minX, xValues[i]);
            maxX = Mathf.Max(maxX, xValues[i]);
            minY = Mathf.Min(minY, yValues[i]);
            maxY = Mathf.Max(maxY, yValues[i]);
        }

        if (Mathf.Approximately(minX, maxX))
            maxX = minX + 0.0001f;

        if (hasDisplayYRange)
        {
            minY = displayMinY;
            maxY = displayMaxY;
        }

        if (Mathf.Approximately(minY, maxY))
            maxY = minY + 0.0001f;
    }

    private void AddLine(VertexHelper vh, Vector2 start, Vector2 end, float thickness, Color lineColor)
    {
        Vector2 direction = (end - start).normalized;
        if (direction.sqrMagnitude < 0.0001f)
            return;

        Vector2 normal = new Vector2(-direction.y, direction.x) * thickness * 0.5f;
        int index = vh.currentVertCount;

        vh.AddVert(start - normal, lineColor, Vector2.zero);
        vh.AddVert(start + normal, lineColor, Vector2.zero);
        vh.AddVert(end + normal, lineColor, Vector2.zero);
        vh.AddVert(end - normal, lineColor, Vector2.zero);
        vh.AddTriangle(index, index + 1, index + 2);
        vh.AddTriangle(index, index + 2, index + 3);
    }
}
