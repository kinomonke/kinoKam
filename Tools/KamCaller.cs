using kinoKam.Behaviours;
using kinoKam.Tools;
using UnityEngine;

namespace kinoKam.Models;

class KamCaller : MonoBehaviour
{
    private Camera mainCam;
    private ControllerInputPoller input;

    private const float SpawnDistance = 0.75f, PressWindow = 0.5f;

    private bool wasDown, isDown;
    private float firstClickTime;
    private int pressCount;

    private void Start()
    {
        mainCam = GorillaLocomotion.GTPlayer.Instance.mainCamera;
        input = ControllerInputPoller.instance;
    }

    private void Update()
    {
        isDown = input.rightControllerSecondaryButton;

        if (GrabManager.Instance != null && GrabManager.Instance.InHand)
        {
            wasDown = isDown;
            pressCount = 0;
            return;
        }

        bool pressed = isDown && !wasDown;
        wasDown = isDown;

        if (!pressed)
        {
            if (pressCount == 1 && Time.time - firstClickTime > PressWindow)
                pressCount = 0;
            return;
        }

        if (pressCount == 0)
        {
            pressCount = 1;
            firstClickTime = Time.time;
            return;
        }

        if (Time.time - firstClickTime <= PressWindow)
        {
            pressCount = 0;
            TeleportInFront();
        }
        else
        {
            pressCount = 1;
            firstClickTime = Time.time;
        }
    }

    private void TeleportInFront()
    {
        Transform cam = mainCam.transform;
        float dist = SpawnDistance * GorillaLocomotion.GTPlayer.Instance.scale;
        Vector3 pos = cam.position + cam.forward * dist;
        Quaternion rot = Quaternion.LookRotation(cam.position - pos);

        transform.SetPositionAndRotation(pos, rot);
        KameraController.Instance.UpdateLockOffset();
    }
}
