using System.Collections.Generic;
using UnityEngine;

public struct ThreeDCFDSample
{
    public float mach;
    public float pressure;
    public float temperature;
    public float density;
    public float velocityX;
    public float velocityY;
    public float speed;

    public float GetScalar(CFDScalarFieldRenderer.ScalarField scalar)
    {
        switch (scalar)
        {
            case CFDScalarFieldRenderer.ScalarField.Pressure:
                return pressure;
            case CFDScalarFieldRenderer.ScalarField.Temperature:
                return temperature;
            case CFDScalarFieldRenderer.ScalarField.Velocity:
                return speed;
            case CFDScalarFieldRenderer.ScalarField.Density:
                return density;
            case CFDScalarFieldRenderer.ScalarField.Mach:
            default:
                return mach;
        }
    }
}

public class ThreeDCFDSampler
{
    private class XStation
    {
        public float x;
        public float maxRadius;
        public readonly List<SolverPoint> points = new List<SolverPoint>();
        public float[] normalizedRadius;
        public ThreeDCFDSample[] samples;
    }

    private const float StationTolerance = 0.0001f;

    private readonly List<XStation> stations = new List<XStation>();
    private float minX;
    private float maxX;
    private bool hasData;

    public int AxialSampleCount => stations.Count;
    public int RadialSampleCount { get; private set; }
    public float MinX => minX;
    public float MaxX => maxX;
    public bool HasData => hasData;
    public float DisplayCenterX => hasData ? 0.5f * (minX + maxX) : 0f;

    public float PhysicalToDisplayX(float physicalX)
    {
        return physicalX - DisplayCenterX;
    }

    public float DisplayToPhysicalX(float displayX)
    {
        return displayX + DisplayCenterX;
    }

    public bool Build(SolverResponse response)
    {
        stations.Clear();
        RadialSampleCount = 0;
        hasData = false;

        if (response == null)
            return false;

        List<SolverPoint> sorted = new List<SolverPoint>();
        if (response.points != null)
            sorted.AddRange(response.points);
        if (response.plumePoints != null)
            sorted.AddRange(response.plumePoints);
        if (sorted.Count == 0)
            return false;

        sorted.Sort(CompareByXThenAbsY);

        for (int i = 0; i < sorted.Count; i++)
        {
            SolverPoint point = sorted[i];
            if (point == null || !IsFinite(point.x) || !IsFinite(point.y))
                continue;

            if (stations.Count == 0 || Mathf.Abs(point.x - stations[stations.Count - 1].x) > StationTolerance)
            {
                XStation station = new XStation { x = point.x };
                station.points.Add(point);
                stations.Add(station);
                continue;
            }

            stations[stations.Count - 1].points.Add(point);
        }

        if (stations.Count == 0)
            return false;

        minX = stations[0].x;
        maxX = stations[stations.Count - 1].x;

        for (int i = 0; i < stations.Count; i++)
        {
            CacheStation(stations[i]);
            RadialSampleCount = Mathf.Max(RadialSampleCount, stations[i].samples == null ? 0 : stations[i].samples.Length);
        }

        hasData = RadialSampleCount > 0;
        if (hasData)
            Debug.Log("[3D Section] Ready | axial samples=" + AxialSampleCount + " | radial samples=" + RadialSampleCount);

        return hasData;
    }

    public bool TrySample(float x, float radius, out ThreeDCFDSample sample)
    {
        sample = default;
        if (!hasData)
            return false;

        float clampedX = Mathf.Clamp(x, minX, maxX);
        if (stations.Count == 1 || clampedX <= stations[0].x)
            return TrySampleStation(stations[0], radius, out sample);

        int last = stations.Count - 1;
        if (clampedX >= stations[last].x)
            return TrySampleStation(stations[last], radius, out sample);

        for (int i = 0; i < last; i++)
        {
            XStation left = stations[i];
            XStation right = stations[i + 1];
            if (clampedX < left.x || clampedX > right.x)
                continue;

            ThreeDCFDSample leftSample;
            ThreeDCFDSample rightSample;
            if (!TrySampleStation(left, radius, out leftSample) ||
                !TrySampleStation(right, radius, out rightSample))
            {
                return false;
            }

            sample = LerpSample(leftSample, rightSample, Mathf.InverseLerp(left.x, right.x, clampedX));
            return true;
        }

        return TrySampleStation(stations[last], radius, out sample);
    }

