using System.Windows;

namespace VRCFT.PicoSpacePro.CalibrationStudio;

public static class Program
{
    [STAThread]
    public static void Main()
    {
        var app = new Application
        {
            ShutdownMode = ShutdownMode.OnMainWindowClose
        };

        var controller = new StudioController();
        app.Run(controller.MainWindow);
    }
}
