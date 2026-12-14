using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Capsule.Desktop;
using Capsule.Monitor;

internal sealed class Program : IDesktopSettingsStore
{
    public CapsuleSettings Load() => CapsuleSettings.Defaults;
    public void Save(CapsuleSettings settings) => throw new InvalidOperationException("Layout tests must not save settings.");

    [STAThread]
    public static void Main(string[] args)
    {
        var folder = args.Length == 0 ? "results" : args[0];
        Directory.CreateDirectory(folder);
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        var window = new MainWindow(new WindowsSystemMonitor(), new Program(), Console.Error.WriteLine);
        // Only the Dock host starts network, microphone and history services.
        window.Show();
        try
        {
            window.Width = 1100;
            window.Height = 650;
            Capture("workspace", false);
            window.ShowMode(true);
            Capture("compact", true);
            window.ShowMode(false);
            Capture("restored", false);
        }
        finally
        {
            window.Close();
            app.Shutdown();
        }

        void Capture(string name, bool compact)
        {
            window.Dispatcher.Invoke(DispatcherPriority.ApplicationIdle, new Action(() => { }));
            window.UpdateLayout();
            var workspace = (Grid)window.FindName("WorkspaceGrid");
            workspace.BeginAnimation(UIElement.OpacityProperty, null);
            if (((FrameworkElement)window.FindName("NeuralPanel")).IsVisible == compact)
                throw new InvalidOperationException($"Unexpected layout in {name}");
            foreach (string key in new[] { "MessageInput", "SendButton", "ChatScroll", "ModeButton", "MicButton" })
            {
                var control = (FrameworkElement)window.FindName(key);
                var pos = control.TranslatePoint(new Point(), window);
                if (!control.IsVisible || control.ActualWidth < 20 || control.ActualHeight < 20 ||
                    pos.X < 0 || pos.Y < 0 || pos.X + control.ActualWidth > window.ActualWidth + 1 ||
                    pos.Y + control.ActualHeight > window.ActualHeight + 1)
                    throw new InvalidOperationException($"{key} is clipped in {name}.");
            }
            var image = new RenderTargetBitmap((int)window.ActualWidth, (int)window.ActualHeight, 96, 96, PixelFormats.Pbgra32);
            image.Render(window);
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(image));
            using var stream = File.Create(Path.Combine(folder, name + ".png"));
            encoder.Save(stream);
            Console.WriteLine($"Rendered {name} at {image.PixelWidth}x{image.PixelHeight}");
        }
    }
}
