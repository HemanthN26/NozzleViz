using System.Collections;
using System.Text;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

[DefaultExecutionOrder(-9500)]
public class FlowStartupForensics : MonoBehaviour
{
    private static readonly string[] WatchedNames =
    {
        "MainOverviewPage",
        "DashboardManager",
        "FlowViewRoot",
        "FlowSceneRoot",
        "FlowRenderCamera",
        "FlowParticles"
    };

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    private static void Install()
    {
        GameObject diagnostics = new GameObject("FlowStartupForensics");
        diagnostics.hideFlags = HideFlags.HideAndDontSave;
        diagnostics.AddComponent<FlowStartupForensics>();
    }

    private IEnumerator Start()
    {
        while (Time.frameCount < 1)
            yield return null;

        yield return new WaitForEndOfFrame();
        LogFrameOneReport();
        Destroy(gameObject);
    }

    private void LogFrameOneReport()
    {
        StringBuilder builder = new StringBuilder(32768);
        builder.AppendLine("[FLOW TRACE] FRAME-1 RUNTIME REPORT");
        builder.AppendLine("Frame: " + Time.frameCount);
        AppendLoadedScenes(builder);
        AppendActiveCameras(builder);
        AppendCanvases(builder);
        AppendWatchedObjects(builder);
        AppendActiveParticleSystems(builder);
        AppendDuplicateSummary(builder);
        AppendPersistentAndHiddenObjects(builder);
        Debug.Log(builder.ToString());
    }

    private void AppendLoadedScenes(StringBuilder builder)
    {
        builder.AppendLine("=== Loaded Scenes ===");
        for (int i = 0; i < SceneManager.sceneCount; i++)
        {
            Scene scene = SceneManager.GetSceneAt(i);
            builder.AppendLine("Scene: " + scene.name + " | buildIndex=" + scene.buildIndex + " | isLoaded=" + scene.isLoaded);
            GameObject[] roots = scene.GetRootGameObjects();
            for (int j = 0; j < roots.Length; j++)
                builder.AppendLine("  Root: " + roots[j].name + " | id=" + roots[j].GetInstanceID() + " | active=" + roots[j].activeSelf + "/" + roots[j].activeInHierarchy);
        }
    }

    private void AppendActiveCameras(StringBuilder builder)
    {
        builder.AppendLine("=== Active Cameras ===");
        Camera[] cameras = Resources.FindObjectsOfTypeAll<Camera>();
        for (int i = 0; i < cameras.Length; i++)
        {
            Camera camera = cameras[i];
            if (camera == null || !camera.gameObject.activeInHierarchy)
                continue;

            Scene scene = camera.gameObject.scene;
            builder.AppendLine(
                camera.name +
                " | id=" + camera.GetInstanceID() +
                " | path=" + GetHierarchyPath(camera.transform) +
                " | scene=" + scene.name +
                " | enabled=" + camera.enabled +
                " | active=" + camera.gameObject.activeInHierarchy +
                " | targetTexture=" + (camera.targetTexture == null ? "null" : camera.targetTexture.name) +
                " | targetDisplay=" + camera.targetDisplay +
                " | depth=" + camera.depth +
                " | clearFlags=" + camera.clearFlags);
        }
    }

    private void AppendCanvases(StringBuilder builder)
    {
        builder.AppendLine("=== Canvases ===");
        Canvas[] canvases = Resources.FindObjectsOfTypeAll<Canvas>();
        for (int i = 0; i < canvases.Length; i++)
        {
            Canvas canvas = canvases[i];
            if (canvas == null)
                continue;

            Scene scene = canvas.gameObject.scene;
            builder.AppendLine(
                canvas.name +
                " | id=" + canvas.GetInstanceID() +
                " | path=" + GetHierarchyPath(canvas.transform) +
                " | scene=" + scene.name +
                " | renderMode=" + canvas.renderMode +
                " | enabled=" + canvas.enabled +
                " | active=" + canvas.gameObject.activeInHierarchy +
                " | scale=" + canvas.transform.localScale +
                " | sortingOrder=" + canvas.sortingOrder +
                " | worldCamera=" + (canvas.worldCamera == null ? "null" : canvas.worldCamera.name) +
                " | rootCanvas=" + (canvas.rootCanvas == null ? "null" : GetHierarchyPath(canvas.rootCanvas.transform)));
        }
    }

