using BepInEx;
using HarmonyLib;
using kinoKam.Behaviours;
using UnityEngine;

namespace kinoKam;

[BepInPlugin(Constants.GUID, Constants.NAME, Constants.VERS)]
class Plugin : BaseUnityPlugin
{
    private void Start() => GorillaTagger.OnPlayerSpawned(PlayerSpawned);

    private void PlayerSpawned()
    {
        DontDestroyOnLoad(new GameObject($"{Constants.NAME} | {Constants.VERS} - Core", typeof(KameraController)));
        Harmony.CreateAndPatchAll(typeof(Plugin).Assembly, Constants.GUID);
    }
}

class Constants
{
    public const string GUID = "kinomonke.kinokam",
        NAME = "kinoKam",
        VERS = "1.18";
}