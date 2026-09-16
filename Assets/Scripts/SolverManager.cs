using System;
using System.Collections;
using System.Net;
using System.Text;
using TMPro;
using UnityEngine;
using UnityEngine.Networking;
using UnityEngine.UI;

public class SolverManager : MonoBehaviour
{
    private const float OutletDiameterMin = 2.2f;
    private const float OutletDiameterMax = 20f;
    private const float DiffuserLengthMin = 2.0f;
    private const float DiffuserLengthMax = 100f;
    private const float InletTemperatureMinK = 2200f;
    private const float InletTemperatureMaxK = 2500f;
    private const float InletPressureMinBar = 10f;
    private const float InletPressureMaxBar = 30f;

    [SerializeField] private GeometryOnboardingController geometryController;
    // Kept for backward compatibility with older scenes. The combined onboarding
    // flow now reads inlet conditions from GeometryOnboardingController.
    [SerializeField] private FlowInitializationController flowInitializationController;

    [Header("Backend")]
    // For Quest deployment, replace localhost with the PC LAN IP.
    [SerializeField] private string backendUrl = "http://127.0.0.1:8000/solve";
    [SerializeField] private int requestTimeoutSeconds = 360;
    [SerializeField] private int jobStartTimeoutSeconds = 30;
    [SerializeField] private int jobStatusTimeoutSeconds = 10;
    [SerializeField] private int jobResultTimeoutSeconds = 60;
    [SerializeField] private float jobPollIntervalSeconds = 3f;
    [SerializeField] private TMP_Text statusText;

    [Header("Live CFD Refresh")]
    [SerializeField] private bool disableCsvStartupForLiveSolverWorkflow = true;
    [SerializeField] private CFDDataLoader cfdDataLoader;
    [SerializeField] private CFDMachDisplay cfdMachDisplay;
    [SerializeField] private CFDPointVisualizer cfdPointVisualizer;
    [SerializeField] private CFDScalarFieldRenderer cfdScalarFieldRenderer;
    [SerializeField] private DashboardManager dashboardManager;

    private SolverResponse latestSolverResponse;
    private bool isRequestRunning;
    private bool backendHealthConfirmed;
    private string activeJobId;
    private string lastCompletedJobId;
    private bool cancelRequested;
    private bool shutdownCancelSent;
    private GameObject solverProgressPopupRoot;
    private RectTransform solverProgressSpinner;
    private TMP_Text solverProgressStageText;
    private TMP_Text solverProgressMeshText;
    private TMP_Text solverProgressIterationText;
    private TMP_Text solverProgressResidualText;
    private TMP_Text solverProgressTargetText;
    private TMP_Text solverProgressElapsedText;
    private TMP_Text solverProgressMessageText;
    private Button solverProgressCancelButton;

    public bool HasSolverResult => latestSolverResponse != null && latestSolverResponse.success;

    private void Awake()
    {
        VisualizationLayerUtility.ExcludeVisualizationLayersFromMainCameras();
        DisableCsvStartupIfUsingLiveWorkflow();
        DisableLegacyPointVisualizationIfUsingLiveWorkflow();
        SetStatus("Ready");
        EnsureDashboardManagerReference();
    }

    private void Update()
    {
        if (solverProgressPopupRoot != null && solverProgressPopupRoot.activeSelf && solverProgressSpinner != null)
            solverProgressSpinner.Rotate(0f, 0f, -180f * Time.unscaledDeltaTime);
    }

    private void OnApplicationQuit()
    {
        TryCancelActiveJobBlocking("application quit");
    }

    private void OnDestroy()
    {
        TryCancelActiveJobBlocking("destroy");
    }

    public SolverRequest GetCurrentSolverRequest()
    {
        if (!ValidateReferences())
            return null;

        NozzleGeometryData geometry = geometryController.GetCurrentGeometry();
        FlowInitializationData inletConditions = geometryController.GetCurrentInletConditions();
        SolverRequest request = BuildRequest(geometry, inletConditions);

        if (!ValidateRequest(request))
            return null;

        return request;
    }

    public void PrepareSolverRequest()
    {
        PrepareSolverRequest(null);
    }

    public void PrepareSolverRequest(Action<SolverResponse> onSuccess)
    {
        if (isRequestRunning)
        {
            Debug.Log("Solver request already running. Ignoring duplicate Generate press.");
            return;
        }

        StartCoroutine(SendSolverRequestCoroutine(onSuccess));
    }

    public SolverResponse GetLatestSolverResponse()
    {
        return latestSolverResponse;
    }

    public void ClearResult()
    {
        latestSolverResponse = null;
        lastCompletedJobId = null;
        SetStatus("Ready");
    }

    private IEnumerator SendSolverRequestCoroutine(Action<SolverResponse> onSuccess)
    {
        isRequestRunning = true;
        cancelRequested = false;
        shutdownCancelSent = false;
        ShowSolverProgressPopup();
        SetProgressPopupPreparing();
        SetStatus("Preparing request...");
        Debug.Log("Preparing solver request...");

        SolverRequest request = GetCurrentSolverRequest();
        if (request == null)
        {
            SetStatus("Simulation failed");
            HideSolverProgressPopup();
            isRequestRunning = false;
            yield break;
        }

        if (!backendHealthConfirmed)
        {
            bool healthOk = false;
            yield return CheckBackendHealthCoroutine(result => healthOk = result);
            if (!healthOk)
            {
                SetStatus("Simulation failed");
                HideSolverProgressPopup();
                isRequestRunning = false;
                yield break;
            }
        }

        SetStatus("Running CFD simulation...");
        Debug.Log("Starting solver job...");

        SolverJobStartResponse startResponse = null;
        yield return StartSolverJobCoroutine(request, response => startResponse = response);
        if (startResponse == null || string.IsNullOrWhiteSpace(startResponse.jobId))
        {
            HideSolverProgressPopup();
            isRequestRunning = false;
            yield break;
        }

        activeJobId = startResponse.jobId;
        Debug.Log("[Solver] Job started: " + activeJobId);

        SolverResponse finalResponse = null;
        yield return PollSolverJobCoroutine(activeJobId, response => finalResponse = response);
        if (finalResponse != null && finalResponse.success)
            lastCompletedJobId = activeJobId;
        activeJobId = null;

        if (finalResponse == null)
        {
            if (!cancelRequested)
                HideSolverProgressPopup();
            isRequestRunning = false;
            yield break;
        }

        yield return ProcessSuccessfulSolverResponse(finalResponse, onSuccess);
    }

