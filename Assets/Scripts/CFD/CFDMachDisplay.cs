using System.Collections;
using System.Globalization;
using TMPro;
using UnityEngine;

public class CFDMachDisplay : MonoBehaviour
{
    [Header("Data Source")]
    [SerializeField] private CFDDataLoader dataLoader;
    [SerializeField] private CFDGeometryMatcher geometryMatcher;

    [Header("Mach Value Labels")]
    [SerializeField] private TMP_Text inletMachText;
    [SerializeField] private TMP_Text throatMachText;
    [SerializeField] private TMP_Text exitMachText;

    private const string MissingValueText = "Mach: --";
    private bool loggedWaitingForLiveSolverData;

    private void Start()
    {
        StartCoroutine(UpdateMachDisplayAfterDataLoad());
    }

    private IEnumerator UpdateMachDisplayAfterDataLoad()
    {
        yield return null;

        if (dataLoader != null && dataLoader.IsUsingLiveSolverData)
            yield break;

        if (IsWaitingForLiveSolverData())
        {
            LogWaitingForLiveSolverData();
            SetAllMissing();
            yield break;
        }

        if (TryUpdateMachDisplay())
        {
            Debug.Log("CFDMachDisplay updated after CFD data load.");
            Debug.Log("CFDMachDisplay initialized successfully.");
        }
    }

    public void UpdateMachDisplay()
    {
        TryUpdateMachDisplay();
    }

    public void RefreshDisplay()
    {
        TryUpdateMachDisplay();
    }

    private bool TryUpdateMachDisplay()
    {
        if (!HasRequiredReferences())
        {
            SetAllMissing();
            return false;
        }

        if (IsWaitingForLiveSolverData())
        {
            LogWaitingForLiveSolverData();
            SetAllMissing();
            return false;
        }

        if (!dataLoader.IsUsingLiveSolverData && geometryMatcher != null && !geometryMatcher.IsGeometryMatched())
        {
            SetAllNoMatchingDataset();
            return false;
        }

        if (dataLoader.IsUsingLiveSolverData)
            return TryUpdateLiveMachDisplay();

        CFDPoint inletPoint = dataLoader.GetInletPoint();
        CFDPoint throatPoint = dataLoader.GetThroatPoint();
        CFDPoint exitPoint = dataLoader.GetExitPoint();

        SetMachText(inletMachText, inletPoint);
        SetMachText(throatMachText, throatPoint);
        SetMachText(exitMachText, exitPoint);

        return true;
    }

    private bool TryUpdateLiveMachDisplay()
    {
        if (dataLoader.cfdPoints == null || dataLoader.cfdPoints.Count == 0)
        {
            SetAllMissing();
            return false;
        }

        float inletX = FindMinimumX();
        float exitX = FindMaximumX();
        float throatX = FindThroatStationX();

        float inletMach = AverageMachAtStation(inletX);
        float throatMach = AverageMachAtStation(throatX);
        float exitMach = AverageMachAtStation(exitX);

        SetMachText(inletMachText, inletMach);
        SetMachText(throatMachText, throatMach);
        SetMachText(exitMachText, exitMach);

        Debug.Log("Live station Mach: inlet=" + inletMach.ToString("0.000", CultureInfo.InvariantCulture) +
            ", throat=" + throatMach.ToString("0.000", CultureInfo.InvariantCulture) +
            ", exit=" + exitMach.ToString("0.000", CultureInfo.InvariantCulture) + ".");

        return true;
    }

    private void SetMachText(TMP_Text targetText, CFDPoint point)
    {
        if (targetText == null)
            return;

        if (point == null)
        {
            targetText.text = MissingValueText;
            return;
        }

        targetText.text = "Mach: " + point.mach.ToString("0.000", CultureInfo.InvariantCulture);
    }

    private void SetMachText(TMP_Text targetText, float mach)
    {
        if (targetText != null)
            targetText.text = "Mach: " + mach.ToString("0.000", CultureInfo.InvariantCulture);
    }

    private float FindMinimumX()
    {
        float minimumX = dataLoader.cfdPoints[0].x;

        for (int i = 1; i < dataLoader.cfdPoints.Count; i++)
        {
            if (dataLoader.cfdPoints[i].x < minimumX)
                minimumX = dataLoader.cfdPoints[i].x;
        }

        return minimumX;
    }

