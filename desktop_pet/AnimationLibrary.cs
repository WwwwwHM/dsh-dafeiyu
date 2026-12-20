using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Text.Json;

namespace Dafeiyu.Pet;

internal sealed class AnimInfo
{
    public string Name = "";
    public bool Loop;
    public int Fps = 12;
    public int Count;
    public int Cols = 10;
    public int Ox, Oy, Ow, Oh;      // 在舞台里的位置/尺寸（已按 scale 缩放）
    public string Sheet = "";

    public double DurationMs => Count * 1000.0 / Math.Max(1, Fps);
    public Rectangle FrameRect(int index)
    {
        if (index < 0) index = 0;
        if (index >= Count) index = Count - 1;
        int col = index % Math.Max(1, Cols);
        int row = index / Math.Max(1, Cols);
        return new Rectangle(col * Ow, row * Oh, Ow, Oh);
    }
}

/// <summary>从 assets/frames/frames.json 加载雪碧图动画；按需解码 PNG 雪碧图并做 LRU 缓存。</summary>
internal sealed class AnimationLibrary
{
    public int Fps { get; private set; } = 12;
    public double Scale { get; private set; } = 0.75;
    public int StageWidth { get; private set; }
    public int StageHeight { get; private set; }
    public string FramesDir { get; private set; } = "";
    public readonly Dictionary<string, AnimInfo> Anims = new(StringComparer.OrdinalIgnoreCase);

    private readonly Dictionary<string, Bitmap> _sheets = new(StringComparer.OrdinalIgnoreCase);
    private readonly LinkedList<string> _lru = new();
    private const int MaxCached = 5;

    public void Load()
    {
        FramesDir = Paths.FramesDir;
        string jsonPath = Path.Combine(FramesDir, "frames.json");
        if (!File.Exists(jsonPath))
            throw new FileNotFoundException("找不到桌宠帧数据 frames.json（先运行 scripts/extract_pet_frames.py）", jsonPath);
        using var doc = JsonDocument.Parse(File.ReadAllText(jsonPath));
        var root = doc.RootElement;
        Fps = root.GetProperty("fps").GetInt32();
        Scale = root.GetProperty("scale").GetDouble();
        var g = root.GetProperty("global");
        int gw = g.GetProperty("w").GetInt32(), gh = g.GetProperty("h").GetInt32();
        StageWidth = Math.Max(1, (int)Math.Round(gw * Scale));
        StageHeight = Math.Max(1, (int)Math.Round(gh * Scale));
        foreach (var prop in root.GetProperty("anims").EnumerateObject())
        {
            var a = prop.Value;
            var info = new AnimInfo
            {
                Name = prop.Name,
                Loop = a.TryGetProperty("loop", out var lp) && lp.GetBoolean(),
                Fps = a.GetProperty("fps").GetInt32(),
                Count = a.GetProperty("count").GetInt32(),
                Cols = a.TryGetProperty("cols", out var cp) ? cp.GetInt32() : 10,
                Ox = a.GetProperty("ox").GetInt32(),
                Oy = a.GetProperty("oy").GetInt32(),
                Ow = a.GetProperty("ow").GetInt32(),
                Oh = a.GetProperty("oh").GetInt32(),
                Sheet = a.GetProperty("sheet").GetString() ?? "",
            };
            if (info.Cols < 1) info.Cols = 1;
            if (info.Count < 1) info.Count = 1;
            Anims[info.Name] = info;
        }
    }

    public bool Has(string name) => Anims.ContainsKey(name);

    public AnimInfo? Info(string name) => Anims.TryGetValue(name, out var a) ? a : null;

    /// <summary>取某动画的雪碧图（已解码）；按 LRU 缓存。</summary>
    public Bitmap? Sheet(string anim)
    {
        if (!Anims.TryGetValue(anim, out var info)) return null;
        if (_sheets.TryGetValue(anim, out var bmp))
        {
            var node = _lru.Find(anim);
            if (node != null) { _lru.Remove(node); _lru.AddFirst(node); }
            return bmp;
        }
        string path = Path.Combine(FramesDir, info.Sheet.Replace('/', Path.DirectorySeparatorChar));
        if (!File.Exists(path)) return null;
        try
        {
            using var src = new Bitmap(path);
            var converted = new Bitmap(src.Width, src.Height, PixelFormat.Format32bppPArgb);
            using (var g = Graphics.FromImage(converted))
            {
                g.CompositingMode = CompositingMode.SourceCopy;
                g.DrawImage(src, new Rectangle(0, 0, src.Width, src.Height), 0, 0, src.Width, src.Height, GraphicsUnit.Pixel);
            }
            _sheets[anim] = converted;
            _lru.AddFirst(anim);
            while (_lru.Count > MaxCached)
            {
                var last = _lru.Last!.Value;
                _lru.RemoveLast();
                if (_sheets.Remove(last, out var old)) old.Dispose();
            }
            return converted;
        }
        catch
        {
            return null;
        }
    }
}
