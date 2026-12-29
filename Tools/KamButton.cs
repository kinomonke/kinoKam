using System;
using UnityEngine;

namespace kinoKam.Models;

class KamButton : MonoBehaviour
{
    public Action onPress;
    public bool repeatable;

    private static float globalLastClick;

    private const float
        DebounceTime = 0.2f,
        HoldThreshold = 1f,
        RampDuration = 1.5f,
        StartInterval = 0.25f,
        MinInterval = 0.06f;

    private Collider heldCollider;
    private bool isLeftHeld;
    private float holdStartTime, nextRepeatTime;

    public void Start() => gameObject.SetLayer(UnityLayer.GorillaInteractable);

    public void OnTriggerEnter(Collider collider)
    {
        if (!enabled) return;
        if (!collider.TryGetComponent(out GorillaTriggerColliderHandIndicator handIndicator)) return;

        if (repeatable && heldCollider == null)
        {
            heldCollider = collider;
            isLeftHeld = handIndicator.isLeftHand;
            holdStartTime = Time.realtimeSinceStartup;
            nextRepeatTime = holdStartTime + HoldThreshold;
        }

        if (Time.realtimeSinceStartup < globalLastClick) return;

        globalLastClick = Time.realtimeSinceStartup + DebounceTime;
        Press(handIndicator.isLeftHand);
    }

    public void OnTriggerExit(Collider collider)
    {
        if (collider == heldCollider) heldCollider = null;
    }

    private void Update()
    {
        if (!repeatable || heldCollider == null || !enabled) return;

        float now = Time.realtimeSinceStartup;
        float heldFor = now - holdStartTime;

        if (heldFor < HoldThreshold || now < nextRepeatTime) return;

        Press(isLeftHeld);

        float rampT = Mathf.Clamp01((heldFor - HoldThreshold) / RampDuration);
        nextRepeatTime = now + Mathf.Lerp(StartInterval, MinInterval, rampT);
    }

    private void Press(bool isLeftHand)
    {
        GorillaTagger.Instance.offlineVRRig.PlayHandTapLocal(67, isLeftHand, 0.25f);
        GorillaTagger.Instance.StartVibration(
            isLeftHand,
            0.25f,
            GorillaTagger.Instance.tagHapticDuration);
        onPress?.Invoke();
    }
}