    private IEnumerator StartSolverJobCoroutine(SolverRequest request, Action<SolverJobStartResponse> onComplete)
    {
        string json = JsonUtility.ToJson(request);
        byte[] body = Encoding.UTF8.GetBytes(json);

        using (UnityWebRequest webRequest = new UnityWebRequest(backendUrl, "POST"))
        {
            webRequest.uploadHandler = new UploadHandlerRaw(body);
            webRequest.downloadHandler = new DownloadHandlerBuffer();
            webRequest.SetRequestHeader("Content-Type", "application/json");
            webRequest.timeout = Mathf.Max(5, jobStartTimeoutSeconds);

            float startTime = Time.realtimeSinceStartup;
            Debug.Log(
                $"[Solver] POST {backendUrl}\n" +
                $"[Solver] Timeout: {webRequest.timeout}s\n" +
                $"[Solver] Payload: {json}\n" +
                $"[Solver] Request start: {DateTime.Now:O}");

            yield return webRequest.SendWebRequest();

            float elapsedTime = Time.realtimeSinceStartup - startTime;
            LogRequestCompletion(webRequest, elapsedTime);

            string responseText = webRequest.downloadHandler == null ? string.Empty : webRequest.downloadHandler.text;
            SolverJobStartResponse startResponse = ParseJobStartResponse(responseText);
            if (webRequest.responseCode == 409 && startResponse != null)
            {
                Debug.LogWarning("[Solver] Backend already has an active CFD job: " + startResponse.jobId);
                SetStatus("Solver already running");
                onComplete?.Invoke(null);
                yield break;
            }

            if (HasRequestFailed(webRequest))
            {
                HandleRequestFailure(webRequest, elapsedTime);
                onComplete?.Invoke(null);
                yield break;
            }

            if (startResponse == null || !startResponse.success || string.IsNullOrWhiteSpace(startResponse.jobId))
            {
                Debug.LogError("[Solver] Invalid solver job start response.");
                SetStatus("Simulation failed");
                onComplete?.Invoke(null);
                yield break;
            }

            onComplete?.Invoke(startResponse);
        }
    }

    private IEnumerator StartContinueJobCoroutine(string jobId, Action<SolverJobStartResponse> onComplete)
    {
        string url = GetJobContinueUrl(jobId);
        using (UnityWebRequest webRequest = new UnityWebRequest(url, "POST"))
        {
            webRequest.downloadHandler = new DownloadHandlerBuffer();
            webRequest.timeout = Mathf.Max(5, jobStartTimeoutSeconds);

            float startTime = Time.realtimeSinceStartup;
            Debug.Log("[Solver] POST " + url);
            yield return webRequest.SendWebRequest();

            float elapsedTime = Time.realtimeSinceStartup - startTime;
            LogRequestCompletion(webRequest, elapsedTime);

            string responseText = webRequest.downloadHandler == null ? string.Empty : webRequest.downloadHandler.text;
            SolverJobStartResponse startResponse = ParseJobStartResponse(responseText);
            if (webRequest.responseCode == 409 && startResponse != null)
            {
                Debug.LogWarning("[Solver] Backend already has an active CFD job: " + startResponse.jobId);
                SetStatus("Solver already running");
                onComplete?.Invoke(null);
                yield break;
            }

            if (HasRequestFailed(webRequest))
            {
                HandleRequestFailure(webRequest, elapsedTime);
                onComplete?.Invoke(null);
                yield break;
            }

            onComplete?.Invoke(startResponse);
        }
    }

    private IEnumerator PollSolverJobCoroutine(string jobId, Action<SolverResponse> onComplete)
    {
        int consecutiveStatusFailures = 0;

        while (true)
        {
            if (cancelRequested)
            {
                onComplete?.Invoke(null);
                yield break;
            }

            SolverJobStatusResponse status = null;
            bool statusRequestFailed = false;
            yield return FetchJobStatusCoroutine(
                jobId,
                response => status = response,
                () => statusRequestFailed = true);

            if (statusRequestFailed || status == null)
            {
                consecutiveStatusFailures++;
                SetStatus("Waiting for solver status...");
                if (consecutiveStatusFailures >= 3)
                {
                    Debug.LogError("[Solver] Could not retrieve solver job status after repeated attempts.");
                    SetStatus("Simulation failed");
                    onComplete?.Invoke(null);
                    yield break;
                }

                yield return new WaitForSeconds(jobPollIntervalSeconds);
                continue;
            }

            consecutiveStatusFailures = 0;
            UpdateJobStatusText(status);

            if (string.Equals(status.state, "complete", StringComparison.OrdinalIgnoreCase))
            {
                SolverResponse result = null;
                yield return FetchJobResultCoroutine(jobId, response => result = response);
                onComplete?.Invoke(result);
                yield break;
            }

            if (string.Equals(status.state, "cancelled", StringComparison.OrdinalIgnoreCase))
            {
                SetStatus("Simulation cancelled");
                HideSolverProgressPopup();
                onComplete?.Invoke(null);
                yield break;
            }

            if (string.Equals(status.state, "failed", StringComparison.OrdinalIgnoreCase))
            {
                SolverResponse result = null;
                yield return FetchJobResultCoroutine(jobId, response => result = response);
                if (result != null)
                    Debug.LogError("Solver returned success=false. " + result.error);
                SetStatus("Simulation failed");
                HideSolverProgressPopup();
                onComplete?.Invoke(null);
                yield break;
            }

            yield return new WaitForSeconds(jobPollIntervalSeconds);
        }
    }

