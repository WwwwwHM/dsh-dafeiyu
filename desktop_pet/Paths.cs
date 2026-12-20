namespace Dafeiyu.Pet;

internal static class Paths
{
    public static string RepoRoot { get; } = FindRepoRoot();
    public static string AssetsDir => Path.Combine(RepoRoot, "desktop_pet", "assets");
    public static string FramesDir => Path.Combine(AssetsDir, "frames");
    public static string ServerScript => Path.Combine(RepoRoot, "fish_tank", "server.py");

    public static string DataDir
    {
        get
        {
            var env = Environment.GetEnvironmentVariable("DAFEIYU_DATA_DIR");
            if (!string.IsNullOrWhiteSpace(env)) return env.Trim();
            return Path.Combine(RepoRoot, "data");
        }
    }

    public static string WindowStateFile => Path.Combine(DataDir, "pet_window.json");
    public static string HudStateFile => Path.Combine(DataDir, "hud_window.json");

    private static string FindRepoRoot()
    {
        // 1) 环境变量指定
        var env = Environment.GetEnvironmentVariable("DAFEIYU_PET_HOME");
        if (!string.IsNullOrWhiteSpace(env) && Directory.Exists(env)) return env.Trim();

        // 2) 从 exe 所在目录向上找：包含 desktop_pet\assets 或 fish_tank\server.py 的目录
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        for (int i = 0; i < 8 && dir != null; i++, dir = dir.Parent)
        {
            if (Directory.Exists(Path.Combine(dir.FullName, "desktop_pet", "assets")) ||
                File.Exists(Path.Combine(dir.FullName, "fish_tank", "server.py")))
            {
                return dir.FullName;
            }
        }
        // 3) 兜底：当前工作目录 / 固定路径
        var cwd = Directory.GetCurrentDirectory();
        if (Directory.Exists(Path.Combine(cwd, "desktop_pet", "assets"))) return cwd;
        return @"F:\Code\dsh-dafeiyu";
    }
}