    public bool TryGetRadiusAtX(float x, out float radius)
    {
        radius = 0f;
        if (!hasData)
            return false;

        float clampedX = Mathf.Clamp(x, minX, maxX);
        if (stations.Count == 1 || clampedX <= stations[0].x)
        {
            radius = stations[0].maxRadius;
            return true;
        }

        int last = stations.Count - 1;
        if (clampedX >= stations[last].x)
        {
            radius = stations[last].maxRadius;
            return true;
        }

        for (int i = 0; i < last; i++)
        {
            XStation left = stations[i];
            XStation right = stations[i + 1];
            if (clampedX < left.x || clampedX > right.x)
                continue;

            radius = Mathf.Lerp(left.maxRadius, right.maxRadius, Mathf.InverseLerp(left.x, right.x, clampedX));
            return true;
        }

        radius = stations[last].maxRadius;
        return true;
    }

    private void CacheStation(XStation station)
    {
        station.points.Sort(CompareByAbsY);

        List<SolverPoint> radialPoints = new List<SolverPoint>();
        float lastRadius = -1f;
        for (int i = 0; i < station.points.Count; i++)
        {
            SolverPoint point = station.points[i];
            float radius = Mathf.Abs(point.y);
            station.maxRadius = Mathf.Max(station.maxRadius, radius);

            if (lastRadius >= 0f && Mathf.Abs(radius - lastRadius) <= StationTolerance)
                continue;

            radialPoints.Add(point);
            lastRadius = radius;
        }

        int count = radialPoints.Count;
        station.normalizedRadius = new float[count];
        station.samples = new ThreeDCFDSample[count];
        float maxRadius = Mathf.Max(0.0001f, station.maxRadius);

        for (int i = 0; i < count; i++)
        {
            SolverPoint point = radialPoints[i];
            station.normalizedRadius[i] = Mathf.Clamp01(Mathf.Abs(point.y) / maxRadius);
            station.samples[i] = ToSample(point);
        }
    }

    private bool TrySampleStation(XStation station, float radius, out ThreeDCFDSample sample)
    {
        sample = default;
        if (station == null || station.samples == null || station.samples.Length == 0)
            return false;

        if (station.samples.Length == 1)
        {
            sample = station.samples[0];
            return true;
        }

        float normalizedRadius = Mathf.Clamp01(radius / Mathf.Max(0.0001f, station.maxRadius));
        float[] radii = station.normalizedRadius;
        ThreeDCFDSample[] samples = station.samples;

        if (normalizedRadius <= radii[0])
        {
            sample = samples[0];
            return true;
        }

        int last = samples.Length - 1;
        if (normalizedRadius >= radii[last])
        {
            sample = samples[last];
            return true;
        }

        for (int i = 0; i < last; i++)
        {
            if (normalizedRadius < radii[i] || normalizedRadius > radii[i + 1])
                continue;

            sample = LerpSample(samples[i], samples[i + 1], Mathf.InverseLerp(radii[i], radii[i + 1], normalizedRadius));
            return true;
        }

        sample = samples[last];
        return true;
    }

    private ThreeDCFDSample ToSample(SolverPoint point)
    {
        return new ThreeDCFDSample
        {
            mach = point.mach,
            pressure = point.pressure,
            temperature = point.temperature,
            density = point.density,
            velocityX = point.velocityX,
            velocityY = point.velocityY,
            speed = CFDColorMap.ResolveSpeed(point)
        };
    }

    private ThreeDCFDSample LerpSample(ThreeDCFDSample a, ThreeDCFDSample b, float t)
    {
        return new ThreeDCFDSample
        {
            mach = Mathf.Lerp(a.mach, b.mach, t),
            pressure = Mathf.Lerp(a.pressure, b.pressure, t),
            temperature = Mathf.Lerp(a.temperature, b.temperature, t),
            density = Mathf.Lerp(a.density, b.density, t),
            velocityX = Mathf.Lerp(a.velocityX, b.velocityX, t),
            velocityY = Mathf.Lerp(a.velocityY, b.velocityY, t),
            speed = Mathf.Lerp(a.speed, b.speed, t)
        };
    }

    private int CompareByXThenAbsY(SolverPoint a, SolverPoint b)
    {
        int xCompare = a.x.CompareTo(b.x);
        return xCompare != 0 ? xCompare : Mathf.Abs(a.y).CompareTo(Mathf.Abs(b.y));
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
