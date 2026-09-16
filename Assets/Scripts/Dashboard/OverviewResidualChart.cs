using UnityEngine;
using UnityEngine.UI;

[RequireComponent(typeof(RectTransform))]
[RequireComponent(typeof(CanvasRenderer))]
public class OverviewResidualChart : Graphic
{
    private ResidualHistorySample[] samples;
    private int bestIteration;
    private float bestResidual;
    private int passEndIteration;
    private float passEndResidual;
    private float targetResidual;
    private float visualizationThreshold;
    private bool hasBest;
    private bool hasPassEnd;
    private bool hasTarget;
    private bool hasVisualizationThreshold;

    public void SetData(
        ResidualHistorySample[] residualSamples,
        int visualizationBestIteration,
        float visualizationBestResidual,
        int finalPassEndIteration,
        float finalPassEndResidual,
        float convergenceTarget,
        float residualVisualizationThreshold)
    {
        samples = residualSamples;
        bestIteration = visualizationBestIteration;
        bestResidual = visualizationBestResidual;
        passEndIteration = finalPassEndIteration;
        passEndResidual = finalPassEndResidual;
        targetResidual = convergenceTarget;
        visualizationThreshold = residualVisualizationThreshold;
        hasBest = bestIteration > 0 && IsPositiveFinite(bestResidual);
        hasPassEnd = passEndIteration > 0 && IsPositiveFinite(passEndResidual);
        hasTarget = IsPositiveFinite(targetResidual);
        hasVisualizationThreshold = IsPositiveFinite(visualizationThreshold);
        SetVerticesDirty();
    }

    protected override void OnPopulateMesh(VertexHelper vh)
    {
        vh.Clear();
        Rect rect = GetPaddedRect(rectTransform.rect);
        DrawGrid(vh, rect);

        if (samples == null || samples.Length < 2)
            return;

        if (!TryGetRanges(out int minIteration, out int maxIteration, out float minResidual, out float maxResidual))
            return;

        if (hasTarget)
            DrawHorizontalMarker(vh, rect, targetResidual, minResidual, maxResidual, new Color(0.35f, 1f, 0.6f, 0.55f), 1.5f);
        if (hasVisualizationThreshold)
            DrawHorizontalMarker(vh, rect, visualizationThreshold, minResidual, maxResidual, new Color(1f, 0.78f, 0.2f, 0.45f), 1.2f);

        Vector2 previous = ToChartPoint(rect, samples[0].iteration, samples[0].relativeResidual, minIteration, maxIteration, minResidual, maxResidual);
        for (int i = 1; i < samples.Length; i++)
        {
            if (!IsPositiveFinite(samples[i].relativeResidual))
                continue;

            Vector2 current = ToChartPoint(rect, samples[i].iteration, samples[i].relativeResidual, minIteration, maxIteration, minResidual, maxResidual);
            AddLine(vh, previous, current, 2.2f, new Color(0.1f, 0.92f, 1f, 0.95f));
            previous = current;
        }

        if (hasBest)
            DrawVerticalMarker(vh, rect, bestIteration, minIteration, maxIteration, new Color(1f, 1f, 1f, 0.82f), 2.2f);
        if (hasPassEnd)
            DrawVerticalMarker(vh, rect, passEndIteration, minIteration, maxIteration, new Color(1f, 0.46f, 0.34f, 0.62f), 1.6f);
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

    private bool TryGetRanges(out int minIteration, out int maxIteration, out float minResidual, out float maxResidual)
    {
        minIteration = int.MaxValue;
        maxIteration = int.MinValue;
        minResidual = float.MaxValue;
        maxResidual = float.MinValue;

        for (int i = 0; i < samples.Length; i++)
        {
            ResidualHistorySample sample = samples[i];
            if (sample == null || sample.iteration <= 0 || !IsPositiveFinite(sample.relativeResidual))
                continue;

            minIteration = Mathf.Min(minIteration, sample.iteration);
            maxIteration = Mathf.Max(maxIteration, sample.iteration);
            minResidual = Mathf.Min(minResidual, sample.relativeResidual);
            maxResidual = Mathf.Max(maxResidual, sample.relativeResidual);
        }

        if (hasTarget)
            minResidual = Mathf.Min(minResidual, targetResidual);
        if (hasVisualizationThreshold)
            minResidual = Mathf.Min(minResidual, visualizationThreshold);
        if (hasBest)
            minResidual = Mathf.Min(minResidual, bestResidual);
        if (hasPassEnd)
            minResidual = Mathf.Min(minResidual, passEndResidual);

        if (minIteration == int.MaxValue || maxIteration <= minIteration || minResidual <= 0f || maxResidual <= 0f)
            return false;

        if (Mathf.Approximately(minResidual, maxResidual))
            maxResidual = minResidual * 10f;

        return true;
    }

    private Vector2 ToChartPoint(Rect rect, int iteration, float residual, int minIteration, int maxIteration, float minResidual, float maxResidual)
    {
        float xT = Mathf.InverseLerp(minIteration, maxIteration, iteration);
        float yT = Mathf.InverseLerp(Mathf.Log10(minResidual), Mathf.Log10(maxResidual), Mathf.Log10(Mathf.Max(residual, minResidual)));
        return new Vector2(
            Mathf.Lerp(rect.xMin, rect.xMax, xT),
            Mathf.Lerp(rect.yMin, rect.yMax, Mathf.Clamp01(yT)));
    }

    private void DrawHorizontalMarker(VertexHelper vh, Rect rect, float residual, float minResidual, float maxResidual, Color markerColor, float thickness)
    {
        float yT = Mathf.InverseLerp(Mathf.Log10(minResidual), Mathf.Log10(maxResidual), Mathf.Log10(residual));
        float y = Mathf.Lerp(rect.yMin, rect.yMax, Mathf.Clamp01(yT));
        AddLine(vh, new Vector2(rect.xMin, y), new Vector2(rect.xMax, y), thickness, markerColor);
    }

    private void DrawVerticalMarker(VertexHelper vh, Rect rect, int iteration, int minIteration, int maxIteration, Color markerColor, float thickness)
    {
        float xT = Mathf.InverseLerp(minIteration, maxIteration, iteration);
        float x = Mathf.Lerp(rect.xMin, rect.xMax, Mathf.Clamp01(xT));
        AddLine(vh, new Vector2(x, rect.yMin), new Vector2(x, rect.yMax), thickness, markerColor);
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

    private bool IsPositiveFinite(float value)
    {
        return value > 0f && !float.IsNaN(value) && !float.IsInfinity(value);
    }
}