    private void AppendWatchedObjects(StringBuilder builder)
    {
        builder.AppendLine("=== Watched Objects ===");
        GameObject[] objects = Resources.FindObjectsOfTypeAll<GameObject>();
        for (int nameIndex = 0; nameIndex < WatchedNames.Length; nameIndex++)
        {
            string watchedName = WatchedNames[nameIndex];
            for (int i = 0; i < objects.Length; i++)
            {
                GameObject candidate = objects[i];
                if (candidate == null || candidate.name != watchedName)
                    continue;

                Scene scene = candidate.scene;
                builder.AppendLine(
                    watchedName +
                    " | id=" + candidate.GetInstanceID() +
                    " | path=" + GetHierarchyPath(candidate.transform) +
                    " | scene=" + scene.name +
                    " | sceneLoaded=" + scene.isLoaded +
                    " | active=" + candidate.activeSelf + "/" + candidate.activeInHierarchy +
                    " | hideFlags=" + candidate.hideFlags +
                    " | parent=" + GetHierarchyPath(candidate.transform.parent));
            }
        }
    }

    private void AppendActiveParticleSystems(StringBuilder builder)
    {
        builder.AppendLine("=== Active ParticleSystems ===");
        ParticleSystem[] particles = Resources.FindObjectsOfTypeAll<ParticleSystem>();
        for (int i = 0; i < particles.Length; i++)
        {
            ParticleSystem particle = particles[i];
            if (particle == null || !particle.gameObject.activeInHierarchy)
                continue;

            ParticleSystemRenderer renderer = particle.GetComponent<ParticleSystemRenderer>();
            Material material = renderer == null ? null : renderer.sharedMaterial;
            Shader shader = material == null ? null : material.shader;
            Scene scene = particle.gameObject.scene;
            builder.AppendLine(
                GetHierarchyPath(particle.transform) +
                " | id=" + particle.GetInstanceID() +
                " | scene=" + scene.name +
                " | active=" + particle.gameObject.activeInHierarchy +
                " | isPlaying=" + particle.isPlaying +
                " | particleCount=" + particle.particleCount +
                " | rendererEnabled=" + (renderer != null && renderer.enabled) +
                " | material=" + (material == null ? "null" : material.name) +
                " | shader=" + (shader == null ? "null" : shader.name) +
                " | shaderSupported=" + (shader != null && shader.isSupported));
        }
    }

    private void AppendDuplicateSummary(StringBuilder builder)
    {
        builder.AppendLine("=== Duplicate Summary ===");
        builder.AppendLine("FlowView instances: " + Resources.FindObjectsOfTypeAll<FlowView>().Length);
        builder.AppendLine("DashboardManager instances: " + Resources.FindObjectsOfTypeAll<DashboardManager>().Length);
        builder.AppendLine("FlowSceneRoot objects: " + CountNamedObjects("FlowSceneRoot"));
        builder.AppendLine("FlowRenderCamera objects: " + CountNamedObjects("FlowRenderCamera"));
    }

    private void AppendPersistentAndHiddenObjects(StringBuilder builder)
    {
        builder.AppendLine("=== Persistent / Hidden Candidates ===");
        GameObject[] objects = Resources.FindObjectsOfTypeAll<GameObject>();
        for (int i = 0; i < objects.Length; i++)
        {
            GameObject candidate = objects[i];
            if (candidate == null)
                continue;

            Scene scene = candidate.scene;
            bool dontDestroyScene = scene.name == "DontDestroyOnLoad";
            bool hidden = candidate.hideFlags != HideFlags.None;
            if (!dontDestroyScene && !hidden)
                continue;

            builder.AppendLine(
                candidate.name +
                " | id=" + candidate.GetInstanceID() +
                " | path=" + GetHierarchyPath(candidate.transform) +
                " | scene=" + scene.name +
                " | active=" + candidate.activeSelf + "/" + candidate.activeInHierarchy +
                " | hideFlags=" + candidate.hideFlags);
        }
    }

    private int CountNamedObjects(string objectName)
    {
        int count = 0;
        GameObject[] objects = Resources.FindObjectsOfTypeAll<GameObject>();
        for (int i = 0; i < objects.Length; i++)
        {
            if (objects[i] != null && objects[i].name == objectName)
                count++;
        }

        return count;
    }

    private static string GetHierarchyPath(Transform target)
    {
        if (target == null)
            return "<none>";

        string path = target.name;
        Transform current = target.parent;
        while (current != null)
        {
            path = current.name + "/" + path;
            current = current.parent;
        }

        return path;
    }
}
