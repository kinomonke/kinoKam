using BepInEx;
using GorillaNetworking;
using kinoKam.Models;
using kinoKam.Tools;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using TMPro;
using UnityEngine;
using UnityEngine.Experimental.Rendering;
using UnityEngine.Rendering;

namespace kinoKam.Behaviours;

public class KameraController : MonoBehaviour
{
    public static KameraController Instance;
    public static GameObject kamUI;

    public enum KamMode { None, FirstP, ThirdP, FollowP, TrackP, Lock }
    public KamMode CurrentMode => currentMode;

    public class Prefs
    {
        public const string Clip = "kamClip",
            FOV = "kamFOV",
            Smooth = "kamSmooth";
    }

    private enum Page { Main, Config }

    private static readonly (int hour, string name)[] timeCycle =
    [
        (1, "Morning"),
        (3, "Noon"),
        (4, "Afternoon"),
        (7, "Evening"),
        (0, "Night")
    ];

    private static Camera kam, shKam;
    private TMP_Text clipText, smoothText, fovText, timeText, timerText;

    private readonly GorillaTagger gTagger = GorillaTagger.Instance;

    private KamMode currentMode = KamMode.None;
    private Transform ogParent, screenshotCover, mainPage, configPage, tPTarget;
    private Vector3 ogPos, kamOffset, lockOffset, posVelocity;
    private Quaternion ogRot, smoothedRot, lockRotOffset;

    private const float maxFollowDist = 3.8f, DefaultScale = 0.25f, posSmooth = 0.55f;

    private bool rollLocked, flipped, screenshotPending;
    private float lastScale = -1, smooth = 0.3f;

    private Renderer flipR, rollR, screenR;
    private readonly Dictionary<KamMode, Renderer> modeIndicators = [];
    private readonly Dictionary<Renderer, Color> originalColors = [];

    private static int currentIndex, screenshotId;

    public Transform SpectateTarget { get; set; }
    public Vector3 SpectateOffset = Vector3.zero;
    public static Camera Kam => kam;

    private string ScreenshotFolder => Path.Combine(Paths.GameRootPath, Constants.NAME, "Screenshots");