    private IEnumerator FetchJobStatusCoroutine(string jobId, Action<SolverJobStatusResponse> onComplete, Action onFailure)
    {
        string url = GetJobStatusUrl(jobId);
        using (UnityWebRequest webRequest = UnityWebRequest.Get(url))
        {
            webRequest.timeout = Mathf.Max(5, jobStatusTimeoutSeconds);
            float startTime = Time.realtimeSinceStartup;
            yield return webRequest.SendWebRequest();
            float elapsedTime = Time.realtimeSinceStartup - startTime;
            LogRequestCompletion(webRequest, elapsedTime);

            if (HasRequestFailed(webRequest))
            {
                Debug.LogWarning("[Solver] Status poll failed for job " + jobId + ".");
                onFailure?.Invoke();
                yield break;
            }

            SolverJobStatusResponse status = ParseJobStatusResponse(webRequest.downloadHandler.text);
            if (status == null)
            {
                Debug.LogWarning("[Solver] Could not parse status for job " + jobId + ".");
                onFailure?.Invoke();
                yield break;
            }

            onComplete?.Invoke(status);
        }
    }

    private IEnumerator FetchJobResultCoroutine(string jobId, Action<SolverResponse> onComplete)
    {
        string url = GetJobResultUrl(jobId);
        using (UnityWebRequest webRequest = UnityWebRequest.Get(url))
        {
            webRequest.timeout = Mathf.Max(10, jobResultTimeoutSeconds);
            float startTime = Time.realtimeSinceStartup;
            yield return webRequest.SendWebRequest();
            float elapsedTime = Time.realtimeSinceStartup - startTime;
            LogRequestCompletion(webRequest, elapsedTime);

            if (webRequest.responseCode == 202)
            {
                Debug.LogWarning("[Solver] Result requested before job completed.");
                SetStatus("Simulation still running...");
                onComplete?.Invoke(null);
                yield break;
            }

            if (HasRequestFailed(webRequest))
            {
                HandleRequestFailure(webRequest, elapsedTime);
                onComplete?.Invoke(null);
                yield break;
            }

            SolverResponse response = ParseSolverResponse(webRequest.downloadHandler.text);
            if (response == null)
            {
                SetStatus("Simulation failed");
                onComplete?.Invoke(null);
                yield break;
            }

            onComplete?.Invoke(response);
        }
    }

    private IEnumerator ProcessSuccessfulSolverResponse(SolverResponse response, Action<SolverResponse> onSuccess)
    {
        SetStatus("Receiving solution...");

        if (!response.success)
        {
            Debug.LogError("Solver returned success=false. " + response.error);
            SetStatus("Simulation failed");
            HideSolverProgressPopup();
            isRequestRunning = false;
            yield break;
        }

        if (!ValidateLiveVisualizationReferences())
        {
            SetStatus("Simulation failed");
            HideSolverProgressPopup();
            isRequestRunning = false;
            yield break;
        }

        bool loaded = cfdDataLoader.LoadFromSolverResponse(response);
        if (!loaded)
        {
            SetStatus("Simulation failed");
            HideSolverProgressPopup();
            isRequestRunning = false;
            yield break;
        }

        latestSolverResponse = response;
        NozzleFixedGeometryConfig.ApplySolverResponseFixedGeometry(response.@fixed);
        isRequestRunning = false;
        activeJobId = null;
        HideSolverProgressPopup();
        onSuccess?.Invoke(response);

        yield return null;

        EnsureDashboardManagerReference();
        cfdMachDisplay.RefreshDisplay();
        cfdScalarFieldRenderer.RefreshScalarField(response);
        if (dashboardManager != null)
        {
            dashboardManager.Configure(this, geometryController, cfdScalarFieldRenderer, ResolveWorldViewParent());
            dashboardManager.EnsureInitialized();
            Debug.Log("SolverManager: Calling DashboardManager.RefreshDashboard().");
            dashboardManager.RefreshDashboard(response);
        }

        Debug.Log("Replaced CSV visualization with live solver result.");
        Debug.Log("Refreshed Main Overview from live solver data.");
        SetStatus("Simulation complete");
        LogSuccessSummary(response);
        Debug.Log("Simulation finished successfully.");
    }

    public bool CanContinueLatestToConvergence()
    {
        return latestSolverResponse != null &&
            latestSolverResponse.success &&
            latestSolverResponse.metadata != null &&
            latestSolverResponse.metadata.finiteNonConvergedVisualization &&
            !latestSolverResponse.metadata.converged &&
            !string.IsNullOrWhiteSpace(lastCompletedJobId) &&
            !isRequestRunning;
    }

    public void ContinueLatestToConvergence()
    {
        if (!CanContinueLatestToConvergence())
            return;

        StartCoroutine(ContinueToConvergenceCoroutine(lastCompletedJobId));
    }

    private IEnumerator ContinueToConvergenceCoroutine(string jobId)
    {
        isRequestRunning = true;
        cancelRequested = false;
        shutdownCancelSent = false;
        activeJobId = jobId;
        ShowSolverProgressPopup();
        SetProgressPopupPreparing();
        SetStatus("Continuing CFD solve to convergence...");

        SolverJobStartResponse startResponse = null;
        yield return StartContinueJobCoroutine(jobId, response => startResponse = response);
        if (startResponse == null || string.IsNullOrWhiteSpace(startResponse.jobId))
        {
            activeJobId = null;
            HideSolverProgressPopup();
            isRequestRunning = false;
            yield break;
        }

        SolverResponse finalResponse = null;
        yield return PollSolverJobCoroutine(jobId, response => finalResponse = response);
        activeJobId = null;

        if (finalResponse == null)
        {
            if (!cancelRequested)
                HideSolverProgressPopup();
            isRequestRunning = false;
            yield break;
        }

        if (finalResponse.success)
            lastCompletedJobId = jobId;
        yield return ProcessSuccessfulSolverResponse(finalResponse, null);
    }

