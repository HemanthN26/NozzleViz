using System.Collections.Generic;
using UnityEngine;

public static class VisualizationLayerUtility
{
    public const string ThreeDLayerName = "CEE3DVisualization";
    public const string FlowLayerName = "CEEFlowVisualization";

    public static int ThreeDLayer => LayerMask.NameToLayer(ThreeDLayerName);
    public static int FlowLayer => LayerMask.NameToLayer(FlowLayerName);

    public static int ThreeDMask => ThreeDLayer < 0 ? 0 : 1 << ThreeDLayer;
    public static int FlowMask => FlowLayer < 0 ? 0 : 1 << FlowLayer;

    private static readonly HashSet<int> loggedCameraCulling = new HashSet<int>();
    private static readonly HashSet<int> loggedDisabledCameras = new HashSet<int>();

    public static bool IsVisualizationRelated(GameObject target)
    {
        if (target == null)
            return false;

        string path = GetHierarchyPath(target.transform).ToLowerInvariant();
        return path.Contains("threed") ||
            path.Contains("three d") ||
            path.Contains("flow") ||
            path.Contains("modelview") ||
            path.Contains("dashboard") ||
            path.Contains("renderrroot") ||
            path.Contains("renderroot") ||
            path.Contains("visualization") ||
            path.Contains("cfdpoint") ||
            path.Contains("pointvisualizer") ||
            path.Contains("particle");
    }

    public static bool IsInLoadedScene(GameObject target)
    {
        return target != null && target.scene.IsValid() && target.scene.isLoaded;
    }

    public static void ApplyLayerRecursively(GameObject root, int layer)
    {
        if (root == null || layer < 0)
            return;

        root.layer = layer;
        Transform rootTransform = root.transform;
        for (int i = 0; i < rootTransform.childCount; i++)
            ApplyLayerRecursively(rootTransform.GetChild(i).gameObject, layer);
    }

    public static void ExcludeVisualizationLayersFromMainCameras()
    {
        int exclusionMask = 0;
        if (ThreeDLayer >= 0)
            exclusionMask |= 1 << ThreeDLayer;
        if (FlowLayer >= 0)
            exclusionMask |= 1 << FlowLayer;

        if (exclusionMask == 0)
        {
            Debug.LogWarning("[Dashboard] Visualization layers are missing. Main camera culling safety was not applied.");
            return;
        }

        Camera[] cameras = Resources.FindObjectsOfTypeAll<Camera>();
        for (int i = 0; i < cameras.Length; i++)
        {
            Camera camera = cameras[i];
            if (camera == null || camera.targetTexture != null || IsVisualizationRelated(camera.gameObject))
                continue;

            int beforeMask = camera.cullingMask;
            camera.cullingMask &= ~exclusionMask;
            int instanceId = camera.GetInstanceID();
            if (beforeMask != camera.cullingMask || !loggedCameraCulling.Contains(instanceId))
            {
                loggedCameraCulling.Add(instanceId);
                Debug.Log("[Visualization Safety] Camera " + camera.name +
                    " excludes 3D=" + ((camera.cullingMask & ThreeDMask) == 0) +
                    ", Flow=" + ((camera.cullingMask & FlowMask) == 0));
            }
        }
    }

    public static void DisableVisualizationCamerasAtStartup()
    {
        Camera[] cameras = Resources.FindObjectsOfTypeAll<Camera>();
        for (int i = 0; i < cameras.Length; i++)
        {
            Camera camera = cameras[i];
            if (camera == null || !IsInLoadedScene(camera.gameObject))
                continue;

            bool visualizationRelated = IsVisualizationRelated(camera.gameObject);
            bool directDisplayNonApplicationCamera = camera.enabled && camera.targetTexture == null && !IsApplicationCamera(camera);
            if (!visualizationRelated && !directDisplayNonApplicationCamera)
                continue;

            if (camera.targetTexture == null || camera.enabled)
            {
                camera.enabled = false;
                int instanceId = camera.GetInstanceID();
                if (!loggedDisabledCameras.Contains(instanceId))
                {
                    loggedDisabledCameras.Add(instanceId);
                    Debug.Log("[Visualization Safety] Disabled camera " + camera.name +
                        (camera.targetTexture == null ? " because targetTexture is null." : " during onboarding startup."));
                }
            }
        }
    }

    public static bool IsApplicationCamera(Camera camera)
    {
        if (camera == null)
            return false;

        return camera.CompareTag("MainCamera") || camera.name == "Main Camera";
    }

    public static void StopVisualizationParticlesAtStartup()
    {
        ParticleSystem[] particles = Resources.FindObjectsOfTypeAll<ParticleSystem>();
        for (int i = 0; i < particles.Length; i++)
        {
            ParticleSystem particle = particles[i];
            if (particle == null || !IsInLoadedScene(particle.gameObject) || !IsVisualizationRelated(particle.gameObject))
                continue;

            ParticleSystem.MainModule main = particle.main;
            main.playOnAwake = false;
            particle.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);

            ParticleSystemRenderer renderer = particle.GetComponent<ParticleSystemRenderer>();
            if (renderer != null)
                renderer.enabled = false;
        }
    }

    public static void DisableSuspiciousDefaultLayerRenderersAtStartup()
    {
        DisableSuspiciousRenderers(Resources.FindObjectsOfTypeAll<SpriteRenderer>());
        DisableSuspiciousRenderers(Resources.FindObjectsOfTypeAll<MeshRenderer>());
        DisableSuspiciousRenderers(Resources.FindObjectsOfTypeAll<LineRenderer>());
        DisableSuspiciousRenderers(Resources.FindObjectsOfTypeAll<TrailRenderer>());
        DisableSuspiciousRenderers(Resources.FindObjectsOfTypeAll<ParticleSystemRenderer>());
    }

    public static string GetHierarchyPath(Transform transform)
    {
        if (transform == null)
            return string.Empty;

        string path = transform.name;
        Transform current = transform.parent;
        while (current != null)
        {
            path = current.name + "/" + path;
            current = current.parent;
        }

        return path;
    }

    private static void DisableSuspiciousRenderers<T>(T[] renderers) where T : Renderer
    {
        for (int i = 0; i < renderers.Length; i++)
        {
            T renderer = renderers[i];
            if (renderer == null ||
                !renderer.enabled ||
                !IsInLoadedScene(renderer.gameObject) ||
                !renderer.gameObject.activeInHierarchy ||
                renderer.gameObject.layer != 0 ||
                !IsVisualizationRelated(renderer.gameObject))
            {
                continue;
            }

            LogRenderer("[Visualization Safety] Disabled startup renderer", renderer);
            renderer.enabled = false;
        }
    }

    public static void LogRenderer(string prefix, Renderer renderer)
    {
        if (renderer == null)
            return;

        Material material = renderer.sharedMaterial;
        Shader shader = material == null ? null : material.shader;
        Debug.Log(prefix + ": " +
            "Name=" + renderer.name +
            " | Path=" + GetHierarchyPath(renderer.transform) +
            " | Type=" + renderer.GetType().Name +
            " | Layer=" + LayerMask.LayerToName(renderer.gameObject.layer) +
            " | Enabled=" + renderer.enabled +
            " | Active=" + renderer.gameObject.activeInHierarchy +
            " | Material=" + (material == null ? "null" : material.name) +
            " | Shader=" + (shader == null ? "null" : shader.name) +
            " | ShaderSupported=" + (shader != null && shader.isSupported) +
            " | Scene=" + renderer.gameObject.scene.name);
    }
}