    public void Awake()
    {
        Instance ??= this;

        GameObject prefab = AssetLoader.LoadAsset<GameObject>("kinoKam");
        if (prefab == null) return;

        kamUI = Instantiate(prefab);
        kamUI.name = $"{Constants.NAME} | {Constants.VERS} - Camera";
        kamUI.transform.localScale = Vector3.one * DefaultScale;
        kamUI.transform.SetPositionAndRotation(
            new Vector3(-65.88f, 12.03f, -85.25f),
            Quaternion.Euler(0, 337, 0)
        );

        kamUI.AddComponent<GrabManager>().AddComponent<KamCaller>();

        Configure();
        SetupButtons();
    }
    private void Configure()
    {
        SetPage(Page.Main);

        kam = kamUI.GetComponentInChildren<Camera>();
        shKam = Resources.FindObjectsOfTypeAll<Camera>()
            .First(c => c.name == "Shoulder Camera");

        shKam.GetComponent<Unity.Cinemachine.CinemachineBrain>().enabled = false;
        shKam.transform.Find("CM vcam1").gameObject.SetActive(false);
        shKam.transform.SetParent(kam.transform);
        shKam.transform.SetLocalPositionAndRotation(Vector3.zero, Quaternion.identity);

        ogParent = kam.transform.parent;
        ogPos = kam.transform.localPosition;
        ogRot = kam.transform.localRotation;

        tPTarget = new GameObject("").transform;

        mainPage = kamUI.transform.Find("MainPage");
        configPage = kamUI.transform.Find("ConfigPage");
        screenshotCover = kamUI.transform.Find("MainPage/ScreenshottingCover");
        timerText = kamUI.transform.Find("MainPage/Text (ScreenshottingTimer)").GetComponent<TMP_Text>();

        flipR = mainPage.Find("Buttons/Button (Flip)")?.GetComponent<Renderer>();
        rollR = mainPage.Find("Buttons/Button (Roll Lock)")?.GetComponent<Renderer>();
        screenR = mainPage.Find("Buttons/Button (Screenshot)")?.GetComponent<Renderer>();

        Transform configText = configPage.Find("Text");
        clipText = configText.Find("Text (NearClipVal)")?.GetComponent<TMP_Text>();
        smoothText = configText.Find("Text (SmoothingVal)")?.GetComponent<TMP_Text>();
        fovText = configText.Find("Text (FOVVal)")?.GetComponent<TMP_Text>();
        timeText = configText.Find("Text (TimeVal)")?.GetComponent<TMP_Text>();

        kam.nearClipPlane = PlayerPrefs.GetFloat(Prefs.Clip, kam.nearClipPlane);
        kam.fieldOfView = PlayerPrefs.GetFloat(Prefs.FOV, kam.fieldOfView);
        smooth = PlayerPrefs.GetFloat(Prefs.Smooth, smooth);

        SyncCameraSettings();

        clipText?.text = kam.nearClipPlane.ToString("F2");
        smoothText.text = smooth.ToString("F2");
        fovText?.text = Mathf.RoundToInt(kam.fieldOfView).ToString();
        timeText?.text = "???";

        Directory.CreateDirectory(ScreenshotFolder);

        kam.gameObject.AddComponent<KamUIHider>().Init(kamUI, kam, shKam);
    }
    private void SetupButtons()
    {
        AddButton("MainPage/Buttons/Button (Settings)", () => SetPage(Page.Config));

        AddButton("MainPage/Buttons/Button (First Person)", () =>
        {
            SetMode(KamMode.FirstP);
            if (currentMode is KamMode.FirstP) AttachToPlayer(Vector3.zero);
            else ResetCamera();
        }, KamMode.FirstP);

        AddButton("MainPage/Buttons/Button (Third Person)", () =>
        {
            SetMode(KamMode.ThirdP);
            if (currentMode is KamMode.ThirdP) AttachToPlayer(new Vector3(0.25f, 0.2f, -1.5f));
            else ResetCamera();
        }, KamMode.ThirdP);

        AddButton("MainPage/Buttons/Button (Follow Player)", () => SetMode(KamMode.FollowP), KamMode.FollowP);
        AddButton("MainPage/Buttons/Button (Track Player)", () => SetMode(KamMode.TrackP), KamMode.TrackP);

        AddButton("MainPage/Buttons/Button (Roll Lock)", () =>
        {
            rollLocked = !rollLocked;
            SetColor(rollR, rollLocked);
        });

        AddButton("MainPage/Buttons/Button (Lock)", () =>
        {
            SetMode(KamMode.Lock);
            if (currentMode != KamMode.Lock)
            {
                kamUI.transform.SetParent(ogParent);
                return;
            }
            Transform player = gTagger.bodyCollider.transform;
            lockOffset = player.InverseTransformPoint(kamUI.transform.position);
            lockRotOffset = Quaternion.Inverse(player.rotation) * kamUI.transform.rotation;
        }, KamMode.Lock);

        AddButton("MainPage/Buttons/Button (Screenshot)", async () =>
        {
            if (screenshotPending)
            {
                screenshotPending = false;
                screenshotId++;

                screenshotCover.gameObject.SetActive(false);
                timerText.gameObject.SetActive(false);
                timerText.text = "";

                SetColor(screenR, screenshotPending);

                return;
            }

            screenshotPending = true;
            SetColor(screenR, screenshotPending);

            int id = ++screenshotId;

            screenshotCover.gameObject.SetActive(true);
            timerText.gameObject.SetActive(true);

            for (int i = 3; i > 0; i--)
            {
                if (!screenshotPending || id != screenshotId)
                    return;

                timerText.text = i.ToString();
                await Task.Delay(1000);
            }

            if (!screenshotPending || id != screenshotId)
                return;

            screenshotPending = false;

            screenshotCover.gameObject.SetActive(false);
            timerText.gameObject.SetActive(false);
            timerText.text = "";

            SetColor(screenR, screenshotPending);

            kam.Render();

            var request = AsyncGPUReadback.Request(kam.targetTexture, 0, TextureFormat.RGB24);

            while (!request.done)
            {
                if (id != screenshotId)
                    return;

                await Task.Yield();
            }

            if (request.hasError)
                return;

            var raw = request.GetData<byte>().ToArray();
            int width = kam.targetTexture.width;
            int height = kam.targetTexture.height;

            string folder = Path.Combine(Paths.GameRootPath, Constants.NAME, "Screenshots");
            Directory.CreateDirectory(folder);

            string path = Path.Combine(
                folder,
                $"Screenshot_{DateTime.Now:MM-dd_HH-mm-ss}.png");

            _ = Task.Run(() =>
            {
                byte[] png = ImageConversion.EncodeArrayToPNG(
                    raw,
                    GraphicsFormat.R8G8B8_UNorm,
                    (uint)width,
                    (uint)height);

                File.WriteAllBytes(path, png);
            });
        });

        AddButton("MainPage/Buttons/Button (Flip)", () =>
        {
            if (currentMode != KamMode.None) return;
            flipped = !flipped;
            SetColor(flipR, flipped);
            kam.transform.rotation *= Quaternion.Euler(0f, flipped ? 180f : -180f, 0f);
        });

        AddButton("ConfigPage/Buttons/Button (Back)", () => SetPage(Page.Main));

        AddButton("ConfigPage/Buttons/Button (FOVDown)", () => UpdateFOV(-5f), repeatable: true);
        AddButton("ConfigPage/Buttons/Button (FOVUp)", () => UpdateFOV(5f), repeatable: true);

        AddButton("ConfigPage/Buttons/Button (ClipDown)", () => UpdateClip(-0.01f), repeatable: true);
        AddButton("ConfigPage/Buttons/Button (ClipUp)", () => UpdateClip(0.01f), repeatable: true);

        AddButton("ConfigPage/Buttons/Button (SmoothingDown)", () => UpdateSmooth(-0.02f), repeatable: true);
        AddButton("ConfigPage/Buttons/Button (SmoothingUp)", () => UpdateSmooth(0.02f), repeatable: true);

        AddButton("ConfigPage/Buttons/Button (TimeDown)", () => UpdateTime(-1));
        AddButton("ConfigPage/Buttons/Button (TimeUp)", () => UpdateTime(1));
    }

