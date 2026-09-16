using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

[RequireComponent(typeof(RectTransform))]
[RequireComponent(typeof(CanvasRenderer))]
public class OverviewScientificPlotOverlay : MaskableGraphic
{
    private const int TickCount = 5;
    private const float StationTolerance = 0.0001f;

    private SolverResponse response;
    private CFDScalarFieldRenderer rendererSource;
    private readonly List<TMP_Text> labels = new List<TMP_Text>();

    public void SetData(SolverResponse solverResponse, CFDScalarFieldRenderer scalarRenderer)
    {
        response = solverResponse;
        rendererSource = scalarRenderer;
        raycastTarget = false;
        SetVerticesDirty();
        RebuildLabels();
    }

    protected override void OnPopulateMesh(VertexHelper vh)
    {
        vh.Clear();
        if (response == null || !TryGetBounds(out float minX, out float maxX, out float minY, out float maxY))
            return;

        Color axisColor = new Color(0.78f, 0.94f, 1f, 0.62f);
        Color gridColor = new Color(0.6f, 0.82f, 1f, 0.12f);
        Color wallColor = new Color(0.96f, 1f, 1f, 0.86f);
        Color plumeColor = new Color(0.78f, 0.9f, 1f, 0.42f);
        Color exitColor = new Color(1f, 1f, 1f, 0.56f);
        Color centerColor = new Color(1f, 1f, 1f, 0.24f);

        for (int i = 0; i < TickCount; i++)
        {
            float t = TickCount == 1 ? 0f : i / (float)(TickCount - 1);
            float x = Mathf.Lerp(minX, maxX, t);
            AddLine(vh, SourceToLocal(x, minY), SourceToLocal(x, maxY), 1f, gridColor);

            float y = Mathf.Lerp(minY, maxY, t);
            AddLine(vh, SourceToLocal(minX, y), SourceToLocal(maxX, y), 1f, gridColor);
        }

        AddLine(vh, SourceToLocal(minX, minY), SourceToLocal(maxX, minY), 1.5f, axisColor);
        AddLine(vh, SourceToLocal(minX, minY), SourceToLocal(minX, maxY), 1.5f, axisColor);
        if (minY < 0f && maxY > 0f)
            AddLine(vh, SourceToLocal(minX, 0f), SourceToLocal(maxX, 0f), 1.1f, centerColor);

        DrawNozzleWalls(vh, wallColor);
        DrawPlumeBoundary(vh, plumeColor);

        float exitX = GetNozzleExitX();
        if (IsFinite(exitX))
            AddDashedLine(vh, SourceToLocal(exitX, minY), SourceToLocal(exitX, maxY), 6f, 4f, 1.3f, exitColor);
    }

    private void DrawNozzleWalls(VertexHelper vh, Color wallColor)
    {
        List<StationEnvelope> stations = BuildNozzleEnvelope();
        for (int i = 1; i < stations.Count; i++)
        {
            AddLine(vh, SourceToLocal(stations[i - 1].x, stations[i - 1].radius), SourceToLocal(stations[i].x, stations[i].radius), 2.2f, wallColor);
            AddLine(vh, SourceToLocal(stations[i - 1].x, -stations[i - 1].radius), SourceToLocal(stations[i].x, -stations[i].radius), 2.2f, wallColor);
        }
    }

    private void DrawPlumeBoundary(VertexHelper vh, Color plumeColor)
    {
        List<StationEnvelope> plume = BuildPlumeEnvelope();
        for (int i = 1; i < plume.Count; i++)
        {
            AddDashedLine(vh, SourceToLocal(plume[i - 1].x, plume[i - 1].radius), SourceToLocal(plume[i].x, plume[i].radius), 8f, 5f, 1.3f, plumeColor);
            AddDashedLine(vh, SourceToLocal(plume[i - 1].x, -plume[i - 1].radius), SourceToLocal(plume[i].x, -plume[i].radius), 8f, 5f, 1.3f, plumeColor);
        }
    }