    private IEnumerator CheckBackendHealthCoroutine(Action<bool> onComplete)
    {
        string healthUrl = GetHealthUrl();
        SetStatus("Checking solver backend...");
        Debug.Log("[Solver] GET " + healthUrl);

        using (UnityWebRequest healthRequest = UnityWebRequest.Get(healthUrl))
        {
            healthRequest.timeout = 10;
            float startTime = Time.realtimeSinceStartup;
            yield return healthRequest.SendWebRequest();

            float elapsedTime = Time.realtimeSinceStartup - startTime;
            LogRequestCompletion(healthRequest, elapsedTime);

            bool requestFailed = HasRequestFailed(healthRequest);
            string body = healthRequest.downloadHandler == null ? string.Empty : healthRequest.downloadHandler.text;
            bool solverAvailable = body.Contains("\"solverAvailable\":true") || body.Contains("\"solverAvailable\": true");

            if (requestFailed || healthRequest.responseCode != 200 || !solverAvailable)
            {
                Debug.LogError("Solver backend unavailable. Start the FastAPI server and verify the configured URL.");
                Debug.LogError("[Solver] Health URL: " + healthUrl);
                SetStatus("Solver backend unavailable. Start the FastAPI server and verify the configured URL.");
                onComplete?.Invoke(false);
                yield break;
            }

            backendHealthConfirmed = true;
            Debug.Log("[Solver] Backend health confirmed.");
            onComplete?.Invoke(true);
        }
    }

    private bool ValidateReferences()
    {
        bool isValid = true;

        if (geometryController == null)
        {
            Debug.LogError("SolverManager missing GeometryOnboardingController reference.");
            isValid = false;
        }

        return isValid;
    }

    private bool ValidateLiveVisualizationReferences()
    {
        EnsureDashboardManagerReference();
        bool isValid = true;

        if (cfdDataLoader == null)
        {
            Debug.LogWarning("SolverManager missing CFDDataLoader reference.");
            isValid = false;
        }

        if (cfdMachDisplay == null)
        {
            Debug.LogWarning("SolverManager missing CFDMachDisplay reference.");
            isValid = false;
        }

        if (cfdPointVisualizer == null)
        {
            Debug.LogWarning("SolverManager missing CFDPointVisualizer reference.");
            isValid = false;
        }

        if (cfdScalarFieldRenderer == null)
        {
            Debug.LogWarning("SolverManager missing CFDScalarFieldRenderer reference.");
            isValid = false;
        }

        if (dashboardManager == null)
            Debug.LogWarning("SolverManager missing DashboardManager reference. Main Overview tabs will not refresh.");

        return isValid;
    }

    private void EnsureDashboardManagerReference()
    {
        if (dashboardManager != null)
        {
            dashboardManager.Configure(this, geometryController, cfdScalarFieldRenderer, ResolveWorldViewParent());
            Debug.Log("SolverManager: DashboardManager reference verified. activeInHierarchy=" +
                dashboardManager.gameObject.activeInHierarchy + ", enabled=" + dashboardManager.enabled + ".");
            if (!dashboardManager.gameObject.activeInHierarchy)
                Debug.Log("[Dashboard] MainOverviewPage inactive; visualization pages remain disabled.");
            return;
        }

        GameObject mainOverviewPage = FindSceneObject("MainOverviewPage");
        if (mainOverviewPage == null)
        {
            Debug.LogWarning("SolverManager: MainOverviewPage not found while resolving DashboardManager.");
            return;
        }

        dashboardManager = mainOverviewPage.GetComponent<DashboardManager>();
        if (dashboardManager == null)
        {
            dashboardManager = mainOverviewPage.AddComponent<DashboardManager>();
            Debug.LogWarning("SolverManager: DashboardManager was missing on MainOverviewPage and was added at runtime.");
        }
        else
        {
            Debug.Log("SolverManager: DashboardManager found on MainOverviewPage.");
        }

        dashboardManager.Configure(this, geometryController, cfdScalarFieldRenderer, ResolveWorldViewParent());
        Debug.Log("SolverManager: DashboardManager reference verified. activeInHierarchy=" +
            dashboardManager.gameObject.activeInHierarchy + ", enabled=" + dashboardManager.enabled + ".");
        if (!dashboardManager.gameObject.activeInHierarchy)
            Debug.Log("[Dashboard] MainOverviewPage inactive; visualization pages remain disabled.");
    }

    private void DisableCsvStartupIfUsingLiveWorkflow()
    {
        if (!disableCsvStartupForLiveSolverWorkflow)
            return;

        if (cfdDataLoader == null)
        {
            Debug.LogWarning("SolverManager: Cannot disable CSV startup because CFDDataLoader reference is missing.");
            return;
        }

        cfdDataLoader.SetCsvStartupLoadEnabled(false);
        Debug.Log("SolverManager: Disabled CFDDataLoader CSV startup for live solver workflow.");
    }

    private void DisableLegacyPointVisualizationIfUsingLiveWorkflow()
    {
        if (!disableCsvStartupForLiveSolverWorkflow || cfdPointVisualizer == null)
            return;

        cfdPointVisualizer.DisableLegacyRenderersForLiveWorkflow();
    }

    private Transform ResolveWorldViewParent()
    {
        GameObject pointCloud = FindSceneObject("CFDPointCloud");
        return pointCloud == null ? null : pointCloud.transform;
    }

    private GameObject FindSceneObject(string objectName)
    {
        GameObject activeObject = GameObject.Find(objectName);
        if (activeObject != null)
            return activeObject;

        GameObject[] allObjects = Resources.FindObjectsOfTypeAll<GameObject>();
        for (int i = 0; i < allObjects.Length; i++)
        {
            GameObject candidate = allObjects[i];
            if (candidate.name == objectName && candidate.scene.IsValid())
                return candidate;
        }

        return null;
    }

    private bool HasRequestFailed(UnityWebRequest webRequest)
    {
#if UNITY_2020_1_OR_NEWER
        return webRequest.result == UnityWebRequest.Result.ConnectionError ||
            webRequest.result == UnityWebRequest.Result.ProtocolError ||
            webRequest.result == UnityWebRequest.Result.DataProcessingError;
#else
        return webRequest.isNetworkError || webRequest.isHttpError;
#endif
    }

