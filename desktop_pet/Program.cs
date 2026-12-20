namespace Dafeiyu.Pet;

internal static class Program
{
    [STAThread]
    private static void Main()
    {
        Application.SetHighDpiMode(HighDpiMode.SystemAware);
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);
        try
        {
            Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
            Application.ThreadException += (_, e) =>
            {
                PetLog.Write("ThreadException: " + e.Exception);
                MessageBox.Show("大肥鱼桌宠遇到了一点问题：\n" + e.Exception.Message, "大肥鱼桌宠", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            };
            AppDomain.CurrentDomain.UnhandledException += (_, e) => PetLog.Write("UnhandledException: " + e.ExceptionObject);
            Application.Run(new PetForm());
        }
        catch (Exception ex)
        {
            PetLog.Write("Startup failed: " + ex);
            MessageBox.Show("大肥鱼桌宠启动失败：\n" + ex, "大肥鱼桌宠", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }
}
