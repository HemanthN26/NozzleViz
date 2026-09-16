using System.Collections;
using UnityEngine;
using UnityEngine.SceneManagement;

[DefaultExecutionOrder(-10000)]
public class VisualizationStartupSafety : MonoBehaviour
{
    private const int GuardFrameCount = 6;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    private static void InstallAfterSceneLoad()
    {
        RunStartupSafetyPass();

        GameObject guardObject = new GameObject("VisualizationStartupSafety");
        DontDestroyOnLoad(guardObject);
        guardObject.hideFlags = HideFlags.HideAndDontSave;
        guardObject.AddComponent<VisualizationStartupSafety>();
    }

    private void Awake()
    {
        RunStartupSafetyPass();
    }

    private IEnumerator Start()
    {
        for (int frame = 0; frame < GuardFrameCount; frame++)
        {
            RunStartupSafetyPass();
            yield return null;
        }

        LogStartupCameras();
        LogSuspiciousStartupRenderers();
        Destroy(gameObject);
    }

    private static void RunStartupSafetyPass()
    {
        VisualizationLayerUtility.ExcludeVisualizationLayersFromMainCameras();
        VisualizationLayerUtility.DisableVisualizationCamerasAtStartup();
        VisualizationLayerUtility.StopVisualizationParticlesAtStartup();
        VisualizationLayerUtility.DisableSuspiciousDefaultLayerRenderersAtStartup();
    }

    private static void LogStartupCameras()
    {
        Camera[] cameras = Resources.FindObjectsOfTypeAll<Camera>();
        for (int i = 0; i < cameras.Length; i++)
        {
            Camera camera = cameras[i];
            if (camera == null)
                continue;

            GameObject cameraObject = camera.gameObject;
            Scene scene = cameraObject.scene;
            Debug.Log(
                "[Startup Camera]\n" +
                "Name: " + camera.name + "\n" +
                "Path: " + VisualizationLayerUtility.GetHierarchyPath(camera.transform) + "\n" +
                "Scene: " + scene.name + "\n" +
                "SceneValidLoaded: " + (scene.IsValid() && scene.isLoaded) + "\n" +
                "ActiveSelf: " + cameraObject.activeSelf + "\n" +
                "ActiveInHierarchy: " + cameraObject.activeInHierarchy + "\n" +
                "Enabled: " + camera.enabled + "\n" +
                "Depth: " + camera.depth + "\n" +
                "TargetTexture: " + (camera.targetTexture == null ? "null" : camera.targetTexture.name) + "\n" +
                "CullingMask: " + camera.cullingMask + "\n" +
                "ClearFlags: " + camera.clearFlags + "\n" +
                "TargetDisplay: " + camera.targetDisplay + "\n" +
                "GameObject layer: " + LayerMask.LayerToName(cameraObject.layer) + "\n" +
                "HideFlags: " + cameraObject.hideFlags);
        }
    }

    private static void LogSuspiciousStartupRenderers()
    {
        LogSuspiciousRenderers(Resources.FindObjectsOfTypeAll<ParticleSystemRenderer>());
        LogSuspiciousRenderers(Resources.FindObjectsOfTypeAll<SpriteRenderer>());
        LogSuspiciousRenderers(Resources.FindObjectsOfTypeAll<MeshRenderer>());
        LogSuspiciousRenderers(Resources.FindObjectsOfTypeAll<LineRenderer>());
        LogSuspiciousRenderers(Resources.FindObjectsOfTypeAll<TrailRenderer>());
    }

    private static void LogSuspiciousRenderers<T>(T[] renderers) where T : Renderer
    {
        for (int i = 0; i < renderers.Length; i++)
        {
            T renderer = renderers[i];
            if (renderer == null ||
                !renderer.enabled ||
                !VisualizationLayerUtility.IsInLoadedScene(renderer.gameObject) ||
                !renderer.gameObject.activeInHierarchy ||
                renderer.gameObject.layer != 0 ||
                !VisualizationLayerUtility.IsVisualizationRelated(renderer.gameObject))
            {
                continue;
            }

            VisualizationLayerUtility.LogRenderer("[Startup Suspicious Renderer]", renderer);
        }
    }
}
