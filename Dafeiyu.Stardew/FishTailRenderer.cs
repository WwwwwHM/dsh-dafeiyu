using HarmonyLib;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using StardewModdingAPI;
using StardewValley;

namespace Dafeiyu.Stardew;

/// <summary>
/// 大肥鱼农夫的鲸鱼尾：用 Harmony 在 FarmerRenderer 主绘制方法之前（Base 层之下）用 SpriteBatch
/// 把 assets/fish_tail.png 画在农夫身后（正面/左侧/右侧视角从身侧/身后探出；背面视角居中垂下的
/// 鲸鱼尾则画在 fish_hair.png 的背面层 HAIR_UP 里，这里跳过 dir==0）。
/// 只对换上了大肥鱼外观（modData 带 look 标记或发型为 55 号）的农夫生效，不会影响 NPC / 其他玩家。
/// 尾巴贴图 24x20 一个方向帧，自上而下：正面(0) / 右侧(20) / 背面(40，已不使用) / 左侧(60)。
/// </summary>
internal static class FishTailRenderer
{
    public const int CellW = 24;
    public const int CellH = 20;
    private const string LookKey = "Dafeiyu.Stardew.look";

    private static Texture2D? _texture;

    public static void Load(IModHelper helper)
    {
        try
        {
            _texture = helper.ModContent.Load<Texture2D>("assets/fish_tail.png");
            ModEntry.Log($"[look] fish tail texture loaded: {_texture?.Width}x{_texture?.Height}", LogLevel.Trace);
        }
        catch (Exception ex)
        {
            ModEntry.LogOnce("tail-tex", "FishTailRenderer load failed: " + ex.Message, LogLevel.Warn);
        }
    }

    /// <summary>返回对应朝向在贴图里的起始 Y（0=正面 down / 1=右侧 right / 2=背面 up / 3=左侧 left）。</summary>
    private static int BandY(int dir) => dir switch
    {
        2 => 0,   // down 正面
        1 => 20,  // right 右侧
        0 => 40,  // up 背面
        _ => 60,  // left 左侧
    };

    /// <summary>尾巴 24x20 画布左上角相对农夫 16x32 cell 左上角的偏移（单位：像素，与贴图分辨率一致）。</summary>
    private static (float x, float y) Offset(int dir) => dir switch
    {
        2 => (5f, 13f),   // 正面：从右后方探出
        1 => (-8f, 14f),  // 朝右：侧面视角鲸鱼尾从腰后自然垂下（在身后/左侧，尾鳍在裙摆下方）
        0 => (4f, 13f),   // 背面：已改画在 hair 层里，这里不使用
        _ => (0f, 14f),   // 朝左：尾巴垂在身后右侧（右向的镜像）
    };

    public static void Draw(SpriteBatch b, FarmerSprite.AnimationFrame animationFrame, Vector2 position, Vector2 origin,
        float layerDepth, int facingDirection, Color overrideColor, float rotation, float scale, Farmer who)
    {
        var tex = _texture;
        if (tex == null || who == null) return;
        if (FarmerRenderer.isDrawingForUI) return;
        if (who.bathingClothes.Value || who.swimming.Value) return;
        if (overrideColor.A == 0) return;

        bool isOurs;
        try
        {
            isOurs = who.modData.ContainsKey(LookKey) || who.getHair() == FishLookAssets.HairStyleIndex;
        }
        catch
        {
            isOurs = false;
        }
        if (!isOurs) return;

        int dir = facingDirection;
        if (dir < 0 || dir > 3) dir = who.FacingDirection;
        // 背面（朝上）视角的鲸鱼尾是从腰后蝴蝶结下方居中垂下、展开成两瓣尾鳍的背面形态，
        // 已经画在自绘发型贴图 fish_hair.png 的背面层（HAIR_UP）里；这里不再从身侧重复画一条。
        if (dir == 0) return;
        var src = new Rectangle(0, BandY(dir), CellW, CellH);
        var (ox, oy) = Offset(dir);

        // 与 FarmerRenderer.draw 一致：原版 b.Draw 把 origin 当作「旋转锚点」而不是左上角，
        // 身体实际左上角 = floor(position) + positionOffset + origin * (1 - 4*scale)
        // （世界绘制时 origin 约为 (0, 28)，若直接加上 origin 会把尾巴画低约 1 格）。
        float scale2 = 4f * scale;
        Vector2 bodyTopLeft = new Vector2((float)Math.Floor(position.X), (float)Math.Floor(position.Y))
            + new Vector2(animationFrame.xOffset * 4f, animationFrame.positionOffset * 4f)
            + origin * (1f - scale2);
        Vector2 drawPos = bodyTopLeft + new Vector2(ox, oy) * 4f * scale;

        // 画在农夫 Base 层之下（同时仍高于地面/阴影）
        float depth = FarmerRenderer.GetLayerDepth(layerDepth, FarmerRenderer.FarmerSpriteLayers.Base) - 0.00001f;
        b.Draw(tex, drawPos, src, overrideColor, rotation, Vector2.Zero, scale2, SpriteEffects.None, depth);
    }
}

/// <summary>给 FarmerRenderer 的完整 draw 重载挂 Prefix，在身体绘制前画鲸鱼尾。</summary>
internal static class FishTailPatch
{
    public static void Apply(Harmony harmony)
    {
        var method = AccessTools.Method(typeof(FarmerRenderer), "draw", new[]
        {
            typeof(SpriteBatch), typeof(FarmerSprite.AnimationFrame), typeof(int), typeof(Rectangle),
            typeof(Vector2), typeof(Vector2), typeof(float), typeof(int), typeof(Color), typeof(float), typeof(float),
            typeof(Farmer),
        });
        if (method == null)
        {
            ModEntry.LogOnce("tail-patch", "FishTailPatch: FarmerRenderer.draw(...) not found; whale tail disabled.", LogLevel.Warn);
            return;
        }
        harmony.Patch(method, prefix: new HarmonyMethod(typeof(FishTailPatch), nameof(BeforeDraw)));
    }

    private static void BeforeDraw(SpriteBatch b, FarmerSprite.AnimationFrame animationFrame, Vector2 position, Vector2 origin,
        float layerDepth, int facingDirection, Color overrideColor, float rotation, float scale, Farmer who)
    {
        try
        {
            FishTailRenderer.Draw(b, animationFrame, position, origin, layerDepth, facingDirection, overrideColor, rotation, scale, who);
        }
        catch (Exception ex)
        {
            ModEntry.LogOnce("tail-draw", "FishTailRenderer draw error: " + ex.Message, LogLevel.Warn);
        }
    }
}