    public void SyncCameraSettings()
    {
        shKam.nearClipPlane = kam.nearClipPlane;
        shKam.fieldOfView = kam.fieldOfView;
    }
    public float SyncFloatedSettings()
    {
        shKam.nearClipPlane = kam.nearClipPlane;
        shKam.fieldOfView = kam.fieldOfView;

        return kam.fieldOfView;
    }

    private KamButton AddButton(string path, Action action, KamMode? mode = null, bool repeatable = false)
    {
        Transform t = kamUI.transform.Find(path);
        KamButton btn = t.AddComponent<KamButton>();
        btn.onPress = () => action?.Invoke();
        btn.repeatable = repeatable;

        if (mode.HasValue && t.GetComponent<Renderer>() is Renderer r)
            modeIndicators[mode.Value] = r;

        return btn;
    }

    private void SetMode(KamMode mode)
    {
        ClearMode();
        currentMode = currentMode == mode ? KamMode.None : mode;
        ConfigureHeadCosmetics();
        UpdateModeIndicators();
    }

    private void AttachToPlayer(Vector3 off)
    {
        kamOffset = off;
        Transform head = gTagger.headCollider.transform;

        if (currentMode == KamMode.ThirdP)
        {
            kam.transform.SetParent(null);
            kam.transform.position = head.TransformPoint(off);
            kam.transform.rotation = head.rotation;
        }
        else
        {
            kam.transform.SetParent(head);
            kam.transform.localPosition = off;
            kam.transform.localRotation = Quaternion.identity;
        }

        smoothedRot = kam.transform.rotation;
        posVelocity = Vector3.zero;

        ConfigureHeadCosmetics();
    }

    private void ResetCamera()
    {
        kam.transform.SetParent(ogParent, false);
        kam.transform.localPosition = ogPos;
        kam.transform.localRotation = ogRot;
        ConfigureHeadCosmetics();
    }
    public void DisableOnGrab()
    {
        if (currentMode is not KamMode.FollowP and not KamMode.TrackP) return;
        ResetCamera();
        currentMode = KamMode.None;
        UpdateModeIndicators();
        ConfigureHeadCosmetics();
    }
    private void ClearMode()
    {
        ResetCamera();
        if (currentMode is KamMode.Lock) kamUI.transform.SetParent(null);

        if (flipped)
        {
            flipped = false;
            SetColor(flipR, false);
            kam.transform.Rotate(0f, -180f, 0f);
        }

        if (rollLocked)
        {
            rollLocked = false;
            SetColor(rollR, false);
        }
    }

