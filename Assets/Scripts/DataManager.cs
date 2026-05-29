using UnityEngine;

public class DataManager : MonoBehaviour
{
    [Header("CSV Files")]
    [SerializeField] private TextAsset subsonicCsv;
    [SerializeField] private TextAsset supersonicCsv;
    [SerializeField] private TextAsset shockCsv;

    [Header("Scene References")]
    [SerializeField] private NozzleVisualizer nozzleVisualizer;

    public FlowType CurrentFlowType { get; private set; } = FlowType.Subsonic;
    public FlowVariable CurrentVariable { get; private set; } = FlowVariable.Pressure;

    private FlowDataset subsonicData;
    private FlowDataset supersonicData;
    private FlowDataset shockData;

    private void Awake()
    {
        subsonicData = CSVLoader.Load(subsonicCsv);
        supersonicData = CSVLoader.Load(supersonicCsv);
        shockData = CSVLoader.Load(shockCsv);
    }

    private void Start()
    {
        RefreshVisualization();
    }

    public void SetSubsonicFlow()
    {
        SetFlowType(FlowType.Subsonic);
    }

    public void SetSupersonicFlow()
    {
        SetFlowType(FlowType.Supersonic);
    }

    public void SetShockFlow()
    {
        SetFlowType(FlowType.Shock);
    }

    public void ShowPressure()
    {
        SetVariable(FlowVariable.Pressure);
    }

    public void ShowTemperature()
    {
        SetVariable(FlowVariable.Temperature);
    }

    public void ShowVelocity()
    {
        SetVariable(FlowVariable.Velocity);
    }

    public void ShowDensity()
    {
        SetVariable(FlowVariable.Density);
    }

    public void ShowMach()
    {
        SetVariable(FlowVariable.Mach);
    }

    private void SetFlowType(FlowType flowType)
    {
        CurrentFlowType = flowType;
        RefreshVisualization();
    }

    private void SetVariable(FlowVariable variable)
    {
        CurrentVariable = variable;
        RefreshVisualization();
    }

    private void RefreshVisualization()
    {
        FlowDataset dataset = GetCurrentDataset();

        if (dataset == null || !dataset.HasData)
        {
            Debug.LogWarning($"DataManager: No data available for {CurrentFlowType}.");
            return;
        }

        if (nozzleVisualizer == null)
        {
            Debug.LogError("DataManager: Missing NozzleVisualizer reference.");
            return;
        }

        nozzleVisualizer.UpdateVisualization(dataset.GetValues(CurrentVariable));
    }

    private FlowDataset GetCurrentDataset()
    {
        switch (CurrentFlowType)
        {
            case FlowType.Subsonic:
                return subsonicData;
            case FlowType.Supersonic:
                return supersonicData;
            case FlowType.Shock:
                return shockData;
            default:
                return subsonicData;
        }
    }
}
