using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Nodes;
using MegaCrit.Sts2.Core.Nodes.Relics;
using ThermalVortex.ThermalVortexCode.Relics;
using ThermalVortex.ThermalVortexCode.Vfx;

namespace ThermalVortex.ThermalVortexCode.Patches;

// Only the live relic belt owns these accents. Rewards, tooltips and the
// compendium also use NRelic, but must never double as an effect origin.
[HarmonyPatch(typeof(NRelicInventoryHolder), nameof(NRelicInventoryHolder._Ready))]
internal static class DuelRelicVisuals
{
    private static void Postfix(NRelicInventoryHolder __instance) => Attach(__instance);

    internal static void Attach(NRelicInventoryHolder holder)
    {
        try
        {
            if (Live(holder) && holder.Relic?.Model is ThermalVortexRelic)
                Ensure(holder.Relic);
        }
        catch (Exception ex)
        {
            MainFile.Logger.Info("Relic accent unavailable: " + ex.Message);
        }
    }

    private static bool Live(Node node) =>
        GodotObject.IsInstanceValid(node) && node.IsInsideTree() && !node.IsQueuedForDeletion();

    private static NRelic Find(RelicModel model)
    {
        var belt = NRun.Instance?.GlobalUi?.RelicInventory;
        if (model is null || !Live(belt))
            return null;
        foreach (var holder in belt.RelicNodes)
            if (Live(holder) && ReferenceEquals(holder.Relic?.Model, model) && Live(holder.Relic.Icon))
                return holder.Relic;
        return null;
    }

    private static DuelRelicAccent Ensure(NRelic view)
    {
        var icon = view.Icon;
        if (!Live(icon))
            return null;
        var accent = icon.GetNodeOrNull<DuelRelicAccent>(nameof(DuelRelicAccent));
        if (!Live(accent))
        {
            accent = new DuelRelicAccent { Name = nameof(DuelRelicAccent), View = view };
            icon.AddChild(accent);
        }
        return accent;
    }

    internal static bool TryGetCenter(RelicModel relic, out Vector2 viewportCenter)
    {
        viewportCenter = default;
        try
        {
            var icon = Find(relic)?.Icon;
            if (!Live(icon) || !icon.IsVisibleInTree() || icon.Size.X <= 0 || icon.Size.Y <= 0)
                return false;
            viewportCenter = icon.GetGlobalTransformWithCanvas() * (icon.Size * .5f);
            return viewportCenter.IsFinite() && icon.GetViewportRect().HasPoint(viewportCenter);
        }
        catch (Exception ex)
        {
            MainFile.Logger.Info("Relic anchor unavailable: " + ex.Message);
            return false;
        }
    }

    internal static void Replay(RadiantStage stage, CardModel card)
    {
        try
        {
            if (stage?.Owner?.Creature?.IsAlive == true && Find(stage) is { } view)
            {
                Ensure(view)?.Pulse();
                DuelStageBeam.Play(stage, card, view.Icon);
            }
        }
        catch (Exception ex)
        {
            MainFile.Logger.Info("Stage glint unavailable: " + ex.Message);
        }
    }

    internal static void Pulse(RelicModel relic)
    {
        try
        {
            if (relic is ThermalVortexCore)
                DuelEnvironmentVfx.OnPuzzle(relic.Owner?.Creature);
            if (Find(relic) is { } view)
                Ensure(view)?.Pulse();
        }
        catch (Exception ex)
        {
            MainFile.Logger.Info("Relic pulse unavailable: " + ex.Message);
        }
    }
}

[HarmonyPatch(typeof(NRelicInventoryHolder), "OnModelChanged")]
internal static class DuelRelicRebindPatch
{
    private static void Postfix(NRelicInventoryHolder __instance) => DuelRelicVisuals.Attach(__instance);
}
