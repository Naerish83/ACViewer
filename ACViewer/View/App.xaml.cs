using System.Windows;

using ACViewer.Export;

namespace ACViewer.View
{
    /// <summary>
    /// Interaction logic for App.xaml
    /// </summary>
    public partial class App : Application
    {
        protected override void OnStartup(StartupEventArgs e)
        {
            if (CommandLineProcessor.TryHandle(e.Args))
            {
                Shutdown();
                return;
            }

            base.OnStartup(e);
        }
    }
}
