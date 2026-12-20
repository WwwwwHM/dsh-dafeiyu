using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using StardewModdingAPI;
using StardewModdingAPI.Events;

namespace Dafeiyu.Stardew;

/// <summary>
/// 大肥鱼农夫外观的资源补丁：把自绘的蓝发女仆鲸鱼娘发型 / 水手女仆上衣写进原版农夫贴图的空闲槽位，
/// 其余部位（脸、皮肤、眼睛）继续用游戏自己的分层渲染；鲸鱼尾由 FishTailRenderer 用 Harmony 绘制。
///
/// 布局依据（1.6 原版 FarmerRenderer）：
///  - Characters/Farmer/hairstyles 为 128x672，每个发型占 16x96，三带顺序为 down(0..31) / right(32..63) / up(64..95)
///    （facing 2 正面不偏移、facing 1 偏移 32、facing 0 背面偏移 64、facing 3 用 32 翻转）；
///    55 号基础发型没有 HairData 元数据覆盖，位置 (112, 576, 16, 96)。
///  - Characters/Farmer/shirts 为 256x608，每件上衣在基础区占 8x32（四向各 8x8），19 号（水手服 1019）
///    位于 (24, 32, 8, 32)；右侧 +128 是染料蒙版区（19 号原本就是透明，不会染色）。
///  - 袖子三档明暗色取自 shirts 贴图 index 19 的 SHIRT_UP 左列 (col0, row2/3/4)。
///  - Characters/Farmer/skinColors 为 3x24（每行一个肤色：暗部/中间色/高光）；把第 1 行换成自绘冷白瓷肌，
///    鱼鱼农夫使用 skin=1，因此只对鱼鱼生效。
/// </summary>
internal static class FishLookAssets
{
    /// <summary>自定义大肥鱼长发的原版基础发型槽位（0..55 中的最后一个，无 HairData 元数据）。</summary>
    public const int HairStyleIndex = 55;

    public const int HairSheetWidth = 128;
    public const int ShirtSheetWidth = 256;
    public const string ShirtId = "1019";      // 水手服上衣（shirts 索引 19）
    public const int ShirtSpriteIndex = 19;
    public const int PantsId = 2;              // 长裙
    /// <summary>自定义冷白瓷肌占用的肤色编号（skinColors 贴图第 1 行；仅鱼鱼自己的农夫用这个肤色）。</summary>
    public const int SkinToneIndex = 1;

    public static void Apply(AssetRequestedEventArgs e, IModHelper helper)
    {
        try
        {
            if (e.Name.IsEquivalentTo("Characters/Farmer/hairstyles"))
            {
                e.Edit(asset =>
                {
                    var editor = asset.AsImage();
                    var src = helper.ModContent.Load<IRawTextureData>("assets/fish_hair.png");
                    int x = HairStyleIndex * 16 % HairSheetWidth;
                    int y = HairStyleIndex * 16 / HairSheetWidth * 96;
                    editor.PatchImage(src, targetArea: new Rectangle(x, y, src.Width, src.Height));
                    ModEntry.Log($"[look] patched hairstyles slot #{HairStyleIndex} at ({x},{y}) with {src.Width}x{src.Height} fish hair", LogLevel.Trace);
                }, AssetEditPriority.Late);
            }
            else if (e.Name.IsEquivalentTo("Characters/Farmer/shirts"))
            {
                e.Edit(asset =>
                {
                    var editor = asset.AsImage();
                    var src = helper.ModContent.Load<IRawTextureData>("assets/fish_shirt.png");
                    int x = ShirtSpriteIndex * 8 % 128;
                    int y = ShirtSpriteIndex * 8 / 128 * 32;
                    editor.PatchImage(src, targetArea: new Rectangle(x, y, src.Width, src.Height));
                    ModEntry.Log($"[look] patched shirts index #{ShirtSpriteIndex} at ({x},{y}) with {src.Width}x{src.Height} fish shirt", LogLevel.Trace);
                }, AssetEditPriority.Late);
            }
            else if (e.Name.IsEquivalentTo("Characters/Farmer/skinColors"))
            {
                // skinColors 为 3x24：每行 1 个肤色（x=0 暗部 / x=1 中间色 / x=2 高光）。
                // 把第 SkinToneIndex 行换成 assets/fish_skin.png（3x1 冷白瓷肌），只影响使用该肤色编号的鱼鱼农夫。
                e.Edit(asset =>
                {
                    var editor = asset.AsImage();
                    var src = helper.ModContent.Load<IRawTextureData>("assets/fish_skin.png");
                    editor.PatchImage(src, targetArea: new Rectangle(0, SkinToneIndex, src.Width, src.Height));
                    ModEntry.Log($"[look] patched skinColors tone #{SkinToneIndex} at (0,{SkinToneIndex}) with {src.Width}x{src.Height} porcelain white skin", LogLevel.Trace);
                }, AssetEditPriority.Late);
            }
        }
        catch (Exception ex)
        {
            ModEntry.LogOnce("look-assets", "FishLookAssets patch failed: " + ex.Message, LogLevel.Warn);
        }
    }
}
