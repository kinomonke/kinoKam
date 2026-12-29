using HarmonyLib;

namespace kinoKam.Patches;

[HarmonyPatch(typeof(BetterDayNightManager), nameof(BetterDayNightManager.OnRoomJoin))]
class TimePatch { private static bool Prefix() => false; }