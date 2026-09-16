using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

[RequireComponent(typeof(RectTransform))]
[RequireComponent(typeof(CanvasRenderer))]
public class OverviewVelocityVectorOverlay : Graphic
{
    private class XStation
    {
        public float x;
        public float minY;
        public float maxY;
        public readonly List<SolverPoint> points = new List<SolverPoint>();
    }

    private struct Arrow
    {
        public float x;
        public float y;
        public float velocityX;
        public float velocityY;
        public float speed;
    }

    [SerializeField] private int targetXArrows = 24;
    [SerializeField] private int targetYArrows = 8;
    [SerializeField] private Color arrowColor = new Color(0.82f, 0.96f, 1f, 0.72f);
    [SerializeField] private float minArrowLength = 8f;
    [SerializeField] private float maxArrowLength = 24f;
    [SerializeField] private float lineThickness = 1.4f;
    [SerializeField] private float arrowHeadLength = 5f;
    [SerializeField] private float arrowHeadAngle = 28f;

    private const float StationTolerance = 0.0001f;
    private const float MinimumSpeed = 0.0001f;

    private readonly List<XStation> stations = new List<XStation>();
    private readonly List<Arrow> arrows = new List<Arrow>();
    private float minX;
    private float maxX;
    private float minY;
    private float maxY;
    private float minSpeed;
    private float maxSpeed;
    private bool hasData;
    private bool solverFidelityRendering;

    public bool HasValidVectors { get; private set; }

    protected override void Awake()
    {
        base.Awake();
        raycastTarget = false;
    }

    public void SetData(SolverResponse response)
    {
        SetData(response, false);
    }

    public void SetData(SolverResponse response, bool useSolverFidelityRendering)
    {
        solverFidelityRendering = useSolverFidelityRendering;
        BuildArrows(response);
        SetVerticesDirty();
    }

    public void SetVisible(bool isVisible)
    {
        enabled = isVisible && HasValidVectors;
        if (canvasRenderer != null && !enabled)
            canvasRenderer.Clear();
    }

    public void Clear()
    {
        stations.Clear();
        arrows.Clear();
        hasData = false;
        HasValidVectors = false;
        SetVerticesDirty();
    }

    protected override void OnPopulateMesh(VertexHelper vh)
    {
        vh.Clear();

        if (!hasData || arrows.Count == 0)
            return;

        Rect rect = rectTransform.rect;
        for (int i = 0; i < arrows.Count; i++)
            DrawArrow(vh, rect, arrows[i]);
    }