    private string GetHealthUrl()
    {
        if (string.IsNullOrWhiteSpace(backendUrl))
            return "http://127.0.0.1:8000/health";

        try
        {
            UriBuilder builder = new UriBuilder(backendUrl);
            builder.Path = "/health";
            builder.Query = string.Empty;
            builder.Fragment = string.Empty;
            return builder.Uri.ToString();
        }
        catch (Exception exception)
        {
            Debug.LogWarning("[Solver] Could not derive health URL from backend URL '" + backendUrl + "': " + exception.Message);
            return "http://127.0.0.1:8000/health";
        }
    }

    private void LogRequestCompletion(UnityWebRequest webRequest, float elapsedTime)
    {
        string responseText = webRequest.downloadHandler == null ? string.Empty : webRequest.downloadHandler.text;
        Debug.Log(
            $"[Solver] Result: {webRequest.result}\n" +
            $"[Solver] Response code: {webRequest.responseCode}\n" +
            $"[Solver] Error: {(string.IsNullOrWhiteSpace(webRequest.error) ? "none" : webRequest.error)}\n" +
            $"[Solver] Elapsed: {elapsedTime:0.00}s");

        if (string.IsNullOrWhiteSpace(responseText))
            return;

        if (HasRequestFailed(webRequest) || webRequest.responseCode < 200 || webRequest.responseCode >= 300)
            Debug.Log("[Solver] Response body: " + responseText);
        else
            Debug.Log("[Solver] Response body length: " + responseText.Length + " chars.");
    }

    private void HandleRequestFailure(UnityWebRequest webRequest, float elapsedTime)
    {
        string responseText = webRequest.downloadHandler == null ? string.Empty : webRequest.downloadHandler.text;
        string detail = ExtractErrorDetail(responseText);
        string error = string.IsNullOrWhiteSpace(webRequest.error) ? detail : webRequest.error;
        bool isTimeout = !string.IsNullOrEmpty(error) && error.ToLowerInvariant().Contains("timeout");

        if (isTimeout)
        {
            Debug.LogError("[Solver] Request timed out after " + elapsedTime.ToString("0.00") + " seconds.");
            Debug.LogError("[Solver] Verify backend console for whether /solve was received.");
            Debug.LogError("[Solver] URL: " + backendUrl);
            Debug.LogError("[Solver] Response code: " + webRequest.responseCode);
        }
        else if (webRequest.result == UnityWebRequest.Result.ConnectionError)
        {
            Debug.LogError("Backend unreachable. " + error);
            Debug.LogError("[Solver] URL: " + backendUrl);
        }
        else if (webRequest.result == UnityWebRequest.Result.ProtocolError)
        {
            Debug.LogError("HTTP error. Status " + webRequest.responseCode + ": " + error);
        }
        else if (webRequest.result == UnityWebRequest.Result.DataProcessingError)
        {
            Debug.LogError("Data processing error. " + error);
        }
        else
        {
            Debug.LogError("Solver request failed. " + error);
        }

        SetStatus("Simulation failed");
    }

    private SolverResponse ParseSolverResponse(string json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            Debug.LogError("Invalid JSON. Empty solver response.");
            return null;
        }

