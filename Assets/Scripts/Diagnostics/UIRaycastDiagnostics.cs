using System.Collections.Generic;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.UI;

public class UIRaycastDiagnostics : MonoBehaviour
{
    private readonly List<RaycastResult> raycastResults = new List<RaycastResult>();

    private void Update()
    {
        Mouse mouse = Mouse.current;
        if (mouse == null || !mouse.leftButton.wasPressedThisFrame)
            return;

        Vector2 mousePosition = mouse.position.ReadValue();
        LogEventSystemState();
        LogRaycastHits(mousePosition);
        LogGeometrySliderState();
        LogFullScreenGraphicCandidates();
    }

    private void LogRaycastHits(Vector2 mousePosition)
    {
        EventSystem eventSystem = EventSystem.current;
        if (eventSystem == null)
        {
            Debug.LogWarning("[UI Raycast] EventSystem.current is null.");
            return;
        }

        PointerEventData pointerEventData = new PointerEventData(eventSystem)
        {
            position = mousePosition
        };

        raycastResults.Clear();
        eventSystem.RaycastAll(pointerEventData, raycastResults);

        if (raycastResults.Count == 0)
        {
            Debug.Log("[UI Raycast] No UI hits at mouse position " + mousePosition + ".");
            return;
        }

        for (int i = 0; i < raycastResults.Count; i++)
        {
            GameObject hitObject = raycastResults[i].gameObject;
            Debug.Log("[UI Raycast] " + i + ": " + hitObject.name + " | " +
                GetHierarchyPath(hitObject.transform) + " | " + GetRaycastComponentType(hitObject));
        }
    }

    private void LogEventSystemState()
    {
        EventSystem eventSystem = EventSystem.current;
        if (eventSystem == null)
        {
            Debug.LogWarning("[UI Diagnostics] EventSystem.current: null");
            return;
        }

        BaseInputModule inputModule = eventSystem.currentInputModule;
        Debug.Log("[UI Diagnostics] EventSystem.current name: " + eventSystem.name);
        Debug.Log("[UI Diagnostics] EventSystem.current.enabled: " + eventSystem.enabled);
        Debug.Log("[UI Diagnostics] Current input module type: " +
            (inputModule == null ? "null" : inputModule.GetType().Name));

        GraphicRaycaster[] raycasters = Resources.FindObjectsOfTypeAll<GraphicRaycaster>();
        for (int i = 0; i < raycasters.Length; i++)
        {
            GraphicRaycaster raycaster = raycasters[i];
            if (raycaster == null || !raycaster.gameObject.scene.IsValid() || !raycaster.gameObject.activeInHierarchy)
                continue;

            Debug.Log("[UI Diagnostics] Active GraphicRaycaster: " +
                GetHierarchyPath(raycaster.transform) + " | enabled=" + raycaster.enabled);
        }

        Canvas[] canvases = Resources.FindObjectsOfTypeAll<Canvas>();
        for (int i = 0; i < canvases.Length; i++)
        {
            Canvas canvas = canvases[i];
            if (canvas == null || !canvas.gameObject.scene.IsValid() || !canvas.gameObject.activeInHierarchy)
                continue;

            Debug.Log("[UI Diagnostics] Active Canvas: " + GetHierarchyPath(canvas.transform) +
                " | sortingOrder=" + canvas.sortingOrder +
                " | renderMode=" + canvas.renderMode);
        }
    }

    private void LogGeometrySliderState()
    {
        List<Slider> geometrySliders = FindGeometrySliders();
        if (geometrySliders.Count == 0)
        {
            Debug.LogWarning("[UI Diagnostics] No active GeometryPage sliders found.");
            return;
        }

        for (int i = 0; i < geometrySliders.Count; i++)
        {
            Slider slider = geometrySliders[i];
            Debug.Log("[UI Diagnostics] Geometry Slider: " + slider.name + " | " +
                GetHierarchyPath(slider.transform) +
                " | interactable=" + slider.interactable +
                " | activeInHierarchy=" + slider.gameObject.activeInHierarchy);

            LogParentCanvasGroups(slider.transform);
            LogSliderGraphics(slider);
        }
    }

    private void LogParentCanvasGroups(Transform child)
    {
        Transform current = child;
        bool foundCanvasGroup = false;

        while (current != null)
        {
            CanvasGroup[] canvasGroups = current.GetComponents<CanvasGroup>();
            for (int i = 0; i < canvasGroups.Length; i++)
            {
                CanvasGroup canvasGroup = canvasGroups[i];
                foundCanvasGroup = true;
                Debug.Log("[UI Diagnostics] Parent CanvasGroup: " + GetHierarchyPath(current) +
                    " | alpha=" + canvasGroup.alpha.ToString("0.###") +
                    " | interactable=" + canvasGroup.interactable +
                    " | blocksRaycasts=" + canvasGroup.blocksRaycasts);
            }

            current = current.parent;
        }

        if (!foundCanvasGroup)
            Debug.Log("[UI Diagnostics] Parent CanvasGroup: none on slider parent chain.");
    }

