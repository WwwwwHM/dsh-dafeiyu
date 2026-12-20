using System.Text;

namespace Dafeiyu.Pet;

/// <summary>桌宠的轻量日志：写到 data/pet.log，方便排查交互问题。</summary>
internal static class PetLog
{
    private static readonly object Gate = new();
    private static string LogPath => Path.Combine(Paths.DataDir, "pet.log");

    public static void Write(string text)
    {
        try
        {
            lock (Gate)
            {
                Directory.CreateDirectory(Paths.DataDir);
                var info = new FileInfo(LogPath);
                if (info.Exists && info.Length > 400_000)
                {
                    try { File.Delete(LogPath); } catch { }
                }
                File.AppendAllText(LogPath, $"{DateTime.Now:HH:mm:ss.fff} {text}{Environment.NewLine}", new UTF8Encoding(false));
            }
        }
        catch { }
    }
}