        try
        {
            SolverResponse response = JsonUtility.FromJson<SolverResponse>(json);
            if (response == null)
            {
                Debug.LogError("Invalid JSON. Solver response could not be parsed.");
                return null;
            }

            return response;
        }
        catch (Exception exception)
        {
            Debug.LogError("Invalid JSON. " + exception.Message);
            return null;
        }
    }

    private SolverJobStartResponse ParseJobStartResponse(string json)
    {
        if (string.IsNullOrWhiteSpace(json))
            return null;

        try
        {
            return JsonUtility.FromJson<SolverJobStartResponse>(json);
        }
        catch (Exception exception)
        {
            Debug.LogError("Invalid solver job start JSON. " + exception.Message);
            return null;
        }
    }

    private SolverJobStatusResponse ParseJobStatusResponse(string json)
    {
        if (string.IsNullOrWhiteSpace(json))
            return null;

        try
        {
            return JsonUtility.FromJson<SolverJobStatusResponse>(json);
        }
        catch (Exception exception)
        {
            Debug.LogError("Invalid solver job status JSON. " + exception.Message);
            return null;
        }
    }

    private string GetJobStatusUrl(string jobId)
    {
        return GetSolveChildUrl(jobId + "/status");
    }

    private string GetJobResultUrl(string jobId)
    {
        return GetSolveChildUrl(jobId + "/result");
    }

    private string GetJobCancelUrl(string jobId)
    {
        return GetSolveChildUrl(jobId + "/cancel");
    }

    private string GetJobContinueUrl(string jobId)
    {
        return GetSolveChildUrl(jobId + "/continue");
    }

    private string GetSolveChildUrl(string childPath)
    {
        if (string.IsNullOrWhiteSpace(backendUrl))
            return "http://127.0.0.1:8000/solve/" + childPath;

        try
        {
            UriBuilder builder = new UriBuilder(backendUrl);
            string path = builder.Path;
            if (string.IsNullOrEmpty(path) || path == "/")
                path = "/solve";
            path = path.TrimEnd('/') + "/" + childPath;
            builder.Path = path;
            builder.Query = string.Empty;
            builder.Fragment = string.Empty;
            return builder.Uri.ToString();
        }
        catch (Exception exception)
        {
            Debug.LogWarning("[Solver] Could not derive job URL from backend URL '" + backendUrl + "': " + exception.Message);
            return "http://127.0.0.1:8000/solve/" + childPath;
        }
    }

    private void UpdateJobStatusText(SolverJobStatusResponse status)
    {
        if (status == null)
        {
            SetStatus("Running CFD simulation...");
            SetProgressPopupPreparing();
            return;
        }

        string message = string.IsNullOrWhiteSpace(status.message) ? "Running CFD simulation..." : status.message;
        if (!string.IsNullOrWhiteSpace(status.stage))
            message = status.stage;

        if (status.iteration > 0 && status.residual > 0f)
            message += " | iter " + status.iteration + " | residual " + status.residual.ToString("0.###E+0");

        SetStatus(message);
        UpdateProgressPopup(status);
    }

    private void ShowSolverProgressPopup()
    {
        EnsureSolverProgressPopup();
        if (solverProgressPopupRoot != null)
            solverProgressPopupRoot.SetActive(true);
    }

    private void HideSolverProgressPopup()
    {
        if (solverProgressPopupRoot != null)
            solverProgressPopupRoot.SetActive(false);
    }

    private void SetProgressPopupPreparing()
    {
        if (solverProgressPopupRoot == null)
            return;

        SetText(solverProgressStageText, "Preparing CFD mesh...");
        SetText(solverProgressMeshText, "Mesh       --");
        SetText(solverProgressIterationText, "Iteration  --");
        SetText(solverProgressResidualText, "Residual   --");
        SetText(solverProgressTargetText, "Target     --");
        SetText(solverProgressElapsedText, "Elapsed    00:00:00");
        SetText(solverProgressMessageText, "Starting solver job...");
    }

    private void UpdateProgressPopup(SolverJobStatusResponse status)
    {
        EnsureSolverProgressPopup();
        if (solverProgressPopupRoot == null || status == null)
            return;

        SetText(solverProgressStageText, FormatStageLabel(status));
        SetText(solverProgressMeshText, "Mesh       " + FormatMesh(status.mesh));
        SetText(solverProgressIterationText, "Iteration  " + FormatInteger(status.iteration));
        SetText(solverProgressResidualText, "Residual   " + FormatScientific(status.residual));
        SetText(solverProgressTargetText, "Target     " + FormatScientific(status.targetResidual));
        SetText(solverProgressElapsedText, "Elapsed    " + FormatElapsed(status.runtimeSeconds));
        SetText(solverProgressMessageText, string.IsNullOrWhiteSpace(status.message) ? "Running CFD simulation..." : status.message);
    }

    private string FormatStageLabel(SolverJobStatusResponse status)
    {
        if (status == null || string.IsNullOrWhiteSpace(status.stage))
            return "Preparing CFD mesh...";

        string name = PrettyStageName(status.stage);
        if (status.stageIndex >= 0)
        {
            int current = status.stageIndex + 1;
            if (status.stageCount > 0)
                return "Stage " + current + " of " + status.stageCount + " · " + name;
            return "Stage " + current + " · " + name;
        }

        return name;
    }

    private string PrettyStageName(string stage)
    {
        if (string.IsNullOrWhiteSpace(stage))
            return "Running CFD Simulation";
        if (stage.Contains("stage0"))
            return "Coarse Mesh";
        if (stage.Contains("stage1"))
            return "Coarse Mesh Restart";
        if (stage.Contains("final"))
            return "Final Plume Mesh";
        if (stage.Contains("refined"))
            return "Refined Mesh";
        if (stage.Equals("planning", StringComparison.OrdinalIgnoreCase))
            return "Preparing CFD Mesh";
        if (stage.Equals("complete", StringComparison.OrdinalIgnoreCase))
            return "Complete";
        return stage.Replace("-", " ");
    }

    private string FormatMesh(SolverJobMesh mesh)
    {
        if (mesh == null)
            return "--";
        if (mesh.npl > 0)
            return mesh.nx + " × " + mesh.ny + " × " + mesh.npl;
        if (mesh.nxTotal > 0)
            return mesh.nxTotal + " × " + mesh.ny;
        return mesh.nx + " × " + mesh.ny;
    }

    private string FormatInteger(int value)
    {
        return value <= 0 ? "--" : value.ToString("N0");
    }

    private string FormatScientific(float value)
    {
        return value <= 0f || float.IsNaN(value) || float.IsInfinity(value) ? "--" : value.ToString("0.000E+0");
    }

    private string FormatElapsed(float seconds)
    {
        if (seconds < 0f || float.IsNaN(seconds) || float.IsInfinity(seconds))
            seconds = 0f;
        TimeSpan span = TimeSpan.FromSeconds(seconds);
        return span.TotalHours >= 1.0
            ? span.ToString(@"hh\:mm\:ss")
            : span.ToString(@"mm\:ss");
    }

    private void SetText(TMP_Text target, string value)
    {
        if (target != null)
            target.text = value;
    }

    private void EnsureSolverProgressPopup()
    {
        if (solverProgressPopupRoot != null)
            return;

        Canvas canvas = statusText == null ? FindObjectOfType<Canvas>() : statusText.GetComponentInParent<Canvas>();
        if (canvas == null)
        {
            Debug.LogWarning("[Solver] Cannot create progress popup because no Canvas was found.");
            return;
        }

        solverProgressPopupRoot = new GameObject("SolverProgressPopup", typeof(RectTransform), typeof(CanvasGroup), typeof(Image));
        solverProgressPopupRoot.transform.SetParent(canvas.transform, false);
        RectTransform rootRect = solverProgressPopupRoot.GetComponent<RectTransform>();
        rootRect.anchorMin = Vector2.zero;
        rootRect.anchorMax = Vector2.one;
        rootRect.offsetMin = Vector2.zero;
        rootRect.offsetMax = Vector2.zero;
        Image backdrop = solverProgressPopupRoot.GetComponent<Image>();
        backdrop.color = new Color(0f, 0.025f, 0.035f, 0.78f);

        GameObject panel = new GameObject("SolverProgressPanel", typeof(RectTransform), typeof(Image), typeof(VerticalLayoutGroup));
        panel.transform.SetParent(solverProgressPopupRoot.transform, false);
        RectTransform panelRect = panel.GetComponent<RectTransform>();
        panelRect.anchorMin = new Vector2(0.5f, 0.5f);
        panelRect.anchorMax = new Vector2(0.5f, 0.5f);
        panelRect.pivot = new Vector2(0.5f, 0.5f);
        panelRect.sizeDelta = new Vector2(520f, 420f);
        panelRect.anchoredPosition = Vector2.zero;
        Image panelImage = panel.GetComponent<Image>();
        panelImage.color = new Color(0.02f, 0.07f, 0.09f, 0.96f);
        VerticalLayoutGroup panelLayout = panel.GetComponent<VerticalLayoutGroup>();
        panelLayout.padding = new RectOffset(28, 28, 24, 24);
        panelLayout.spacing = 12f;
        panelLayout.childControlWidth = true;
        panelLayout.childControlHeight = false;
        panelLayout.childForceExpandWidth = true;
        panelLayout.childForceExpandHeight = false;

        TMP_Text title = CreatePopupText(panel.transform, "ProgressTitle", "RUNNING CFD SIMULATION", 22f, FontStyles.Bold);
        title.color = new Color(0.23f, 0.86f, 1f, 1f);
        solverProgressStageText = CreatePopupText(panel.transform, "ProgressStage", "Preparing CFD mesh...", 17f, FontStyles.Bold);

        solverProgressMeshText = CreatePopupText(panel.transform, "ProgressMesh", "Mesh       --", 15f, FontStyles.Normal);
        solverProgressIterationText = CreatePopupText(panel.transform, "ProgressIteration", "Iteration  --", 15f, FontStyles.Normal);
        solverProgressResidualText = CreatePopupText(panel.transform, "ProgressResidual", "Residual   --", 15f, FontStyles.Normal);
        solverProgressTargetText = CreatePopupText(panel.transform, "ProgressTarget", "Target     --", 15f, FontStyles.Normal);
        solverProgressElapsedText = CreatePopupText(panel.transform, "ProgressElapsed", "Elapsed    00:00", 15f, FontStyles.Normal);
        solverProgressMessageText = CreatePopupText(panel.transform, "ProgressMessage", "Starting solver job...", 14f, FontStyles.Italic);
        solverProgressMessageText.color = new Color(0.72f, 0.84f, 0.9f, 1f);

        GameObject activityRow = new GameObject("ProgressActivityRow", typeof(RectTransform), typeof(HorizontalLayoutGroup));
        activityRow.transform.SetParent(panel.transform, false);
        HorizontalLayoutGroup activityLayout = activityRow.GetComponent<HorizontalLayoutGroup>();
        activityLayout.spacing = 12f;
        activityLayout.childControlWidth = false;
        activityLayout.childControlHeight = false;
        activityLayout.childForceExpandWidth = false;
        activityLayout.childForceExpandHeight = false;
        LayoutElement activityRowLayout = activityRow.AddComponent<LayoutElement>();
        activityRowLayout.preferredHeight = 30f;

        GameObject spinner = new GameObject("IndeterminateActivity", typeof(RectTransform), typeof(Image));
        spinner.transform.SetParent(activityRow.transform, false);
        solverProgressSpinner = spinner.GetComponent<RectTransform>();
        solverProgressSpinner.sizeDelta = new Vector2(26f, 26f);
        Image spinnerImage = spinner.GetComponent<Image>();
        spinnerImage.color = new Color(0.15f, 0.82f, 1f, 0.9f);

        TMP_Text activityText = CreatePopupText(activityRow.transform, "ActivityText", "Solving continues in the backend process.", 13f, FontStyles.Normal);
        activityText.color = new Color(0.62f, 0.78f, 0.84f, 1f);

        solverProgressCancelButton = CreateCancelButton(panel.transform);
        solverProgressPopupRoot.SetActive(false);
    }

    private TMP_Text CreatePopupText(Transform parent, string name, string text, float fontSize, FontStyles style)
    {
        GameObject textObject = new GameObject(name, typeof(RectTransform), typeof(TextMeshProUGUI), typeof(LayoutElement));
        textObject.transform.SetParent(parent, false);
        TMP_Text label = textObject.GetComponent<TMP_Text>();
        label.text = text;
        label.fontSize = fontSize;
        label.fontStyle = style;
        label.color = new Color(0.86f, 0.94f, 0.98f, 1f);
        label.enableWordWrapping = true;
        LayoutElement layout = textObject.GetComponent<LayoutElement>();
        layout.preferredHeight = fontSize + 8f;
        return label;
    }

    private Button CreateCancelButton(Transform parent)
    {
        GameObject buttonObject = new GameObject("CancelSimulationButton", typeof(RectTransform), typeof(Image), typeof(Button), typeof(LayoutElement));
        buttonObject.transform.SetParent(parent, false);
        Image image = buttonObject.GetComponent<Image>();
        image.color = new Color(0.42f, 0.08f, 0.08f, 0.96f);
        Button button = buttonObject.GetComponent<Button>();
        ColorBlock colors = button.colors;
        colors.normalColor = new Color(0.42f, 0.08f, 0.08f, 0.96f);
        colors.highlightedColor = new Color(0.62f, 0.12f, 0.12f, 1f);
        colors.pressedColor = new Color(0.27f, 0.04f, 0.04f, 1f);
        colors.selectedColor = colors.highlightedColor;
        button.colors = colors;
        button.onClick.AddListener(RequestCancelActiveJob);
        LayoutElement layout = buttonObject.GetComponent<LayoutElement>();
        layout.preferredHeight = 48f;

        TMP_Text label = CreatePopupText(buttonObject.transform, "CancelLabel", "CANCEL SIMULATION", 15f, FontStyles.Bold);
        RectTransform labelRect = label.GetComponent<RectTransform>();
        labelRect.anchorMin = Vector2.zero;
        labelRect.anchorMax = Vector2.one;
        labelRect.offsetMin = Vector2.zero;
        labelRect.offsetMax = Vector2.zero;
        label.alignment = TextAlignmentOptions.Center;
        label.color = Color.white;
        return button;
    }

    private void RequestCancelActiveJob()
    {
        if (cancelRequested)
            return;

        if (string.IsNullOrWhiteSpace(activeJobId))
        {
            cancelRequested = true;
            HideSolverProgressPopup();
            SetStatus("Simulation cancelled");
            isRequestRunning = false;
            return;
        }

        StartCoroutine(CancelActiveJobCoroutine(activeJobId));
    }

    private IEnumerator CancelActiveJobCoroutine(string jobId)
    {
        cancelRequested = true;
        if (solverProgressCancelButton != null)
            solverProgressCancelButton.interactable = false;
        SetStatus("Cancelling simulation...");
        SetText(solverProgressMessageText, "Cancelling CFD worker...");

        using (UnityWebRequest webRequest = new UnityWebRequest(GetJobCancelUrl(jobId), "POST"))
        {
            webRequest.downloadHandler = new DownloadHandlerBuffer();
            webRequest.timeout = Mathf.Max(5, jobStatusTimeoutSeconds);
            yield return webRequest.SendWebRequest();

            if (HasRequestFailed(webRequest))
            {
                Debug.LogWarning("[Solver] Cancellation request failed: " + webRequest.error);
                SetStatus("Cancel request failed");
                if (solverProgressCancelButton != null)
                    solverProgressCancelButton.interactable = true;
                cancelRequested = false;
                yield break;
            }
        }

        activeJobId = null;
        isRequestRunning = false;
        HideSolverProgressPopup();
        SetStatus("Simulation cancelled");
    }

    private void TryCancelActiveJobBlocking(string reason)
    {
        if (shutdownCancelSent || string.IsNullOrWhiteSpace(activeJobId) || !isRequestRunning)
            return;

        shutdownCancelSent = true;
        string cancelUrl = GetJobCancelUrl(activeJobId);
        try
        {
            HttpWebRequest request = (HttpWebRequest)WebRequest.Create(cancelUrl);
            request.Method = "POST";
            request.Timeout = 1500;
            request.ReadWriteTimeout = 1500;
            using (request.GetResponse())
            {
            }
            Debug.Log("[Solver] Sent backend cancellation during " + reason + " for job " + activeJobId + ".");
        }
        catch (Exception exception)
        {
            Debug.LogWarning("[Solver] Could not cancel backend job during " + reason + ": " + exception.Message);
        }
    }

    private string ExtractErrorDetail(string json)
    {
        if (string.IsNullOrWhiteSpace(json))
            return string.Empty;

        try
        {
            SolverErrorResponse errorResponse = JsonUtility.FromJson<SolverErrorResponse>(json);
            return errorResponse == null ? string.Empty : errorResponse.detail;
        }
        catch (Exception)
        {
            return string.Empty;
        }
    }

    private void LogSuccessSummary(SolverResponse response)
    {
        int pointCount = response.points == null ? 0 : response.points.Length;
        int iterations = response.metadata == null ? 0 : response.metadata.iterations;

        Debug.Log("Simulation successful.");
        Debug.Log("Runtime iterations: " + iterations);
        Debug.Log("Number of CFD points: " + pointCount);

        if (response.summary != null)
        {
            Debug.Log("Mach range: " + response.summary.minMach.ToString("0.###") +
                " to " + response.summary.maxMach.ToString("0.###"));
            Debug.Log("Pressure range: " + response.summary.minPressure.ToString("0.###") +
                " to " + response.summary.maxPressure.ToString("0.###"));
            Debug.Log("Temperature range: " + response.summary.minTemperature.ToString("0.###") +
                " to " + response.summary.maxTemperature.ToString("0.###"));
        }

        Debug.Log("Solver completed.");
        Debug.Log("Received " + pointCount + " CFD points.");
    }

    private void SetStatus(string message)
    {
        if (statusText != null)
            statusText.text = message;
    }

    private SolverRequest BuildRequest(NozzleGeometryData geometry, FlowInitializationData inletConditions)
    {
        return new SolverRequest
        {
            outletDiameter = geometry.outletDiameter,
            diffuserLength = geometry.diffuserLength,
            diffuserProfile = GetProfileDisplayName(geometry.diffuserProfile),
            inletTemperatureK = inletConditions.inletTemperature,
            inletPressureBar = inletConditions.inletPressureBar
        };
    }

    private bool ValidateRequest(SolverRequest request)
    {
        if (request == null)
        {
            Debug.LogError("Solver request is invalid: request object was not created.");
            return false;
        }

        bool isValid = true;
        isValid &= ValidateRange(nameof(request.outletDiameter), request.outletDiameter, OutletDiameterMin, OutletDiameterMax);
        isValid &= ValidateRange(nameof(request.diffuserLength), request.diffuserLength, DiffuserLengthMin, DiffuserLengthMax);
        isValid &= ValidateProfile(request.diffuserProfile);
        isValid &= ValidateRange(nameof(request.inletTemperatureK), request.inletTemperatureK, InletTemperatureMinK, InletTemperatureMaxK);
        isValid &= ValidateRange(nameof(request.inletPressureBar), request.inletPressureBar, InletPressureMinBar, InletPressureMaxBar);

        if (!isValid)
            Debug.LogError("Solver request is invalid. Check combined geometry and inlet-condition values.");

        return isValid;
    }

    private bool ValidateRange(string fieldName, float value, float min, float max)
    {
        if (value >= min && value <= max)
            return true;

        Debug.LogError($"Solver request invalid {fieldName}: {value} is outside range {min} to {max}.");
        return false;
    }

    private bool ValidateProfile(string diffuserProfile)
    {
        if (diffuserProfile == "Ellipse" || diffuserProfile == "Superelliptical" || diffuserProfile == "Cosine" || diffuserProfile == "Conical")
            return true;

        Debug.LogError("Solver request invalid diffuserProfile: " + diffuserProfile);
        return false;
    }

    private string GetProfileDisplayName(DiffuserProfileType diffuserProfile)
    {
        switch (diffuserProfile)
        {
            case DiffuserProfileType.Ellipse:
                return "Ellipse";
            case DiffuserProfileType.Superelliptical:
                return "Superelliptical";
            case DiffuserProfileType.Cosine:
                return "Cosine";
            case DiffuserProfileType.Conical:
                return "Conical";
            default:
                return "Ellipse";
        }
    }
}

[Serializable]
public class SolverJobStartResponse
{
    public bool success;
    public string jobId;
    public string status;
    public string state;
    public string message;
    public SolverJobStatusResponse activeJob;
}

[Serializable]
public class SolverJobStatusResponse
{
    public bool success;
    public string jobId;
    public string state;
    public string stage;
    public int stageIndex;
    public int stagePass;
    public SolverJobMesh mesh;
    public int iteration;
    public float residual;
    public float rawResidual;
    public float targetResidual;
    public bool converged;
    public float runtimeSeconds;
    public int stageCount;
    public string message;
}

[Serializable]
public class SolverJobMesh
{
    public int nx;
    public int ny;
    public int npl;
    public int nxTotal;
}
