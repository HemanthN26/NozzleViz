using UnityEngine;

public static class CFDColorMap
{
    public static Gradient CreateDefault()
    {
        Gradient gradient = new Gradient();
        gradient.SetKeys(
            new[]
            {
                new GradientColorKey(Color.blue, 0f),
                new GradientColorKey(Color.cyan, 0.25f),
                new GradientColorKey(Color.green, 0.5f),
                new GradientColorKey(new Color(1f, 0.72f, 0f), 0.75f),
                new GradientColorKey(Color.red, 1f)
            },
            new[]
            {
                new GradientAlphaKey(1f, 0f),
                new GradientAlphaKey(1f, 1f)
            });
        return gradient;
    }

    public static Color Evaluate(float value, float min, float max, Gradient gradient)
    {
        Gradient activeGradient = gradient ?? CreateDefault();
        if (Mathf.Approximately(min, max))
            max = min + 0.0001f;

        return activeGradient.Evaluate(Mathf.InverseLerp(min, max, value));
    }

    public static float GetScalar(SolverPoint point, CFDScalarFieldRenderer.ScalarField scalar)
    {
        if (point == null)
            return 0f;

        switch (scalar)
        {
            case CFDScalarFieldRenderer.ScalarField.Pressure:
                return point.pressure;
            case CFDScalarFieldRenderer.ScalarField.Temperature:
                return point.temperature;
            case CFDScalarFieldRenderer.ScalarField.Velocity:
                return ResolveSpeed(point);
            case CFDScalarFieldRenderer.ScalarField.Density:
                return point.density;
            case CFDScalarFieldRenderer.ScalarField.Mach:
            default:
                return point.mach;
        }
    }

    public static float GetScalar(CEEMeshCell cell, CFDScalarFieldRenderer.ScalarField scalar)
    {
        if (cell == null)
            return 0f;

        switch (scalar)
        {
            case CFDScalarFieldRenderer.ScalarField.Pressure:
                return cell.pressure;
            case CFDScalarFieldRenderer.ScalarField.Temperature:
                return cell.temperature;
            case CFDScalarFieldRenderer.ScalarField.Velocity:
                return cell.velocity;
            case CFDScalarFieldRenderer.ScalarField.Density:
                return cell.density;
            case CFDScalarFieldRenderer.ScalarField.Mach:
            default:
                return cell.mach;
        }
    }

    public static bool TryGetRange(SolverResponse response, CFDScalarFieldRenderer.ScalarField scalar, out float min, out float max)
    {
        min = 0f;
        max = 0f;
        if (response == null)
            return false;

        bool hasValue = false;
        if (response.ceeMesh != null &&
            response.ceeMesh.hasFullScalars &&
            response.ceeMesh.cells != null &&
            response.ceeMesh.cells.Length > 0)
        {
            for (int i = 0; i < response.ceeMesh.cells.Length; i++)
                AccumulateRange(GetScalar(response.ceeMesh.cells[i], scalar), ref min, ref max, ref hasValue);
            return hasValue;
        }

        AccumulateRange(response.points, scalar, ref min, ref max, ref hasValue);
        AccumulateRange(response.plumePoints, scalar, ref min, ref max, ref hasValue);
        return hasValue;
    }

    private static void AccumulateRange(SolverPoint[] points, CFDScalarFieldRenderer.ScalarField scalar, ref float min, ref float max, ref bool hasValue)
    {
        if (points == null)
            return;

        for (int i = 0; i < points.Length; i++)
            AccumulateRange(GetScalar(points[i], scalar), ref min, ref max, ref hasValue);
    }

    private static void AccumulateRange(float value, ref float min, ref float max, ref bool hasValue)
    {
        if (float.IsNaN(value) || float.IsInfinity(value))
            return;

        if (!hasValue)
        {
            min = value;
            max = value;
            hasValue = true;
            return;
        }

        min = Mathf.Min(min, value);
        max = Mathf.Max(max, value);
    }

    public static float ResolveSpeed(SolverPoint point)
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

    private static bool IsFinite(float value)
    {
        return !float.IsNaN(value) && !float.IsInfinity(value);
    }
}