    private void BuildArrows(SolverResponse response)
    {
        stations.Clear();
        arrows.Clear();
        hasData = false;
        HasValidVectors = false;

        if (solverFidelityRendering && TryBuildExactCEEMeshArrows(response))
            return;

        if (response == null || response.points == null || response.points.Length == 0)
            return;

        bool mirrorAxisymmetric = response.metadata != null && response.metadata.solver == "v2";
        List<SolverPoint> sortedPoints = new List<SolverPoint>(response.points);
        sortedPoints.Sort(CompareByXThenY);

        for (int i = 0; i < sortedPoints.Count; i++)
        {
            SolverPoint point = sortedPoints[i];
            if (point == null || !IsFinite(point.x) || !IsFinite(point.y))
                continue;

            if (stations.Count == 0 || Mathf.Abs(point.x - stations[stations.Count - 1].x) > StationTolerance)
            {
                XStation station = new XStation { x = point.x, minY = point.y, maxY = point.y };
                station.points.Add(point);
                stations.Add(station);
                continue;
            }

            XStation current = stations[stations.Count - 1];
            current.points.Add(point);
            current.minY = Mathf.Min(current.minY, point.y);
            current.maxY = Mathf.Max(current.maxY, point.y);
        }

        if (stations.Count == 0)
            return;

        minX = maxX = stations[0].x;
        minY = mirrorAxisymmetric ? -stations[0].maxY : stations[0].minY;
        maxY = stations[0].maxY;
        int maxStationPointCount = 0;
        for (int i = 0; i < stations.Count; i++)
        {
            stations[i].points.Sort(CompareByY);
            minX = Mathf.Min(minX, stations[i].x);
            maxX = Mathf.Max(maxX, stations[i].x);
            minY = Mathf.Min(minY, mirrorAxisymmetric ? -stations[i].maxY : stations[i].minY);
            maxY = Mathf.Max(maxY, stations[i].maxY);
            maxStationPointCount = Mathf.Max(maxStationPointCount, stations[i].points.Count);
        }

        SolverPoint[] plumePoints = response.plumePoints;
        bool hasPlume = plumePoints != null && plumePoints.Length > 0;
        float plumePhysicalMinX = 0f;
        float plumeDisplayMaxX = 0f;
        float plumeDisplayMaxRadius = 0f;
        if (hasPlume)
        {
            bool foundPlumePoint = false;
            for (int i = 0; i < plumePoints.Length; i++)
            {
                SolverPoint point = plumePoints[i];
                if (point == null || !IsFinite(point.x) || !IsFinite(point.y))
                    continue;

                if (!foundPlumePoint)
                {
                    plumePhysicalMinX = point.x;
                    foundPlumePoint = true;
                }
                else
                {
                    plumePhysicalMinX = Mathf.Min(plumePhysicalMinX, point.x);
                }
            }

            hasPlume = foundPlumePoint;
            if (hasPlume)
            {
                float nozzleExitX = stations[stations.Count - 1].x;
                for (int i = 0; i < plumePoints.Length; i++)
                {
                    SolverPoint point = plumePoints[i];
                    if (point == null || !IsFinite(point.x) || !IsFinite(point.y))
                        continue;

                    float displayX = GetPlumeDisplayX(point.x, plumePhysicalMinX, nozzleExitX);
                    float displayRadius = Mathf.Abs(point.y) * GetPlumeRadialDisplayScale();
                    plumeDisplayMaxX = Mathf.Max(plumeDisplayMaxX, displayX);
                    plumeDisplayMaxRadius = Mathf.Max(plumeDisplayMaxRadius, displayRadius);
                }

                maxX = Mathf.Max(maxX, plumeDisplayMaxX);
                minY = Mathf.Min(minY, -plumeDisplayMaxRadius);
                maxY = Mathf.Max(maxY, plumeDisplayMaxRadius);
            }
        }

        int xStep = Mathf.Max(1, Mathf.CeilToInt(stations.Count / (float)Mathf.Clamp(targetXArrows, 1, 128)));
        int yStep = Mathf.Max(1, Mathf.CeilToInt(maxStationPointCount / (float)Mathf.Clamp(targetYArrows, 1, 64)));

        minSpeed = float.MaxValue;
        maxSpeed = float.MinValue;
        for (int stationIndex = 0; stationIndex < stations.Count; stationIndex += xStep)
        {
            XStation station = stations[stationIndex];
            for (int pointIndex = 0; pointIndex < station.points.Count; pointIndex += yStep)
            {
                SolverPoint point = station.points[pointIndex];
                float velocityX = point.velocityX;
                float velocityY = point.velocityY;
                float speed = ResolveSpeed(point);

                if (!IsFinite(velocityX) || !IsFinite(velocityY) || !IsFinite(speed) || speed <= MinimumSpeed)
                    continue;

                AddArrow(point.x, point.y, velocityX, velocityY, speed);
                if (mirrorAxisymmetric && Mathf.Abs(point.y) > StationTolerance)
                    AddArrow(point.x, -point.y, velocityX, -velocityY, speed);
            }
        }

        if (hasPlume)
            BuildPlumeArrows(plumePoints, plumePhysicalMinX, stations[stations.Count - 1].x);

        HasValidVectors = arrows.Count > 0;
        hasData = HasValidVectors;
        if (!HasValidVectors)
            return;

        if (Mathf.Approximately(minSpeed, maxSpeed))
            maxSpeed = minSpeed + 0.0001f;

        Debug.Log("[Overview] Velocity vectors generated: " + arrows.Count + " arrows.");
    }

    private bool TryBuildExactCEEMeshArrows(SolverResponse response)
    {
        CEEMeshBlock ceeMesh = response == null ? null : response.ceeMesh;
        if (!HasUsableExactCEEMeshVelocityData(ceeMesh))
            return false;

        CalculateExactCEEMeshBounds(ceeMesh);
        int xStep = Mathf.Max(1, Mathf.CeilToInt(ceeMesh.nx / (float)Mathf.Clamp(targetXArrows, 1, 128)));
        int yStep = Mathf.Max(1, Mathf.CeilToInt(ceeMesh.ny / (float)Mathf.Clamp(targetYArrows, 1, 64)));

        minSpeed = float.MaxValue;
        maxSpeed = float.MinValue;

        for (int cellIndex = 0; cellIndex < ceeMesh.cells.Length; cellIndex++)
        {
            CEEMeshCell cell = ceeMesh.cells[cellIndex];
            if (!IsValidCEEMeshCell(ceeMesh, cell))
                continue;
            if (cell.i % xStep != 0 || cell.j % yStep != 0)
                continue;

            AddExactCEEMeshArrow(ceeMesh, cell);
        }

        HasValidVectors = arrows.Count > 0;
        hasData = HasValidVectors;
        if (!HasValidVectors)
            return false;

        if (Mathf.Approximately(minSpeed, maxSpeed))
            maxSpeed = minSpeed + 0.0001f;

        Debug.Log("[Overview] Exact CEE velocity vectors generated: " + arrows.Count +
            " arrows, xStep=" + xStep + ", yStep=" + yStep + ".");
        return true;
    }

