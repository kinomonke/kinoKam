using kinoKam.Behaviours;
using UnityEngine;
using UnityEngine.Rendering;

namespace kinoKam.Tools;

class KamUIHider : MonoBehaviour
{
    private static readonly System.Collections.Generic.HashSet<KameraController.KamMode> hiddenModes =
    [
        KameraController.KamMode.None,
        KameraController.KamMode.Lock,
        KameraController.KamMode.TrackP,
        KameraController.KamMode.FollowP
    ];

    private Camera kam, shKam;
    private Renderer[] uiRenderers;

    public void Init(GameObject kamUI, Camera kamCam, Camera shoulderCam)
    {
        kam = kamCam;
        shKam = shoulderCam;
        uiRenderers = kamUI.GetComponentsInChildren<Renderer>(true);
    }

    private void OnEnable()
    {
        RenderPipelineManager.beginCameraRendering += OnBeginRender;
        RenderPipelineManager.endCameraRendering += OnEndRender;
    }

    private void OnDisable()
    {
        RenderPipelineManager.beginCameraRendering -= OnBeginRender;
        RenderPipelineManager.endCameraRendering -= OnEndRender;
    }

    private void OnBeginRender(ScriptableRenderContext ctx, Camera cam)
    {
        if (!IsTarget(cam)) return;
        foreach (var r in uiRenderers) r.enabled = false;
    }

    private void OnEndRender(ScriptableRenderContext ctx, Camera cam)
    {
        if (!IsTarget(cam)) return;
        foreach (var r in uiRenderers) r.enabled = true;
    }

    private bool IsTarget(Camera cam)
    {
        if (cam != kam && cam != shKam) return false;
        return hiddenModes.Contains(KameraController.Instance.CurrentMode);
    }
}
