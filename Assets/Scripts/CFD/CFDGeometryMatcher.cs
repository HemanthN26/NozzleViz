using UnityEngine;

public class CFDGeometryMatcher : MonoBehaviour
{
    [Header("Geometry Sources")]
    public GeometryOnboardingController geometryController;
    public CFDDataLoader dataLoader;

    [Header("Tolerances")]
    public float radiusTolerance = 0.05f;
    public float lengthTolerance = 0.1f;

    public bool IsGeometryMatched()
    {
        if (geometryController == null)
        {
            Debug.LogError("CFDGeometryMatcher: Missing GeometryOnboardingController reference.");
            return false;
        }

        if (dataLoader == null)
        {
            Debug.LogError("CFDGeometryMatcher: Missing CFDDataLoader reference.");
            return false;
        }

        CFDPoint inletPoint = dataLoader.GetInletPoint();
        CFDPoint throatPoint = dataLoader.GetThroatPoint();
        CFDPoint exitPoint = dataLoader.GetExitPoint();

        if (inletPoint == null || throatPoint == null || exitPoint == null)
        {
            Debug.LogError("CFDGeometryMatcher: Cannot match geometry because CFD dataset points are unavailable.");
            return false;
        }

        NozzleGeometryData userGeometry = geometryController.GetCurrentGeometry();

        float userInletRadius = userGeometry.inletDiameter / 2f;
        float userThroatRadius = userGeometry.throatDiameter / 2f;
        float userOutletRadius = userGeometry.outletDiameter / 2f;

        float inletX = inletPoint.x;
        float throatX = throatPoint.x;
        float exitX = exitPoint.x;

        float datasetConvergingLength = Mathf.Abs(throatX - inletX);
        float datasetDivergingLength = Mathf.Abs(exitX - throatX);

        bool inletRadiusMatches = IsWithinTolerance(userInletRadius, inletPoint.y, radiusTolerance);
        bool throatRadiusMatches = IsWithinTolerance(userThroatRadius, throatPoint.y, radiusTolerance);
        bool outletRadiusMatches = IsWithinTolerance(userOutletRadius, exitPoint.y, radiusTolerance);
        bool convergingLengthMatches = IsWithinTolerance(
            userGeometry.convergingLength,
            datasetConvergingLength,
            lengthTolerance);
        bool divergingLengthMatches = IsWithinTolerance(
            userGeometry.divergingLength,
            datasetDivergingLength,
            lengthTolerance);

        bool isMatched = inletRadiusMatches &&
            throatRadiusMatches &&
            outletRadiusMatches &&
            convergingLengthMatches &&
            divergingLengthMatches;

        Debug.Log("CFDGeometryMatcher: User inlet radius: " + userInletRadius +
            " / Dataset inlet radius: " + inletPoint.y);
        Debug.Log("CFDGeometryMatcher: User throat radius: " + userThroatRadius +
            " / Dataset throat radius: " + throatPoint.y);
        Debug.Log("CFDGeometryMatcher: User outlet radius: " + userOutletRadius +
            " / Dataset outlet radius: " + exitPoint.y);
        Debug.Log("CFDGeometryMatcher: User converging length: " + userGeometry.convergingLength +
            " / Dataset converging length: " + datasetConvergingLength);
        Debug.Log("CFDGeometryMatcher: User diverging length: " + userGeometry.divergingLength +
            " / Dataset diverging length: " + datasetDivergingLength);
        Debug.Log("CFDGeometryMatcher: Geometry match result: " + isMatched);

        return isMatched;
    }

    private bool IsWithinTolerance(float userValue, float datasetValue, float tolerance)
    {
        return Mathf.Abs(userValue - datasetValue) <= tolerance;
    }
}