    private void UpdateFOV(float change)
    {
        kam.fieldOfView = Mathf.Clamp(kam.fieldOfView + change, 5f, 150f);
        SyncCameraSettings();
        fovText.text = Mathf.RoundToInt(kam.fieldOfView).ToString();
        PlayerPrefs.SetFloat(Prefs.FOV, kam.fieldOfView);
    }
    private void UpdateClip(float change)
    {
        kam.nearClipPlane = Mathf.Clamp(kam.nearClipPlane + change, 0.01f, 1f);
        SyncCameraSettings();
        clipText.text = kam.nearClipPlane.ToString("F2");
        PlayerPrefs.SetFloat(Prefs.Clip, kam.nearClipPlane);
    }
    private void UpdateSmooth(float change)
    {
        smooth = Mathf.Clamp(smooth + change, 0, 1);
        smoothText.text = smooth.ToString("F2");
        PlayerPrefs.SetFloat(Prefs.Smooth, smooth);
    }
    private void UpdateTime(int dir)
    {
        BetterDayNightManager manager = BetterDayNightManager.instance;

        currentIndex = (currentIndex + dir + timeCycle.Length) % timeCycle.Length;
        manager.overrideWeather = true;

        var time = timeCycle[currentIndex];

        manager.SetTimeOfDay(time.hour, true);
        timeText.text = time.name;
    }

    private void SetPage(Page page)
    {
        if (mainPage is null || configPage is null) return;
        mainPage.gameObject.SetActive(page is Page.Main);
        configPage.gameObject.SetActive(page is Page.Config);
    }
    private void SetColor(Renderer r, bool state)
    {
        if (r is null) return;
        if (!originalColors.TryGetValue(r, out Color original))
            originalColors[r] = original = r.material.color;
        r.material.color = state ? Color.red : original;
    }

    private void UpdateModeIndicators()
    {
        foreach (var (mode, r) in modeIndicators)
            SetColor(r, mode == currentMode);
    }

    private void ConfigureHeadCosmetics()
    {
        if (!CosmeticsV2Spawner_Dirty.isPrepared
            || gTagger is null
            || CosmeticsController.instance is null
            || gTagger.offlineVRRig is null)
            return;

        var worn = CosmeticsController.instance.currentWornSet;
        if (worn is null) return;

        var registry = gTagger.offlineVRRig.cosmeticsObjectRegistry;
        if (registry is null) return;

        bool hideForCam = currentMode is KamMode.FirstP;

        foreach (var item in worn.items)
        {
            if (item.itemCategory is not
                (CosmeticsController.CosmeticCategory.Face
                or CosmeticsController.CosmeticCategory.Hat))
                continue;

            var cosmetic = registry.Cosmetic(item.displayName);
            if (cosmetic is null) continue;

            var slot = item.itemCategory is CosmeticsController.CosmeticCategory.Face
                ? CosmeticsController.CosmeticSlots.Face
                : CosmeticsController.CosmeticSlots.Hat;

            if (hideForCam) cosmetic.DisableItem(slot);
            else cosmetic.EnableItem(slot, VRRig.LocalRig);
        }
    }

    public void UpdateLockOffset()
    {
        if (currentMode != KamMode.Lock) return;
        Transform player = gTagger.bodyCollider.transform;
        lockOffset = player.InverseTransformPoint(kamUI.transform.position);
        lockRotOffset = Quaternion.Inverse(player.rotation) * kamUI.transform.rotation;
    }
    private static void ApplyRollLock(Transform t)
        => t.rotation = Quaternion.LookRotation(t.forward, Vector3.up);

    public void ClearSpectate() => SpectateTarget = null;

