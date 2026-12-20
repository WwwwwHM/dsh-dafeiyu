using System.Runtime.InteropServices;

namespace Dafeiyu.Pet;

/// <summary>点击音效（dsh-pet 的 click-duck.wav；已按 0.5 音量缩放；100ms 节流）。</summary>
internal static class Sound
{
    private const uint SND_ASYNC = 0x0001;
    private const uint SND_NODEFAULT = 0x0002;
    private const uint SND_FILENAME = 0x00020000;
    private static long _lastClickMs;
    private static string _clickPath = "";

    [DllImport("winmm.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool PlaySound(string? pszSound, IntPtr hmod, uint fdwSound);

    public static void Init(string assetsDir)
    {
        _clickPath = Path.Combine(assetsDir, "sound", "click-duck.wav");
    }

    public static void PlayClick()
    {
        if (_clickPath.Length == 0 || !File.Exists(_clickPath)) return;
        long now = Environment.TickCount64;
        if (now - _lastClickMs < 100) return;
        _lastClickMs = now;
        try { PlaySound(_clickPath, IntPtr.Zero, SND_FILENAME | SND_ASYNC | SND_NODEFAULT); }
        catch { /* 没声卡也不影响桌宠 */ }
    }
}