    private bool HasUsableExactCEEMeshVelocityData(CEEMeshBlock ceeMesh)
    {
        if (ceeMesh == null || ceeMesh.nx <= 0 || ceeMesh.ny <= 0)
            return false;
        if (ceeMesh.nodeX == null || ceeMesh.nodeY == null || ceeMesh.cells == null)
            return false;

        int expectedNodeCount = (ceeMesh.nx + 1) * (ceeMesh.ny + 1);
        int expectedCellCount = ceeMesh.nx * ceeMesh.ny;
        if (ceeMesh.nodeX.Length != expectedNodeCount || ceeMesh.nodeY.Length != expectedNodeCount)
            return false;
        if (ceeMesh.cells.Length != expectedCellCount)
            return false;

        for (int i = 0; i < ceeMesh.cells.Length; i++)
        {
            CEEMeshCell cell = ceeMesh.cells[i];
            if (!IsValidCEEMeshCell(ceeMesh, cell))
                continue;

            float vectorMagnitude = ResolveVectorMagnitude(cell.velocityX, cell.velocityY);
            if (vectorMagnitude > MinimumSpeed)
                return true;
        }

        return false;
    }

    private void CalculateExactCEEMeshBounds(CEEMeshBlock ceeMesh)
    {
        minX = float.PositiveInfinity;
        maxX = float.NegativeInfinity;
        minY = float.PositiveInfinity;
        maxY = float.NegativeInfinity;

        for (int i = 0; i < ceeMesh.nodeX.Length; i++)
        {
            float x = ceeMesh.nodeX[i];
            float y = ceeMesh.nodeY[i];
            if (!IsFinite(x) || !IsFinite(y))
                continue;

            minX = Mathf.Min(minX, x);
            maxX = Mathf.Max(maxX, x);
            minY = Mathf.Min(minY, y);
            maxY = Mathf.Max(maxY, y);
            if (ceeMesh.axisymmetric)
                minY = Mathf.Min(minY, -y);
        }

        if (!IsFinite(minX) || !IsFinite(maxX) || !IsFinite(minY) || !IsFinite(maxY))
        {
            minX = minY = 0f;
            maxX = maxY = 1f;
        }
    }

    private bool IsValidCEEMeshCell(CEEMeshBlock ceeMesh, CEEMeshCell cell)
    {
        if (cell == null)
            return false;
        if (cell.i < 0 || cell.i >= ceeMesh.nx || cell.j < 0 || cell.j >= ceeMesh.ny)
            return false;
        return cell.cellId == cell.j * ceeMesh.nx + cell.i;
    }

    private void AddExactCEEMeshArrow(CEEMeshBlock ceeMesh, CEEMeshCell cell)
    {
        float speed = ResolveSpeed(cell);
        float vectorMagnitude = ResolveVectorMagnitude(cell.velocityX, cell.velocityY);
        if (vectorMagnitude <= MinimumSpeed)
            return;
        if (!IsFinite(speed) || speed <= MinimumSpeed)
            speed = vectorMagnitude;
        if (!IsFinite(speed) || speed <= MinimumSpeed)
            return;

        int n00 = GetCEENodeIndex(ceeMesh, cell.j, cell.i);
        int n10 = GetCEENodeIndex(ceeMesh, cell.j, cell.i + 1);
        int n11 = GetCEENodeIndex(ceeMesh, cell.j + 1, cell.i + 1);
        int n01 = GetCEENodeIndex(ceeMesh, cell.j + 1, cell.i);
        if (!IsValidCEENodeIndex(ceeMesh, n00) || !IsValidCEENodeIndex(ceeMesh, n10) ||
            !IsValidCEENodeIndex(ceeMesh, n11) || !IsValidCEENodeIndex(ceeMesh, n01))
        {
            return;
        }

        float centerX = (ceeMesh.nodeX[n00] + ceeMesh.nodeX[n10] + ceeMesh.nodeX[n11] + ceeMesh.nodeX[n01]) * 0.25f;
        float centerY = (ceeMesh.nodeY[n00] + ceeMesh.nodeY[n10] + ceeMesh.nodeY[n11] + ceeMesh.nodeY[n01]) * 0.25f;
        if (!IsFinite(centerX) || !IsFinite(centerY))
            return;

        AddArrow(centerX, centerY, cell.velocityX, cell.velocityY, speed);
        if (ceeMesh.axisymmetric && Mathf.Abs(centerY) > StationTolerance)
            AddArrow(centerX, -centerY, cell.velocityX, -cell.velocityY, speed);
    }