    private void LateUpdate()
    {
        if (SpectateTarget != null)
        {
            kam.transform.SetPositionAndRotation(
                SpectateTarget.TransformPoint(SpectateOffset),
                SpectateTarget.rotation);
            return;
        }

        if (currentMode is KamMode.None) return;
        if (gTagger.headCollider == null) return;

        ConfigureHeadCosmetics();
        UpdateScale();

        switch (currentMode)
        {
            case KamMode.FirstP or KamMode.ThirdP:
                UpdateAttachedCamera();
                break;
            case KamMode.Lock:
                UpdateLockCamera();
                break;
            case KamMode.TrackP:
                UpdateTrackCamera();
                break;
            case KamMode.FollowP:
                UpdateFollowCamera();
                break;
        }
    }
    private void UpdateScale()
    {
        float scale = GorillaLocomotion.GTPlayer.Instance.scale;
        if (Mathf.Approximately(scale, lastScale)) return;
        lastScale = scale;
        kamUI.transform.localScale = Vector3.one * DefaultScale * scale;
    }
    private void UpdateAttachedCamera()
    {
        var head = gTagger.headCollider.transform;

        if (currentMode == KamMode.ThirdP)
        {
            tPTarget.position = head.position;
            tPTarget.rotation = head.rotation;

            Vector3 tpTargetPos = tPTarget.TransformPoint(kamOffset);
            float smoothTime = Mathf.Lerp(0.01f, 0.1f, smooth);

            kam.transform.position = Vector3.SmoothDamp(
                kam.transform.position,
                tpTargetPos,
                ref posVelocity,
                smoothTime
            );

            smoothedRot = Quaternion.Slerp(
                smoothedRot,
                tPTarget.rotation,
                1f - Mathf.Exp(-12f * Time.deltaTime)
            );

            kam.transform.rotation = smoothedRot;

            if (rollLocked) ApplyRollLock(kam.transform);

            return;
        }

        kam.transform.position = head.TransformPoint(kamOffset);
        posVelocity = Vector3.zero;

        float rotFactor = Mathf.Clamp01(
            Mathf.Lerp(1f, 0.02f, smooth) *
            (Time.deltaTime / 0.02f)
        );

        smoothedRot = Quaternion.Slerp(smoothedRot, head.rotation, rotFactor);
        kam.transform.rotation = smoothedRot;

        if (rollLocked) ApplyRollLock(kam.transform);
    }
    private void UpdateLockCamera()
    {
        Transform player = gTagger.bodyCollider.transform;
        GrabManager grab = GrabManager.Instance;

        if (grab != null && grab.InHand)
        {
            lockOffset = player.InverseTransformPoint(kamUI.transform.position);
            lockRotOffset = Quaternion.Inverse(player.rotation) * kamUI.transform.rotation;
        }
        else
        {
            kamUI.transform.position = player.TransformPoint(lockOffset);
            kamUI.transform.rotation = player.rotation * lockRotOffset;
        }

        if (rollLocked) ApplyRollLock(kam.transform);
    }
    private void UpdateTrackCamera()
    {
        Transform head = gTagger.headCollider.transform;
        Vector3 dir = head.position - kamUI.transform.position;
        if (dir == Vector3.zero) return;

        kamUI.transform.rotation = Quaternion.Slerp(
            kamUI.transform.rotation,
            Quaternion.LookRotation(dir),
            Time.deltaTime * 5f);

        kam.transform.SetPositionAndRotation(
            kamUI.transform.position,
            kamUI.transform.rotation);
    }
    private void UpdateFollowCamera()
    {
        var head = gTagger.headCollider.transform;

        Vector3 toPlayer = head.position - kamUI.transform.position;
        float distance = toPlayer.magnitude;

        float t = Mathf.Clamp01(distance / maxFollowDist);
        float smoothTime = Mathf.Lerp(posSmooth, posSmooth * 0.2f, t * t);

        Vector3 targetPos = distance switch
        {
            > maxFollowDist => head.position - toPlayer.normalized * maxFollowDist,
            < 1.5f => kam.transform.position,
            _ => head.position
        };

        kamUI.transform.position = Vector3.SmoothDamp(
            kamUI.transform.position,
            targetPos,
            ref posVelocity,
            smoothTime
        );

        Vector3 lookDir = head.position - kamUI.transform.position;
        if (lookDir == Vector3.zero) return;

        float boost = Mathf.Lerp(1, 2.4f, Mathf.Clamp01(distance / maxFollowDist));
        float rotSmoothFactor = Mathf.Clamp01(0.24f * boost * (Time.deltaTime / 0.02f));

        kamUI.transform.rotation = Quaternion.Slerp(
            kamUI.transform.rotation,
            Quaternion.LookRotation(lookDir.normalized),
            rotSmoothFactor
        );
    }
}