    private void LogSliderGraphics(Slider slider)
    {
        Graphic[] graphics = slider.GetComponentsInChildren<Graphic>(true);
        for (int i = 0; i < graphics.Length; i++)
        {
            Graphic graphic = graphics[i];
            Debug.Log("[UI Diagnostics] Slider Graphic: " + GetHierarchyPath(graphic.transform) +
                " | type=" + graphic.GetType().Name +
                " | raycastTarget=" + graphic.raycastTarget +
                " | activeInHierarchy=" + graphic.gameObject.activeInHierarchy);
        }
    }

    private void LogFullScreenGraphicCandidates()
    {
        Graphic[] graphics = Resources.FindObjectsOfTypeAll<Graphic>();
        for (int i = 0; i < graphics.Length; i++)
        {
            Graphic graphic = graphics[i];
            if (graphic == null ||
                !graphic.gameObject.scene.IsValid() ||
                !graphic.gameObject.activeInHierarchy ||
                !graphic.raycastTarget)
            {
                continue;
            }

            RectTransform rectTransform = graphic.transform as RectTransform;
            if (rectTransform == null || !IsFullScreenCandidate(rectTransform))
                continue;

            Debug.Log("[UI Blocker Candidate] " + GetHierarchyPath(graphic.transform) +
                ", RectTransform bounds=" + GetScreenBounds(rectTransform) +
                ", " + graphic.GetType().Name);
        }
    }

    private List<Slider> FindGeometrySliders()
    {
        List<Slider> sliders = new List<Slider>();
        Slider[] allSliders = Resources.FindObjectsOfTypeAll<Slider>();

        for (int i = 0; i < allSliders.Length; i++)
        {
            Slider slider = allSliders[i];
            if (slider == null || !slider.gameObject.scene.IsValid() || !slider.gameObject.activeInHierarchy)
                continue;

            string path = GetHierarchyPath(slider.transform);
            if (path.Contains("GeometryPage"))
                sliders.Add(slider);
        }

        return sliders;
    }

    private bool IsFullScreenCandidate(RectTransform rectTransform)
    {
        Rect bounds = GetScreenRect(rectTransform);
        float widthThreshold = Screen.width * 0.75f;
        float heightThreshold = Screen.height * 0.75f;

        return bounds.width >= widthThreshold && bounds.height >= heightThreshold;
    }

    private string GetScreenBounds(RectTransform rectTransform)
    {
        Rect rect = GetScreenRect(rectTransform);
        return "x=[" + rect.xMin.ToString("0.#") + "," + rect.xMax.ToString("0.#") +
            "], y=[" + rect.yMin.ToString("0.#") + "," + rect.yMax.ToString("0.#") +
            "], size=[" + rect.width.ToString("0.#") + "," + rect.height.ToString("0.#") + "]";
    }

    private Rect GetScreenRect(RectTransform rectTransform)
    {
        Vector3[] corners = new Vector3[4];
        rectTransform.GetWorldCorners(corners);

        Canvas canvas = rectTransform.GetComponentInParent<Canvas>();
        Camera camera = canvas != null && canvas.renderMode != RenderMode.ScreenSpaceOverlay
            ? canvas.worldCamera
            : null;

        Vector2 min = RectTransformUtility.WorldToScreenPoint(camera, corners[0]);
        Vector2 max = min;

        for (int i = 1; i < corners.Length; i++)
        {
            Vector2 point = RectTransformUtility.WorldToScreenPoint(camera, corners[i]);
            min = Vector2.Min(min, point);
            max = Vector2.Max(max, point);
        }

        return Rect.MinMaxRect(min.x, min.y, max.x, max.y);
    }

    private string GetRaycastComponentType(GameObject hitObject)
    {
        Graphic graphic = hitObject.GetComponent<Graphic>();
        if (graphic != null)
            return graphic.GetType().Name;

        Selectable selectable = hitObject.GetComponent<Selectable>();
        if (selectable != null)
            return selectable.GetType().Name;

        CanvasGroup canvasGroup = hitObject.GetComponent<CanvasGroup>();
        if (canvasGroup != null)
            return canvasGroup.GetType().Name;

        return "GameObject";
    }

    private string GetHierarchyPath(Transform transformToDescribe)
    {
        if (transformToDescribe == null)
            return "(null)";

        string path = transformToDescribe.name;
        Transform current = transformToDescribe.parent;

        while (current != null)
        {
            path = current.name + "/" + path;
            current = current.parent;
        }

        return path;
    }
}
