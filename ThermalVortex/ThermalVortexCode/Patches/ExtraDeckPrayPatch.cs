using System.Reflection.Emit;
using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.Assets;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Entities.RestSite;
using MegaCrit.Sts2.Core.Nodes.RestSite;
using MegaCrit.Sts2.Core.Rewards;
using MegaCrit.Sts2.Core.Rooms;
using MegaCrit.Sts2.Core.Runs;
using ThermalVortex.ThermalVortexCode.Extensions;
using ThermalVortex.ThermalVortexCode.Relics;
using ThermalVortex.ThermalVortexCode.RewardPools;
using ThermalVortexCharacter = ThermalVortex.ThermalVortexCode.Character.ThermalVortex;

namespace ThermalVortex.ThermalVortexCode.Patches;

[HarmonyPatch(typeof(RestSiteOption), nameof(RestSiteOption.Generate))]
internal static class ExtraDeckPrayPatch
{
    [HarmonyPostfix]
    private static void AddPrayOption(Player __0, List<RestSiteOption> __result)
    {
        if (__0.Character is ThermalVortexCharacter && __0.GetRelic<ThermalVortexCore>() is not null)
            __result.Add(new ExtraDeckPrayOption(__0));
    }
}

[HarmonyPatch(typeof(CloneRestSiteOption))]
internal static class ExtraDeckRestSiteClonePatch
{
    private static readonly System.Reflection.MethodInfo OwnerGetter =
        AccessTools.PropertyGetter(typeof(RestSiteOption), "Owner");

    private static ThermalVortexCore CoreFor(CloneRestSiteOption option) =>
        (OwnerGetter?.Invoke(option, null) as Player)?.GetRelic<ThermalVortexCore>();

    [HarmonyPostfix]
    [HarmonyPatch(nameof(CloneRestSiteOption.IsEnabled), MethodType.Getter)]
    private static void IncludeExtraDeck(CloneRestSiteOption __instance, ref bool __result)
    {
        if (!__result && CoreFor(__instance)?.HasRestSiteCloneTargets == true)
            __result = true;
    }

    [HarmonyPrefix]
    [HarmonyPatch(nameof(CloneRestSiteOption.OnSelect))]
    private static void CaptureTargets(CloneRestSiteOption __instance, out Action __state) =>
        __state = CoreFor(__instance)?.CaptureRestSiteClones();

    [HarmonyPostfix]
    [HarmonyPatch(nameof(CloneRestSiteOption.OnSelect))]
    private static void FinishCloning(Action __state, bool __runOriginal, ref Task<bool> __result)
    {
        if (__runOriginal && __state is not null && __result is not null)
            __result = Complete(__result, __state);
    }

    private static async Task<bool> Complete(Task<bool> native, Action addCopies)
    {
        var success = await native;
        if (success)
            addCopies();
        return success;
    }
}

[HarmonyPatch]
internal static class ExtraDeckPrayIconPatch
{
    [HarmonyTargetMethods]
    private static IEnumerable<System.Reflection.MethodBase> TargetMethods() =>
    [
        AccessTools.Method(typeof(NRestSiteButton), "Reload"),
        AccessTools.Method(typeof(NRestSiteCharacter), "RefreshThoughtBubbleVfx"),
        AccessTools.Method(typeof(NRestSiteCharacter), nameof(NRestSiteCharacter.ShowSelectedRestSiteOption))
    ];

    [HarmonyTranspiler]
    private static IEnumerable<CodeInstruction> ResolveOptionIcon(IEnumerable<CodeInstruction> instructions)
    {
        var nativeGetter = AccessTools.PropertyGetter(typeof(RestSiteOption), nameof(RestSiteOption.Icon));
        var resolver = AccessTools.Method(typeof(ExtraDeckPrayIconPatch), nameof(GetOptionIcon));

        // Patch each UI call site because the non-virtual Icon getter can be inlined.
        foreach (var instruction in instructions)
        {
            if (instruction.Calls(nativeGetter))
            {
                instruction.opcode = OpCodes.Call;
                instruction.operand = resolver;
            }

            yield return instruction;
        }
    }

    private static Texture2D GetOptionIcon(RestSiteOption option)
    {
        if (option is not ExtraDeckPrayOption)
            return option.Icon;

        // A null texture makes the next bubble update throw after the choice was sent to peers.
        return PreloadManager.Cache.GetTexture2D(ExtraDeckPrayOption.TexturePath) ?? new PlaceholderTexture2D();
    }
}

internal sealed class ExtraDeckPrayOption(Player owner) : RestSiteOption(owner)
{
    internal static readonly string TexturePath = "charui/rest_site_pray.png".ImagePath();

    public override string OptionId => "THERMALVORTEX_PRAY";
    public override IEnumerable<string> AssetPaths => [TexturePath];

    public override bool IsEnabled => Owner.RunState.CurrentRoom is RestSiteRoom
        && Owner.GetRelic<ThermalVortexCore>() is not null;

    public override async Task<bool> OnSelect()
    {
        if (Owner.RunState.CurrentRoom is not RestSiteRoom room
            || Owner.GetRelic<ThermalVortexCore>() is not { } core)
        {
            return false;
        }

        var firstPack = ExtraDeckPacks.Create(Owner, room, ExtraDeckPackSource.Pray, packIndex: 0);
        var secondPack = ExtraDeckPacks.Create(Owner, room, ExtraDeckPackSource.Pray, packIndex: 1);
        if (firstPack.Count == 0 || secondPack.Count == 0)
            return false;

        foreach (var pack in new[] { firstPack, secondPack })
        {
            var reward = new CardReward(
                pack, CardCreationSource.Other, Owner, CardCreationOptions.ForRoom(Owner, room.RoomType));
            var (card, sacrifice) = await ExtraDeckPacks.ChooseOption(Owner, pack, reward);
            if (sacrifice is not null)
                await sacrifice();
            else if (card is not null)
                core.TryGrantOwnedExtraDeckCard(card);
        }

        return true;
    }
}