    private int GetCEENodeIndex(CEEMeshBlock ceeMesh, int j, int i)
    {
        return j * (ceeMesh.nx + 1) + i;
    }

    private bool IsValidCEENodeIndex(CEEMeshBlock ceeMesh, int nodeIndex)
    {
        return nodeIndex >= 0 && nodeIndex < ceeMesh.nodeX.Length && nodeIndex < ceeMesh.nodeY.Length;
    }

    private void BuildPlumeArrows(SolverPoint[] plumePoints, float plumePhysicalMinX, float nozzleExitX)
    {
        List<XStation> plumeStations = new List<XStation>();
        List<SolverPoint> sortedPoints = new List<SolverPoint>(plumePoints);
        sortedPoints.Sort(CompareByXThenY);

        for (int i = 0; i < sortedPoints.Count; i++)
        {
            SolverPoint point = sortedPoints[i];
            if (point == null || !IsFinite(point.x) || !IsFinite(point.y))
                continue;

            float displayX = GetPlumeDisplayX(point.x, plumePhysicalMinX, nozzleExitX);
            if (plumeStations.Count == 0 || Mathf.Abs(displayX - plumeStations[plumeStations.Count - 1].x) > StationTolerance)
            {
                XStation station = new XStation { x = displayX, minY = point.y, maxY = point.y };
                station.points.Add(point);
                plumeStations.Add(station);
                continue;
            }

            XStation current = plumeStations[plumeStations.Count - 1];
            current.points.Add(point);
            current.minY = Mathf.Min(current.minY, point.y);
            current.maxY = Mathf.Max(current.maxY, point.y);
        }

        if (plumeStations.Count == 0)
            return;

        int maxStationPointCount = 0;
        for (int i = 0; i < plumeStations.Count; i++)
        {
            plumeStations[i].points.Sort(CompareByAbsY);
            maxStationPointCount = Mathf.Max(maxStationPointCount, plumeStations[i].points.Count);
        }

        int xStep = Mathf.Max(1, Mathf.CeilToInt(plumeStations.Count / (float)Mathf.Clamp(targetXArrows, 1, 128)));
        int yStep = Mathf.Max(1, Mathf.CeilToInt(maxStationPointCount / (float)Mathf.Clamp(targetYArrows, 1, 64)));

        for (int stationIndex = 0; stationIndex < plumeStations.Count; stationIndex += xStep)
        {
            XStation station = plumeStations[stationIndex];
            for (int pointIndex = 0; pointIndex < station.points.Count; pointIndex += yStep)
            {
                SolverPoint point = station.points[pointIndex];
                float speed = ResolveSpeed(point);
                if (!IsFinite(point.velocityX) || !IsFinite(point.velocityY) || !IsFinite(speed) || speed <= MinimumSpeed)
                    continue;

                float displayX = GetPlumeDisplayX(point.x, plumePhysicalMinX, nozzleExitX);
                float displayY = Mathf.Abs(point.y) * GetPlumeRadialDisplayScale();
                AddArrow(displayX, displayY, point.velocityX, point.velocityY, speed);
                if (displayY > StationTolerance)
                    AddArrow(displayX, -displayY, point.velocityX, -point.velocityY, speed);
            }
        }
    }

    private float GetPlumeAxialDisplayScale()
    {
        return solverFidelityRendering
            ? CFDScalarFieldRenderer.SolverFidelityPlumeAxialDisplayScale
            : CFDScalarFieldRenderer.OverviewPlumeAxialDisplayScale;
    }

    private float GetPlumeDisplayX(float physicalX, float plumePhysicalMinX, float nozzleExitX)
    {
        return solverFidelityRendering
            ? physicalX
            : nozzleExitX + (physicalX - plumePhysicalMinX) * GetPlumeAxialDisplayScale();
    }