    private void RebuildLabels()
    {
        for (int i = 0; i < labels.Count; i++)
        {
            if (labels[i] != null)
                Destroy(labels[i].gameObject);
        }
        labels.Clear();

        if (!isActiveAndEnabled || response == null || !TryGetBounds(out float minX, out float maxX, out float minY, out float maxY))
            return;

        for (int i = 0; i < TickCount; i++)
        {
            float t = TickCount == 1 ? 0f : i / (float)(TickCount - 1);
            float x = Mathf.Lerp(minX, maxX, t);
            TMP_Text xLabel = CreateLabel(FormatAxisValue(x), 9, TextAlignmentOptions.Center);
            xLabel.rectTransform.anchoredPosition = SourceToLocal(x, minY) + new Vector2(0f, -16f);

            float y = Mathf.Lerp(minY, maxY, t);
            TMP_Text yLabel = CreateLabel(FormatAxisValue(y), 9, TextAlignmentOptions.Right);
            yLabel.rectTransform.anchoredPosition = SourceToLocal(minX, y) + new Vector2(-12f, 0f);
        }

        TMP_Text xAxis = CreateLabel("Axial position x", 10, TextAlignmentOptions.Center);
        xAxis.rectTransform.anchoredPosition = SourceToLocal((minX + maxX) * 0.5f, minY) + new Vector2(0f, -32f);
        TMP_Text yAxis = CreateLabel("Radial position r", 10, TextAlignmentOptions.Center);
        yAxis.rectTransform.anchoredPosition = SourceToLocal(minX, (minY + maxY) * 0.5f) + new Vector2(-44f, 0f);
        yAxis.rectTransform.localEulerAngles = new Vector3(0f, 0f, 90f);

        float exitX = GetNozzleExitX();
        if (IsFinite(exitX))
        {
            TMP_Text exitLabel = CreateLabel("Exit", 9, TextAlignmentOptions.Center);
            exitLabel.rectTransform.anchoredPosition = SourceToLocal(exitX, maxY) + new Vector2(0f, 12f);
        }
    }

    private TMP_Text CreateLabel(string value, int fontSize, TextAlignmentOptions alignment)
    {
        GameObject go = new GameObject("ScientificAxisLabel", typeof(RectTransform), typeof(TextMeshProUGUI));
        go.transform.SetParent(transform, false);
        TMP_Text text = go.GetComponent<TMP_Text>();
        text.text = value;
        text.fontSize = fontSize;
        text.alignment = alignment;
        text.color = new Color(0.78f, 0.91f, 1f, 0.78f);
        text.raycastTarget = false;
        text.enableWordWrapping = false;
        text.rectTransform.sizeDelta = new Vector2(92f, 16f);
        labels.Add(text);
        return text;
    }

    private bool TryGetBounds(out float minX, out float maxX, out float minY, out float maxY)
    {
        if (rendererSource != null && rendererSource.TryGetCurrentSourceBounds(out minX, out maxX, out minY, out maxY))
            return true;

        minX = maxX = minY = maxY = 0f;
        return false;
    }

    private Vector2 SourceToLocal(float x, float y)
    {
        if (rendererSource != null && rendererSource.TrySourceToViewportLocal(x, y, out Vector2 local))
            return local;

        return Vector2.zero;
    }

    private float GetNozzleExitX()
    {
        if (HasExactCEEMesh())
        {
            CEEMeshBlock ceeMesh = response.ceeMesh;
            int exitColumn = Mathf.Clamp(ceeMesh.nxNozzle, 0, ceeMesh.nx);
            int exitIndex = GetCEENodeIndex(ceeMesh, 0, exitColumn);
            return ceeMesh.nodeX[exitIndex];
        }

        if (response == null || response.points == null || response.points.Length == 0)
            return float.NaN;

        float maxX = float.MinValue;
        for (int i = 0; i < response.points.Length; i++)
        {
            SolverPoint point = response.points[i];
            if (point != null && IsFinite(point.x))
                maxX = Mathf.Max(maxX, point.x);
        }

        return maxX == float.MinValue ? float.NaN : maxX;
    }

    private List<StationEnvelope> BuildNozzleEnvelope()
    {
        if (HasExactCEEMesh())
            return BuildExactCEEMeshEnvelope(0, Mathf.Clamp(response.ceeMesh.nxNozzle, 0, response.ceeMesh.nx));

        List<SolverPoint> sorted = new List<SolverPoint>();
        if (response != null && response.points != null)
            sorted.AddRange(response.points);
        sorted.Sort(CompareByXThenAbsY);
        return BuildEnvelope(sorted);
    }

    private List<StationEnvelope> BuildPlumeEnvelope()
    {
        if (HasExactCEEMesh())
            return BuildExactCEEMeshEnvelope(Mathf.Clamp(response.ceeMesh.nxNozzle, 0, response.ceeMesh.nx), response.ceeMesh.nx);

        List<SolverPoint> sorted = new List<SolverPoint>();
        if (response != null && response.plumePoints != null)
            sorted.AddRange(response.plumePoints);
        sorted.Sort(CompareByXThenAbsY);
        return BuildEnvelope(sorted);
    }

