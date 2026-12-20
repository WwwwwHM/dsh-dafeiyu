using HarmonyLib;
using Microsoft.Xna.Framework.Input;
using StardewValley;

namespace Dafeiyu.Stardew.Core;

/// <summary>
/// 虚拟键盘：把要「按住」的键并进游戏每帧读到的键盘状态（Game1.GetKeyboardState）。
/// 游戏照常处理这些键——走路速度、碰撞、跑/走全部走原有逻辑，Mod 不改角色位置或速度。
/// </summary>
internal static class VirtualInput
{
    private static readonly HashSet<Keys> Held = new();

    public static void Apply(Harmony harmony)
    {
        harmony.Patch(
            AccessTools.Method(typeof(Game1), nameof(Game1.GetKeyboardState)),
            postfix: new HarmonyMethod(typeof(VirtualInput), nameof(AfterGetKeyboardState)));
    }

    public static void Set(Keys a, Keys b = Keys.None, Keys c = Keys.None)
    {
        Held.Clear();
        if (a != Keys.None) Held.Add(a);
        if (b != Keys.None) Held.Add(b);
        if (c != Keys.None) Held.Add(c);
    }

    public static void Set(IEnumerable<Keys> keys)
    {
        Held.Clear();
        foreach (var k in keys)
            if (k != Keys.None)
                Held.Add(k);
    }

    public static void Clear() => Held.Clear();

    public static bool IsHeld => Held.Count > 0;

    private static void AfterGetKeyboardState(ref KeyboardState __result)
    {
        if (Held.Count == 0) return;
        if (Game1.activeClickableMenu != null || Game1.IsChatting) return;
        var keys = __result.GetPressedKeys();
        var merged = new List<Keys>(keys.Length + Held.Count);
        merged.AddRange(keys);
        foreach (var k in Held)
            if (!merged.Contains(k))
                merged.Add(k);
        __result = new KeyboardState(merged.ToArray(), __result.CapsLock, __result.NumLock);
    }

    /// <summary>某个游戏操作绑定的第一个键盘键（没绑键盘键时为 None）。</summary>
    public static Keys KeyOf(InputButton[] buttons)
    {
        if (buttons == null) return Keys.None;
        foreach (var b in buttons)
            if (b.key != Keys.None)
                return b.key;
        return Keys.None;
    }

    public static Keys Up => KeyOf(Game1.options.moveUpButton);
    public static Keys Down => KeyOf(Game1.options.moveDownButton);
    public static Keys Left => KeyOf(Game1.options.moveLeftButton);
    public static Keys Right => KeyOf(Game1.options.moveRightButton);
    public static Keys Run => KeyOf(Game1.options.runButton);
    public static Keys UseTool => KeyOf(Game1.options.useToolButton);
}

/// <summary>和游戏处理「按下工具键」时相同的起手：朝目标格转向并调用 BeginUsingTool。</summary>
internal static class ToolUse
{
    public static bool Ready(Farmer player) =>
        !player.UsingTool && player.CanMove && player.movementDirections.Count == 0;

    public static void Begin(Farmer player, int facing)
    {
        player.toolPower.Value = 0;
        player.toolHold.Value = 0;
        player.lastClick = Microsoft.Xna.Framework.Vector2.Zero;
        if (facing >= 0)
            player.FacingDirection = facing;
        player.BeginUsingTool();
    }
}
