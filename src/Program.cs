using System;
using System.Threading;
using System.Windows;

namespace TelaControl
{
    public static class Program
    {
        [STAThread]
        public static void Main(string[] args)
        {
            bool createdNew;
            using (Mutex mutex = new Mutex(true, "Local\\TelaControl_SingleInstance_Mutex", out createdNew))
            {
                if (!createdNew)
                {
                    MessageBox.Show(
                        "O TelaControl já está aberto (verifique a barra de tarefas ou a bandeja do sistema).",
                        "TelaControl",
                        MessageBoxButton.OK,
                        MessageBoxImage.Information);
                    return;
                }

                NativeDisplayApi.EnableBestDpiAwareness();

                Application app = new Application();
                app.ShutdownMode = ShutdownMode.OnMainWindowClose;
                MainWindow mainWindow = new MainWindow();
                app.MainWindow = mainWindow;
                app.Run(mainWindow);
            }
        }
    }
}