    private List<StationEnvelope> BuildExactCEEMeshEnvelope(int startColumn, int endColumn)
    {
        List<StationEnvelope> envelope = new List<StationEnvelope>();
        CEEMeshBlock ceeMesh = response.ceeMesh;
        int firstColumn = Mathf.Clamp(Mathf.Min(startColumn, endColumn), 0, ceeMesh.nx);
        int lastColumn = Mathf.Clamp(Mathf.Max(startColumn, endColumn), 0, ceeMesh.nx);

        for (int i = firstColumn; i <= lastColumn; i++)
        {
            int lowerIndex = GetCEENodeIndex(ceeMesh, 0, i);
            int upperIndex = GetCEENodeIndex(ceeMesh, ceeMesh.ny, i);
            float x = ceeMesh.nodeX[lowerIndex];
            float lowerY = ceeMesh.nodeY[lowerIndex];
            float upperY = ceeMesh.nodeY[upperIndex];
            if (!IsFinite(x) || !IsFinite(lowerY) || !IsFinite(upperY))
                continue;

            float radius = ceeMesh.axisymmetric
                ? Mathf.Abs(upperY)
                : Mathf.Max(Mathf.Abs(lowerY), Mathf.Abs(upperY));
            envelope.Add(new StationEnvelope { x = x, radius = radius });
        }

        return envelope;
    }

    private List<StationEnvelope> BuildEnvelope(List<SolverPoint> sorted)
    {
        List<StationEnvelope> envelope = new List<StationEnvelope>();
        for (int i = 0; i < sorted.Count; i++)
        {
            SolverPoint point = sorted[i];
            if (point == null || !IsFinite(point.x) || !IsFinite(point.y))
                continue;

            float radius = Mathf.Abs(point.y);
            if (envelope.Count == 0 || Mathf.Abs(point.x - envelope[envelope.Count - 1].x) > StationTolerance)
            {
                envelope.Add(new StationEnvelope { x = point.x, radius = radius });
            }
            else
            {
                StationEnvelope current = envelope[envelope.Count - 1];
                current.radius = Mathf.Max(current.radius, radius);
                envelope[envelope.Count - 1] = current;
            }
        }

        return envelope;
    }

    private bool HasExactCEEMesh()
    {
        if (response == null || response.ceeMesh == null)
            return false;

        CEEMeshBlock ceeMesh = response.ceeMesh;
        if (ceeMesh.nx <= 0 || ceeMesh.ny <= 0 || ceeMesh.nodeX == null || ceeMesh.nodeY == null)
            return false;

        int expectedNodeCount = (ceeMesh.nx + 1) * (ceeMesh.ny + 1);
        return ceeMesh.nodeX.Length == expectedNodeCount && ceeMesh.nodeY.Length == expectedNodeCount;
    }

    private int GetCEENodeIndex(CEEMeshBlock ceeMesh, int j, int i)
    {
        return j * (ceeMesh.nx + 1) + i;
    }

    private void AddDashedLine(VertexHelper vh, Vector2 start, Vector2 end, float dashLength, float gapLength, float thickness, Color lineColor)
    {
        Vector2 delta = end - start;
        float length = delta.magnitude;
        if (length < 0.001f)
            return;

        Vector2 direction = delta / length;
        float cursor = 0f;
        while (cursor < length)
        {
            float segmentEnd = Mathf.Min(cursor + dashLength, length);
            AddLine(vh, start + direction * cursor, start + direction * segmentEnd, thickness, lineColor);
            cursor += dashLength + gapLength;
        }
    }

    private void AddLine(VertexHelper vh, Vector2 start, Vector2 end, float thickness, Color lineColor)
    {
        Vector2 direction = end - start;
        if (direction.sqrMagnitude < 0.0001f)
            return;

        direction.Normalize();
        Vector2 normal = new Vector2(-direction.y, direction.x) * thickness * 0.5f;
        int index = vh.currentVertCount;
        vh.AddVert(start - normal, lineColor, Vector2.zero);
        vh.AddVert(start + normal, lineColor, Vector2.zero);
        vh.AddVert(end + normal, lineColor, Vector2.zero);
        vh.AddVert(end - normal, lineColor, Vector2.zero);
        vh.AddTriangle(index, index + 1, index + 2);
        vh.AddTriangle(index, index + 2, index + 3);
    }

    private string FormatAxisValue(float value)
    {
        float absValue = Mathf.Abs(value);
        if (absValue >= 100f)
            return value.ToString("0");
        if (absValue >= 10f)
            return value.ToString("0.0");
        return value.ToString("0.##");
    }

    private int CompareByXThenAbsY(SolverPoint a, SolverPoint b)
    {
        int xComparison = a.x.CompareTo(b.x);
        return xComparison != 0 ? xComparison : Mathf.Abs(a.y).CompareTo(Mathf.Abs(b.y));
    }

    private bool IsFinite(float value)
    {
        return !float.IsNaN(value) && !float.IsInfinity(value);
    }

    private struct StationEnvelope
    {
        public float x;
        public float radius;
    }
}