    private float GetPlumeRadialDisplayScale()
    {
        return solverFidelityRendering
            ? CFDScalarFieldRenderer.SolverFidelityPlumeRadialDisplayScale
            : CFDScalarFieldRenderer.OverviewPlumeRadialDisplayScale;
    }

    private void AddArrow(float x, float y, float velocityX, float velocityY, float speed)
    {
        arrows.Add(new Arrow
        {
            x = x,
            y = y,
            velocityX = velocityX,
            velocityY = velocityY,
            speed = speed
        });
        minSpeed = Mathf.Min(minSpeed, speed);
        maxSpeed = Mathf.Max(maxSpeed, speed);
    }

    private void DrawArrow(VertexHelper vh, Rect rect, Arrow arrow)
    {
        Vector2 direction = new Vector2(arrow.velocityX, arrow.velocityY);
        if (direction.sqrMagnitude <= MinimumSpeed * MinimumSpeed)
            return;

        direction.Normalize();
        Vector2 center = SourceToRect(rect, arrow.x, arrow.y);
        float speedT = Mathf.InverseLerp(minSpeed, maxSpeed, arrow.speed);
        float length = Mathf.Lerp(minArrowLength, maxArrowLength, Mathf.Clamp01(speedT));
        Vector2 start = center - direction * length * 0.45f;
        Vector2 end = center + direction * length * 0.55f;

        AddLine(vh, start, end, lineThickness, arrowColor);

        Vector2 left = Rotate(-direction, arrowHeadAngle) * arrowHeadLength;
        Vector2 right = Rotate(-direction, -arrowHeadAngle) * arrowHeadLength;
        AddLine(vh, end, end + left, lineThickness, arrowColor);
        AddLine(vh, end, end + right, lineThickness, arrowColor);
    }

    private Vector2 SourceToRect(Rect rect, float sourceX, float sourceY)
    {
        float xT = Mathf.InverseLerp(minX, maxX, sourceX);
        float yT = Mathf.InverseLerp(minY, maxY, sourceY);
        return new Vector2(
            Mathf.Lerp(rect.xMin, rect.xMax, xT),
            Mathf.Lerp(rect.yMin, rect.yMax, yT));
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

    private Vector2 Rotate(Vector2 vector, float degrees)
    {
        float radians = degrees * Mathf.Deg2Rad;
        float sin = Mathf.Sin(radians);
        float cos = Mathf.Cos(radians);
        return new Vector2(
            vector.x * cos - vector.y * sin,
            vector.x * sin + vector.y * cos);
    }

    private float ResolveSpeed(SolverPoint point)
    {
        if (point == null)
            return 0f;

        if (IsFinite(point.speed) && point.speed > 0f)
            return point.speed;

        if (IsFinite(point.velocity) && point.velocity > 0f)
            return point.velocity;

        if (IsFinite(point.velocityX) && IsFinite(point.velocityY))
            return Mathf.Sqrt(point.velocityX * point.velocityX + point.velocityY * point.velocityY);

        return 0f;
    }

    private float ResolveSpeed(CEEMeshCell cell)
    {
        if (cell == null)
            return 0f;

        if (IsFinite(cell.velocity) && cell.velocity > 0f)
            return cell.velocity;

        if (IsFinite(cell.velocityX) && IsFinite(cell.velocityY))
            return Mathf.Sqrt(cell.velocityX * cell.velocityX + cell.velocityY * cell.velocityY);

        return 0f;
    }

    private float ResolveVectorMagnitude(float velocityX, float velocityY)
    {
        if (!IsFinite(velocityX) || !IsFinite(velocityY))
            return 0f;

        return Mathf.Sqrt(velocityX * velocityX + velocityY * velocityY);
    }

    private int CompareByXThenY(SolverPoint a, SolverPoint b)
    {
        int xComparison = a.x.CompareTo(b.x);
        return xComparison != 0 ? xComparison : a.y.CompareTo(b.y);
    }

    private int CompareByY(SolverPoint a, SolverPoint b)
    {
        return a.y.CompareTo(b.y);
    }

    private int CompareByAbsY(SolverPoint a, SolverPoint b)
    {
        return Mathf.Abs(a.y).CompareTo(Mathf.Abs(b.y));
    }

    private bool IsFinite(float value)
    {
        return !float.IsNaN(value) && !float.IsInfinity(value);
    }
}
