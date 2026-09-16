using System;

[Serializable]
public class SolverResponse
{
    public bool success;
    public string error;
    public SolverResponseMetadata metadata;
    public SolverRequest input;
    public SolverResponseFixed @fixed;
    public SolverResponseSummary summary;
    public CEEMeshBlock ceeMesh;
    public SolverPoint[] points;
    public SolverPoint[] plumePoints;
}

[Serializable]
public class SolverResponseMetadata
{
    public string solver;
    public string profile;
    public string solverProfile;
    public int nx;
    public int ny;
    public int nxTotal;
    public int nxNozzle;
    public int nxPlume;
    public int totalCells;
    public int nozzlePointCount;
    public int plumePointCount;
    public bool plumeEnabled;
    public float plumeFactor;
    public float plumeLength;
    public float plumeXMin;
    public float plumeXMax;
    public int lipIndex;
    public float ambientPressurePa;
    public float ambientTemperatureK;
    public int iterations;
    public bool converged;
    public float relativeResidual;
    public bool finiteNonConvergedVisualization;
    public float visualizationResidualThreshold;
    public float trueConvergenceTolerance;
    public int visualizationBestIteration;
    public float visualizationBestResidual;
    public string visualizationStage;
    public int visualizationStageIndex;
    public int visualizationStagePass;
    public int visualizationNx;
    public int visualizationNy;
    public int visualizationNpl;
    public int passEndIteration;
    public float passEndResidual;
    public int residualSampleInterval;
    public ResidualHistorySample[] residualHistorySamples;
    public string pressureUnit;
    public string temperatureUnit;
    public string densityUnit;
    public string velocityUnit;
    public string inletPressureType;
    public string inletTemperatureType;
    public string inletBoundaryCondition;
    public float inletStaticPressurePa;
    public float inletStaticTemperatureK;
    public float inletStaticDensityKgM3;
    public float inletStaticVelocityMS;
}

[Serializable]
public class ResidualHistorySample
{
    public int iteration;
    public float relativeResidual;
}

[Serializable]
public class SolverResponseFixed
{
    public float inletDiameter;
    public float throatDiameter;
    public float convergingLength;
    public float meshCluster;
    public int order;
    public float cfl;
    public int maxIterations;
    public float tolerance;
}

[Serializable]
public class SolverResponseSummary
{
    public float minMach;
    public float maxMach;
    public float minTemperature;
    public float maxTemperature;
    public float minPressure;
    public float maxPressure;
    public float minDensity;
    public float maxDensity;
    public float minVelocity;
    public float maxVelocity;
}

[Serializable]
public class SolverPoint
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
}

[Serializable]
public class CEEMeshBlock
{
    public int nx;
    public int ny;
    public int nxNozzle;
    public int nxPlume;
    public bool axisymmetric;
    public bool hasFullScalars;
    public float[] nodeX;
    public float[] nodeY;
    public CEEMeshCell[] cells;
}

[Serializable]
public class CEEMeshCell
{
    public int cellId;
    public int i;
    public int j;
    public string zone;
    public string region;
    public float mach;
    public float pressure;
    public float temperature;
    public float velocityX;
    public float velocityY;
    public float velocity;
    public float density;
}

[Serializable]
public class SolverErrorResponse
{
    public string detail;
}
