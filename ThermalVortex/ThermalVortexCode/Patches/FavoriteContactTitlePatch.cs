using Godot;
using HarmonyLib;
using MegaCrit.Sts2.addons.mega_text;
using MegaCrit.Sts2.Core.Entities.UI;
using MegaCrit.Sts2.Core.Nodes.Cards;
using ThermalVortex.ThermalVortexCode.Cards;

namespace ThermalVortex.ThermalVortexCode.Patches;

[HarmonyPatch(typeof(NCard), "UpdateTitleLabel")]
internal static class FavoriteContactTitlePatch
{
    private static readonly Color UpgradedTitleColor = new("ef716f");

    private static void Postfix(NCard __instance, MegaLabel ____titleLabel)
    {
        // The native method always restores its font color before this postfix.
        if (__instance.Model is FavoriteContact { CurrentUpgradeLevel: > 0 }
            && __instance.Visibility is not (ModelVisibility.NotSeen or ModelVisibility.Locked))
            ____titleLabel.AddThemeColorOverride("font_color", UpgradedTitleColor);
    }
}
