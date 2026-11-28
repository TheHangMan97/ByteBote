using System.Text;
using ByteBote.UI;

namespace ByteBote;

internal static class Program
{
    [STAThread]
    private static void Main()
    {
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        Application.SetHighDpiMode(HighDpiMode.SystemAware);
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);
        Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
        Application.ThreadException += (_, e) => ShowCrash(e.Exception);
        AppDomain.CurrentDomain.UnhandledException += (_, e) => ShowCrash(e.ExceptionObject as Exception);
        Application.Run(new MainForm());
    }

    private static void ShowCrash(Exception? ex)
    {
        string text = ex?.ToString() ?? "Unbekannter Fehler";
        string file = Path.Combine(Path.GetTempPath(), "ByteBote-Fehler.txt");
        try { File.AppendAllText(file, $"{DateTime.Now}\n{text}\n\n"); } catch { /* egal */ }
        MessageBox.Show(
            $"Es ist ein unerwarteter Fehler aufgetreten:\n\n{ex?.Message}\n\nDetails wurden gespeichert in:\n{file}",
            "ByteBote – Fehler", MessageBoxButtons.OK, MessageBoxIcon.Error);
    }
}
