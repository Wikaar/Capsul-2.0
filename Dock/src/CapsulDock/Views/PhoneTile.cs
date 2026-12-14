using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using CapsulDock.Services.Phone;

namespace CapsulDock.Views;

/// <summary>
/// Значок телефона в доке: подсказка — заряд, перетащить файл — отправить на телефон, клик — меню
/// («Найти телефон», «Отправить файл…», настройки). Телефон не на связи — значок приглушён.
/// </summary>
internal sealed class PhoneTile : Border
{
    private readonly Border _body;
    private readonly Border _level;
    private readonly TextBlock _glyph;
    private bool _sending;

    public PhoneTile(double size)
    {
        Width = size * 0.8;
        Height = size;
        VerticalAlignment = VerticalAlignment.Bottom;
        Background = Brushes.Transparent;
        Cursor = Cursors.Hand;
        AllowDrop = true;

        _level = new Border
        {
            VerticalAlignment = VerticalAlignment.Bottom,
            CornerRadius = new CornerRadius(3),
            Background = new SolidColorBrush(Color.FromArgb(70, 255, 255, 255)),
            Height = 0,
        };
        _glyph = new TextBlock
        {
            Text = "",
            FontSize = 13,
            Foreground = Brushes.White,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
        };
        _body = new Border
        {
            Width = 26,
            Height = 44,
            CornerRadius = new CornerRadius(6),
            BorderThickness = new Thickness(2),
            BorderBrush = new SolidColorBrush(Color.FromArgb(230, 255, 255, 255)),
            Background = new LinearGradientBrush(Color.FromRgb(0x3A, 0x3A, 0x48), Color.FromRgb(0x1C, 0x1C, 0x26), 90),
            Child = new Grid { Margin = new Thickness(2, 5, 2, 5), Children = { _level, _glyph } },
        };
        Child = new Viewbox
        {
            Child = new Grid { Width = 40, Height = 52, Children = { _body } },
            Margin = new Thickness(size * 0.08, size * 0.12, size * 0.08, size * 0.12),
        };

        MouseLeftButtonUp += (_, e) =>
        {
            e.Handled = true;
            OpenMenu();
        };
        DragOver += (_, e) =>
        {
            e.Effects = e.Data.GetDataPresent(DataFormats.FileDrop) && PhoneService.Primary() != null ? DragDropEffects.Copy : DragDropEffects.None;
            e.Handled = true;
        };
        DragEnter += (_, _) => _body.BorderBrush = (Brush)Application.Current.Resources["AccentBrush"];
        DragLeave += (_, _) => _body.BorderBrush = new SolidColorBrush(Color.FromArgb(230, 255, 255, 255));
        Drop += async (_, e) =>
        {
            e.Handled = true; // не закреплять файл в доке
            _body.BorderBrush = new SolidColorBrush(Color.FromArgb(230, 255, 255, 255));
            if (e.Data.GetData(DataFormats.FileDrop) is not string[] files || files.Length == 0) return;
            await Send(files);
        };

        Action changed = Refresh;
        Loaded += (_, _) =>
        {
            PhoneService.Changed += changed;
            Refresh();
        };
        Unloaded += (_, _) => PhoneService.Changed -= changed;
    }

    private async System.Threading.Tasks.Task Send(string[] files)
    {
        if (_sending) return;
        _sending = true;
        _glyph.Text = "↑";
        try
        {
            await PhoneService.SendFilesAsync(files);
        }
        finally
        {
            _sending = false;
            Refresh();
        }
    }

    private void Refresh()
    {
        PhoneState? s = PhoneService.Devices().FirstOrDefault(d => d.Paired && d.Connected)
                        ?? PhoneService.Devices().FirstOrDefault(d => d.Paired);
        if (s == null)
        {
            ToolTip = "Телефон не сопряжён";
            Opacity = 0.45;
            return;
        }
        Opacity = s.Connected ? 1 : 0.45;
        ToolTip = KdeProtocol.BatteryText(s.Name, s.Charge, s.Charging, s.Connected) +
                  (s.Connected ? "\nПеретащите сюда файл, чтобы отправить на телефон" : "");
        _level.Height = s.Connected && s.Charge != null ? Math.Max(2, 30 * s.Charge.Value / 100.0) : 0;
        _level.Background = new SolidColorBrush(s.Charge is < 20 && !s.Charging
            ? Color.FromArgb(150, 0xFF, 0x6B, 0x6B)
            : Color.FromArgb(70, 255, 255, 255));
        if (!_sending) _glyph.Text = s.Charging ? "⚡" : "";
    }

    private void OpenMenu()
    {
        bool online = PhoneService.Primary() != null;
        var menu = new ContextMenu { PlacementTarget = this, Placement = System.Windows.Controls.Primitives.PlacementMode.Top };
        var ring = new MenuItem { Header = "Найти телефон (позвонить)", IsEnabled = online };
        ring.Click += async (_, _) => await PhoneService.RingAsync();
        var send = new MenuItem { Header = "Отправить файл…", IsEnabled = online };
        send.Click += async (_, _) =>
        {
            var dlg = new Microsoft.Win32.OpenFileDialog { Title = "Отправить на телефон", Multiselect = true };
            if (dlg.ShowDialog() == true) await Send(dlg.FileNames);
        };
        var settings = new MenuItem { Header = "Настройки телефона…" };
        settings.Click += (_, _) => App.ShowSettings("devices", "ТЕЛЕФОН");
        menu.Items.Add(ring);
        menu.Items.Add(send);
        menu.Items.Add(new Separator());
        menu.Items.Add(settings);
        menu.IsOpen = true;
    }
}