    private float FindMaximumX()
    {
        float maximumX = dataLoader.cfdPoints[0].x;

        for (int i = 1; i < dataLoader.cfdPoints.Count; i++)
        {
            if (dataLoader.cfdPoints[i].x > maximumX)
                maximumX = dataLoader.cfdPoints[i].x;
        }

        return maximumX;
    }

    private float FindThroatStationX()
    {
        float selectedX = dataLoader.cfdPoints[0].x;
        float selectedMaxAbsY = float.MaxValue;

        for (int i = 0; i < dataLoader.cfdPoints.Count; i++)
        {
            float stationX = dataLoader.cfdPoints[i].x;
            if (HasEarlierMatchingStation(stationX, i))
                continue;

            float maxAbsY = MaxAbsYAtStation(stationX);
            if (maxAbsY < selectedMaxAbsY)
            {
                selectedMaxAbsY = maxAbsY;
                selectedX = stationX;
            }
        }

        return selectedX;
    }

    private float AverageMachAtStation(float stationX)
    {
        float machTotal = 0f;
        int count = 0;

        for (int i = 0; i < dataLoader.cfdPoints.Count; i++)
        {
            if (!IsSameStation(dataLoader.cfdPoints[i].x, stationX))
                continue;

            machTotal += dataLoader.cfdPoints[i].mach;
            count++;
        }

        return count == 0 ? 0f : machTotal / count;
    }

    private float MaxAbsYAtStation(float stationX)
    {
        float maxAbsY = 0f;

        for (int i = 0; i < dataLoader.cfdPoints.Count; i++)
        {
            if (!IsSameStation(dataLoader.cfdPoints[i].x, stationX))
                continue;

            maxAbsY = Mathf.Max(maxAbsY, Mathf.Abs(dataLoader.cfdPoints[i].y));
        }

        return maxAbsY;
    }

    private bool HasEarlierMatchingStation(float stationX, int currentIndex)
    {
        for (int i = 0; i < currentIndex; i++)
        {
            if (IsSameStation(dataLoader.cfdPoints[i].x, stationX))
                return true;
        }

        return false;
    }

    private bool IsSameStation(float a, float b)
    {
        return Mathf.Abs(a - b) <= 0.0001f;
    }

    private bool HasRequiredReferences()
    {
        bool hasRequiredReferences = true;

        if (dataLoader == null)
        {
            Debug.LogError("CFDMachDisplay: Missing CFDDataLoader reference.");
            hasRequiredReferences = false;
        }

        if (inletMachText == null)
        {
            Debug.LogError("CFDMachDisplay: Missing inlet TMP_Text reference.");
            hasRequiredReferences = false;
        }

        if (throatMachText == null)
        {
            Debug.LogError("CFDMachDisplay: Missing throat TMP_Text reference.");
            hasRequiredReferences = false;
        }

        if (exitMachText == null)
        {
            Debug.LogError("CFDMachDisplay: Missing exit TMP_Text reference.");
            hasRequiredReferences = false;
        }

        return hasRequiredReferences;
    }

    private bool IsWaitingForLiveSolverData()
    {
        return dataLoader != null &&
            !dataLoader.IsUsingLiveSolverData &&
            !dataLoader.IsCsvStartupLoadEnabled &&
            (dataLoader.cfdPoints == null || dataLoader.cfdPoints.Count == 0);
    }

    private void LogWaitingForLiveSolverData()
    {
        if (loggedWaitingForLiveSolverData)
            return;

        Debug.Log("CFDMachDisplay: Waiting for live solver data.");
        loggedWaitingForLiveSolverData = true;
    }

    private void SetAllMissing()
    {
        SetMissing(inletMachText);
        SetMissing(throatMachText);
        SetMissing(exitMachText);
    }

    private void SetAllNoMatchingDataset()
    {
        SetNoMatchingDataset(inletMachText);
        SetNoMatchingDataset(throatMachText);
        SetNoMatchingDataset(exitMachText);
    }

    private void SetMissing(TMP_Text targetText)
    {
        if (targetText != null)
            targetText.text = MissingValueText;
    }

    private void SetNoMatchingDataset(TMP_Text targetText)
    {
        if (targetText != null)
            targetText.text = "No matching CFD dataset";
    }
}
