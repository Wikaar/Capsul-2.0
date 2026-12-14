using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Capsule.Desktop;
using Capsule.Monitor;
using Capsule.Neural;
using CapsulDock.Views;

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
            VerifyGlass();
            Capture("workspace", false);
            var prompt = (TextBox)window.FindName("MessageInput");
            prompt.Text = "Черновик";
            VerifyPages(prompt);
            window.ShowMode(true);
            window.ShowMode(false);
            WaitForMotion();
            if (prompt.Text != "Черновик" || window.ActualWidth < 900)
                throw new InvalidOperationException("Mode reversal lost text or failed to restore width.");
            prompt.Clear();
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

        void VerifyPages(TextBox prompt)
        {
            foreach (var resource in new[] { "Theme.xaml", "Capsul/CapsulResources.xaml" })
                app.Resources.MergedDictionaries.Add(new ResourceDictionary
                {
                    Source = new Uri("/CapsulDock;component/" + resource, UriKind.Relative)
                });
            WikarIsland.Services.Theme.Install(app.Resources);
            if (window.FindName("VoiceCommandButton") != null || window.FindName("WakeButton") != null)
                throw new InvalidOperationException("Manual voice activation must not be exposed.");
            var settings = new CenterWindow(window.CreateChatSettings);
            window.ShowPage(settings);
            foreach (string key in new[] { "assistant", "voice", "brains", "commands", "memory", "music",
                         "notify", "look", "general", "dock", "caps", "widgets", "calendar", "devices", "plugins", "about" })
            {
                settings.Navigate(key);
                if (WikarIsland.Views.CapsulSettings.Current?.Page(key)?.Visibility != Visibility.Visible)
                    throw new InvalidOperationException($"Missing settings page {key}");
            }
            settings.Navigate("chat");
            window.UpdateLayout();
            if (!settings.IsVisible || Window.GetWindow(settings) != window || prompt.IsVisible ||
                app.Windows.Count != 1 || settings.ActualWidth < 850)
                throw new InvalidOperationException("Settings left the assistant shell.");
            var pageScroll = (ScrollViewer)window.FindName("PageScroll");
            if (pageScroll.ActualWidth >= 870 && pageScroll.ScrollableWidth > 1)
                throw new InvalidOperationException($"Unexpected horizontal scroll: {pageScroll.ScrollableWidth}");
            SaveImage(window, "settings");
            ((Button)window.FindName("BackButton")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            window.UpdateLayout();
            if (!prompt.IsVisible || prompt.Text != "Черновик" || settings.IsVisible)
                throw new InvalidOperationException("Returning from settings lost the draft.");
            if (!typeof(UserControl).IsAssignableFrom(typeof(WikarIsland.Views.PanelWindow)) ||
                !typeof(UserControl).IsAssignableFrom(typeof(WikarIsland.Views.CommandWindow)))
                throw new InvalidOperationException("Tools must stay inside the assistant.");
        }

        void WaitForMotion()
        {
            var frame = new DispatcherFrame();
            var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(20) };
            long start = Environment.TickCount64;
            timer.Tick += (_, _) =>
            {
                var elapsed = Environment.TickCount64 - start;
                if ((!window.IsTransitioning && elapsed > 450) || elapsed > 4000) frame.Continue = false;
            };
            timer.Start();
            try { Dispatcher.PushFrame(frame); }
            finally { timer.Stop(); }
            if (window.IsTransitioning) throw new TimeoutException("Mode transition did not finish.");
        }

        void VerifyGlass()
        {
            var icons = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(12, 8, 12, 8) };
            var launcher = DockIcon.ForLaunchpad(52);
            icons.Children.Add(launcher);
            var core = new DockIcon(null, 52) { Running = true, Margin = new Thickness(12, 0, 0, 0) };
            core.SetPicture(new NeuralCoreControl { Compact = true });
            icons.Children.Add(core);
            var shelf = new Border
            {
                Child = icons, CornerRadius = new CornerRadius(25), BorderThickness = new Thickness(1)
            };
            foreach (int value in new[] { 0, GlassSurface.MaxTransparency, GlassSurface.DefaultTransparency })
            {
                window.ApplyGlass(value);
                GlassSurface.Apply(shelf, value, shelf: true);
                if (SystemParameters.HighContrast) continue;
                var panel = (Border)window.FindName("GlassPanel");
                foreach (var border in new[] { panel, shelf })
                {
                    var brush = (LinearGradientBrush)border.Background;
                    if (brush.GradientStops.Any(stop => (stop.Color.A == 255) != (value == 0)))
                        throw new InvalidOperationException("Unexpected glass opacity.");
                }
            }
            shelf.Measure(new Size(300, 100));
            shelf.Arrange(new Rect(shelf.DesiredSize));
            shelf.UpdateLayout();
            SaveImage(shelf, "dock-controls");
        }

        void Capture(string name, bool compact)
        {
            WaitForMotion();
            window.Dispatcher.Invoke(DispatcherPriority.ApplicationIdle, new Action(() => { }));
            window.UpdateLayout();
            var workspace = (Grid)window.FindName("WorkspaceGrid");
            workspace.BeginAnimation(UIElement.OpacityProperty, null);
            if (((FrameworkElement)window.FindName("NeuralPanel")).IsVisible == compact)
                throw new InvalidOperationException($"Unexpected layout in {name}");
            foreach (string key in new[] { "MessageInput", "SendButton", "ChatScroll", "ModeButton", "MoreButton" })
            {
                var control = (FrameworkElement)window.FindName(key);
                var pos = control.TranslatePoint(new Point(), window);
                if (!control.IsVisible || control.ActualWidth < 20 || control.ActualHeight < 20 ||
                    pos.X < 0 || pos.Y < 0 || pos.X + control.ActualWidth > window.ActualWidth + 1 ||
                    pos.Y + control.ActualHeight > window.ActualHeight + 1)
                    throw new InvalidOperationException($"{key} is clipped in {name}.");
            }
            SaveImage(window, name);
        }

        void SaveImage(FrameworkElement element, string name)
        {
            var image = new RenderTargetBitmap((int)element.ActualWidth, (int)element.ActualHeight, 96, 96, PixelFormats.Pbgra32);
            image.Render(element);
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(image));
            using var stream = File.Create(Path.Combine(folder, name + ".png"));
            encoder.Save(stream);
            Console.WriteLine($"Rendered {name} at {image.PixelWidth}x{image.PixelHeight}");
        }
    }
}
