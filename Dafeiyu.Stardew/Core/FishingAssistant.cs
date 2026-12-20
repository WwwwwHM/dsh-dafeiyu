using HarmonyLib;
using Microsoft.Xna.Framework;
using StardewModdingAPI;
using StardewValley;
using StardewValley.Menus;
using StardewValley.Tools;

namespace Dafeiyu.Stardew.Core;

/// <summary>
/// 自动钓鱼辅助：Harmony postfix 挂在 BobberBar.update 上，只在鱼鱼的自动钓鱼协程里生效。
/// 每帧 update 结束后把浮标条重新对到鱼的位置（bobberPosition）上并清零速度，保持 bobberInBar=true，
/// 让原版小游戏自己涨 distanceFromCatching 直至钓起；同时关掉宝箱，避免宝箱分心/改变收杆流程。
/// 不直接改进度值，也不改鱼获，完全走原版 BobberBar 的收杆逻辑。
/// </summary>
internal static class FishingAssistant
{
    /// <summary>面板开关：自动种田开启且 sdAutoFish 打开。</summary>
    public static bool Enabled;

    /// <summary>当前是否正处于鱼鱼的自动钓鱼协程中（暂停/重置时置 false 并安全收杆）。</summary>
    public static bool AutoControl;

    public static void Apply(Harmony harmony)
    {
        var method = AccessTools.Method(typeof(BobberBar), nameof(BobberBar.update), new[] { typeof(GameTime) });
        if (method == null)
        {
            ModEntry.LogOnce("fish-patch", "FishingAssistant: BobberBar.update not found; auto fishing minigame disabled.", LogLevel.Warn);
            return;
        }
        harmony.Patch(method, postfix: new HarmonyMethod(typeof(FishingAssistant), nameof(AfterBobberBarUpdate)));
    }

    private static void AfterBobberBarUpdate(BobberBar __instance)
    {
        if (!Enabled || !AutoControl || __instance == null) return;
        if (__instance.fadeIn || __instance.fadeOut) return;
        if (__instance.handledFishResult) return;
        // 关掉宝箱：先专心把鱼拉上来（不拿宝箱进度）
        __instance.treasure = false;
        __instance.treasureCaught = false;
        float max = Math.Max(0f, 568f - __instance.bobberBarHeight);
        float target = __instance.bobberPosition - __instance.bobberBarHeight / 2f + 30f;
        __instance.bobberBarPos = Math.Clamp(target, 0f, max);
        __instance.bobberBarSpeed = 0f;
    }

    /// <summary>暂停/重开协程时，把正在进行的抛竿/小游戏安全收尾，避免卡在 UsingTool、旧事件或 BobberBar 菜单里。</summary>
    public static void Abort(Farmer? p)
    {
        try
        {
            if (Game1.activeClickableMenu is BobberBar bar)
            {
                // emergencyShutDown 会置 fadeOut + 负进度，之后由 BobberBar.update 自己走完 doneFishing 并关菜单
                bar.emergencyShutDown();
            }
            if (p?.CurrentTool is FishingRod rod && RodInUse(rod))
            {
                try { rod.doneFishing(p, false); } catch { }
            }
            if (p != null && p.UsingTool && p.CurrentTool is FishingRod)
            {
                try
                {
                    p.completelyStopAnimatingOrDoingAction();
                    p.forceCanMove();
                }
                catch { }
            }
        }
        catch { }
        VirtualInput.Clear();
    }

    public static bool RodInUse(FishingRod rod)
    {
        try
        {
            return rod.inUse() || rod.isTimingCast || rod.isCasting || rod.castedButBobberStillInAir || rod.isFishing
                || rod.isNibbling || rod.isReeling || rod.pullingOutOfWater || rod.fishCaught || rod.hit;
        }
        catch
        {
            return false;
        }
    }
}
