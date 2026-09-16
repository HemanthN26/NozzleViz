using System;
using System.Collections.Generic;
using System.Globalization;
using UnityEngine;

[Serializable]
public class CFDPoint
{
    public float x;
    public float y;
    public float mach;
    public float temperature;
    public float pressure;
    public float velocityX;
    public float velocityY;
    public float speed;
    public float velocity;
    public float density;

    public CFDPoint(float x, float y, float mach)
        : this(x, y, mach, 0f, 0f)
    {
    }

    public CFDPoint(float x, float y, float mach, float temperature, float pressure)
        : this(x, y, mach, temperature, pressure, 0f, 0f)
    {
    }

    public CFDPoint(float x, float y, float mach, float temperature, float pressure, float velocity, float density)
    {
        this.x = x;
        this.y = y;
        this.mach = mach;
        this.temperature = temperature;
        this.pressure = pressure;
        this.velocityX = velocity;
        this.velocityY = 0f;
        this.speed = velocity;
        this.velocity = velocity;
        this.density = density;
    }

    public CFDPoint(float x, float y, float mach, float temperature, float pressure, float velocityX, float velocityY, float speed, float density)
    {
        this.x = x;
        this.y = y;
        this.mach = mach;
        this.temperature = temperature;
        this.pressure = pressure;
        this.velocityX = velocityX;
        this.velocityY = velocityY;
        this.speed = speed;
        this.velocity = speed;
        this.density = density;
    }
}

public class CFDDataLoader : MonoBehaviour
{
    [SerializeField] private TextAsset csvFile;
    [SerializeField] private bool loadOnStart = true;

    public List<CFDPoint> cfdPoints = new List<CFDPoint>();

    private const int ExpectedMinimumColumnCount = 3;

    public bool IsUsingLiveSolverData { get; private set; }
    public bool IsCsvStartupLoadEnabled => loadOnStart;

    private void Start()
    {
        if (loadOnStart)
            LoadCsv();
        else
            Debug.Log("CFDDataLoader: CSV startup load disabled for live solver workflow.");
    }

    public void SetCsvStartupLoadEnabled(bool enabled)
    {
        loadOnStart = enabled;
    }

    public void LoadCsv()
    {
        if (IsUsingLiveSolverData)
            return;

        cfdPoints.Clear();

        if (!csvFile)
        {
            Debug.LogError("CFDDataLoader: No CSV file assigned.");
            return;
        }

        string[] rows = csvFile.text.Split(new[] { "\r\n", "\n" }, StringSplitOptions.None);

        for (int i = 1; i < rows.Length; i++)
        {
            ParseRow(rows[i], i + 1);
        }

        Debug.Log("CFDDataLoader: Total loaded points: " + cfdPoints.Count);
        LogStationMachValues();
    }

    public bool LoadFromSolverResponse(SolverResponse response)
    {
        if (response == null)
        {
            Debug.LogError("CFDDataLoader: Cannot load live CFD data because solver response is null.");
            return false;
        }

        if (!response.success)
        {
            Debug.LogError("CFDDataLoader: Cannot load live CFD data because solver response was unsuccessful.");
            return false;
        }

        if (response.points == null || response.points.Length == 0)
        {
            Debug.LogError("CFDDataLoader: Cannot load live CFD data because solver response has no points.");
            return false;
        }

        List<CFDPoint> livePoints = new List<CFDPoint>(response.points.Length);

        for (int i = 0; i < response.points.Length; i++)
        {
            SolverPoint point = response.points[i];
            if (point == null)
                continue;

            if (!IsFinite(point.x) ||
                !IsFinite(point.y) ||
                !IsFinite(point.mach) ||
                !IsFinite(point.temperature) ||
                !IsFinite(point.pressure))
            {
                continue;
            }

            livePoints.Add(new CFDPoint(
                point.x,
                point.y,
                point.mach,
                point.temperature,
                point.pressure,
                ResolveSpeed(point),
                point.density));
            CFDPoint livePoint = livePoints[livePoints.Count - 1];
            livePoint.velocityX = point.velocityX;
            livePoint.velocityY = point.velocityY;
            livePoint.speed = ResolveSpeed(point);
            livePoint.velocity = livePoint.speed;
        }

        if (livePoints.Count == 0)
        {
            Debug.LogError("CFDDataLoader: Solver response did not contain any valid finite CFD points.");
            return false;
        }

        cfdPoints.Clear();
        cfdPoints.AddRange(livePoints);
        IsUsingLiveSolverData = true;

        Debug.Log("Loaded " + cfdPoints.Count + " live CFD points from solver response.");
        return true;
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

    public CFDPoint GetInletPoint()
    {
        if (!HasLoadedPoints())
            return null;

        return cfdPoints[0];
    }

    public CFDPoint GetThroatPoint()
    {
        if (!HasLoadedPoints())
            return null;

        CFDPoint throatPoint = cfdPoints[0];

        for (int i = 1; i < cfdPoints.Count; i++)
        {
            if (cfdPoints[i].y < throatPoint.y)
                throatPoint = cfdPoints[i];
        }

        return throatPoint;
    }

    public CFDPoint GetExitPoint()
    {
        if (!HasLoadedPoints())
            return null;

        return cfdPoints[cfdPoints.Count - 1];
    }

    private bool HasLoadedPoints()
    {
        if (cfdPoints.Count > 0)
            return true;

        Debug.LogWarning("CFDDataLoader: No CFD points are loaded.");
        return false;
    }

    private void LogStationMachValues()
    {
        if (cfdPoints.Count == 0)
            return;

        CFDPoint inletPoint = GetInletPoint();
        CFDPoint throatPoint = GetThroatPoint();
        CFDPoint exitPoint = GetExitPoint();

        Debug.Log("CFDDataLoader: Inlet Mach: " + inletPoint.mach.ToString("0.000", CultureInfo.InvariantCulture));
        Debug.Log("CFDDataLoader: Throat Mach: " + throatPoint.mach.ToString("0.000", CultureInfo.InvariantCulture));
        Debug.Log("CFDDataLoader: Exit Mach: " + exitPoint.mach.ToString("0.000", CultureInfo.InvariantCulture));
    }

    private void ParseRow(string row, int lineNumber)
    {
        if (string.IsNullOrWhiteSpace(row))
            return;

        string[] values = row.Split(',');

        if (values.Length < ExpectedMinimumColumnCount)
        {
            Debug.LogWarning("CFDDataLoader: Skipping malformed row " + lineNumber +
                ". Expected at least 3 columns, found " + values.Length + ".");
            return;
        }

        if (!TryParseFloat(values[0], out float x) ||
            !TryParseFloat(values[1], out float y) ||
            !TryParseFloat(values[2], out float mach))
        {
            Debug.LogWarning("CFDDataLoader: Skipping malformed row " + lineNumber +
                ". Could not parse x_m, y_m, or Mach.");
            return;
        }

        cfdPoints.Add(new CFDPoint(x, y, mach));
    }

    private bool TryParseFloat(string value, out float result)
    {
        return float.TryParse(
            value.Trim(),
            NumberStyles.Float,
            CultureInfo.InvariantCulture,
            out result);
    }

    private bool IsFinite(float value)
    {
        return !float.IsNaN(value) && !float.IsInfinity(value);
    }
}
