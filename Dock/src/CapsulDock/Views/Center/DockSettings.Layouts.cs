using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using CapsulDock.Services;

namespace CapsulDock.Views;

internal static partial class DockSettings
{
    /// <summary>Раскладки окон: список, программы по местам, «Запомнить текущую раскладку».</summary>
    private static FrameworkElement LayoutSettings()
    {
        var box = new StackPanel();
        var list = new StackPanel();
        var status = Hint("");

        void Save()
        {
            App.Config.Save();
            LayoutsPlugin.Refresh();
        }

        void Render()
        {
            list.Children.Clear();
            List<MonitorInfo> monitors = Monitors.All();
            foreach (WindowLayout layout in App.Config.WindowLayouts.ToList())
                list.Children.Add(LayoutCard(layout, monitors, Save, Render, s => status.Text = s));
            if (App.Config.WindowLayouts.Count == 0)
                list.Children.Add(Hint("Раскладок пока нет. Разложите окна как удобно и нажмите «Запомнить текущую раскладку»."));
            list.IsEnabled = App.Config.LayoutsEnabled;
        }

        box.Children.Add(Check("Раскладки окон: одна фраза запускает программы и расставляет окна по мониторам",
            App.Config.LayoutsEnabled, v =>
            {
                App.Config.LayoutsEnabled = v;
                Save();
                Render();
            }));
        box.Children.Add(Hint("Капсе: «разложи окна для работы», «включи раскладку кино», «запомни раскладку как игры», " +
                              "а ещё имя раскладки или своя фраза целиком («рабочий режим»)."));

        var buttons = new WrapPanel { Margin = new Thickness(0, 8, 0, 4) };
        var capture = ActionButton("Запомнить текущую раскладку");
        capture.Margin = new Thickness(0, 0, 8, 0);
        capture.Click += (_, _) =>
        {
            WindowLayout l = WindowLayouts.Capture(LayoutRules.NewName(App.Config.WindowLayouts));
            if (l.Slots.Count == 0)
            {
                status.Text = "Не видно открытых окон — запоминать нечего.";
                return;
            }
            App.Config.WindowLayouts.Add(l);
            Save();
            Render();
            status.Text = $"Запомнила «{l.Name}»: программ — {l.Slots.Count}. Переименуйте и уберите лишнее.";
        };
        var empty = ActionButton("Новая пустая");
        empty.Margin = new Thickness(0, 0, 8, 0);
        empty.Click += (_, _) =>
        {
            App.Config.WindowLayouts.Add(new WindowLayout { Name = LayoutRules.NewName(App.Config.WindowLayouts) });
            Save();
            Render();
        };
        buttons.Children.Add(capture);
        buttons.Children.Add(empty);
        box.Children.Add(buttons);
        box.Children.Add(list);
        box.Children.Add(status);
        Render();
        return box;
    }

    private static FrameworkElement LayoutCard(WindowLayout layout, List<MonitorInfo> monitors, Action save, Action render, Action<string> say)
    {
        var card = new StackPanel { Margin = new Thickness(0, 10, 0, 4) };
        var name = new TextBox { Style = UI.BoxStyle, Text = layout.Name, Width = 220 };
        name.LostFocus += (_, _) =>
        {
            string n = name.Text.Trim();
            if (n.Length == 0 || n == layout.Name) return;
            layout.Name = n;
            save();
        };
        var apply = ActionButton("Разложить");
        apply.Click += async (_, _) =>
        {
            say("Раскладываю…");
            string r = await WindowLayouts.ApplyAsync(layout);
            say(r.Length == 0 ? $"Готово: «{layout.Name}»." : r);
        };
        card.Children.Add(Row("Раскладка", name, apply));

        var phrases = new TextBox { Style = UI.BoxStyle, Text = layout.Phrases, Width = 220 };
        phrases.LostFocus += (_, _) =>
        {
            if (phrases.Text.Trim() == layout.Phrases) return;
            layout.Phrases = phrases.Text.Trim();
            save();
        };
        card.Children.Add(Row("Свои фразы", phrases, null));
        card.Children.Add(Hint("Через запятую, например: «рабочий режим, за работу». Не берите слишком общие слова — они перехватят другие команды."));

        foreach (LayoutSlot slot in layout.Slots.ToList())
            card.Children.Add(SlotRow(layout, slot, monitors, save, render));

        var actions = new WrapPanel { Margin = new Thickness(0, 6, 0, 0) };
        var add = ActionButton("Добавить программу…");
        add.Margin = new Thickness(0, 0, 8, 0);
        add.Click += (_, _) =>
        {
            var dlg = new Microsoft.Win32.OpenFileDialog
            {
                Title = "Программа для раскладки",
                Filter = "Программы и ярлыки|*.exe;*.lnk|Все файлы|*.*",
            };
            if (dlg.ShowDialog() != true) return;
            string process = WindowLayouts.ProcessFromPath(dlg.FileName);
            MonitorInfo m = monitors.FirstOrDefault(x => x.Primary) ?? monitors.First();
            layout.Slots.Add(new LayoutSlot
            {
                Path = dlg.FileName,
                Process = process,
                Name = Path.GetFileNameWithoutExtension(dlg.FileName),
                Monitor = m.Device,
                MonitorIndex = m.Index,
            });
            save();
            render();
        };
        var remember = ActionButton("Перезаписать текущими окнами");
        remember.Margin = new Thickness(0, 0, 8, 0);
        remember.Click += (_, _) =>
        {
            WindowLayout fresh = WindowLayouts.Capture(layout.Name);
            if (fresh.Slots.Count == 0) return;
            layout.Slots = fresh.Slots;
            save();
            render();
        };
        var remove = ActionButton("Удалить раскладку");
        remove.Margin = new Thickness(0, 0, 8, 0);
        remove.Click += (_, _) =>
        {
            if (MessageBox.Show($"Удалить раскладку «{layout.Name}»?", "Capsul Dock", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes)
                return;
            App.Config.WindowLayouts.Remove(layout);
            save();
            render();
        };
        actions.Children.Add(add);
        actions.Children.Add(remember);
        actions.Children.Add(remove);
        card.Children.Add(actions);
        return new Border
        {
            Child = card,
            Padding = new Thickness(10, 4, 10, 8),
            Margin = new Thickness(0, 6, 0, 0),
            CornerRadius = new CornerRadius(10),
            BorderThickness = new Thickness(1),
            BorderBrush = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromArgb(40, 255, 255, 255)),
        };
    }

    private static FrameworkElement SlotRow(WindowLayout layout, LayoutSlot slot, List<MonitorInfo> monitors, Action save, Action render)
    {
        var panel = new StackPanel { Margin = new Thickness(0, 6, 0, 0) };
        var top = new WrapPanel();
        top.Children.Add(new TextBlock
        {
            Text = slot.Name.Length > 0 ? slot.Name : slot.Process,
            FontWeight = FontWeights.SemiBold,
            Width = 150,
            TextTrimming = TextTrimming.CharacterEllipsis,
            VerticalAlignment = VerticalAlignment.Center,
            ToolTip = slot.Path.Length > 0 ? slot.Path : slot.Process,
        });

        var monitor = new ComboBox { Width = 150, Margin = new Thickness(0, 0, 6, 0) };
        foreach (MonitorInfo m in monitors) monitor.Items.Add(new ComboBoxItem { Content = $"Монитор {m.Index}" + (m.Primary ? " (осн.)" : ""), Tag = m });
        MonitorInfo? current = monitors.FirstOrDefault(m => m.Device == slot.Monitor) ?? monitors.FirstOrDefault(m => m.Index == slot.MonitorIndex);
        monitor.SelectedIndex = current == null ? 0 : monitors.IndexOf(current);
        monitor.SelectionChanged += (_, _) =>
        {
            if ((monitor.SelectedItem as ComboBoxItem)?.Tag is not MonitorInfo m) return;
            slot.Monitor = m.Device;
            slot.MonitorIndex = m.Index;
            save();
        };
        top.Children.Add(monitor);

        var custom = new WrapPanel { Margin = new Thickness(150, 4, 0, 0) };
        var area = new ComboBox { Width = 170, Margin = new Thickness(0, 0, 6, 0) };
        foreach (var (id, title) in LayoutRules.Areas) area.Items.Add(new ComboBoxItem { Content = title, Tag = id });
        area.SelectedIndex = Math.Max(0, Array.FindIndex(LayoutRules.Areas, a => a.Id == slot.Area));
        area.SelectionChanged += (_, _) =>
        {
            slot.Area = (area.SelectedItem as ComboBoxItem)?.Tag as string ?? "full";
            custom.Visibility = slot.Area == "custom" ? Visibility.Visible : Visibility.Collapsed;
            save();
        };
        top.Children.Add(area);

        var launch = Check("запускать", slot.Launch, v =>
        {
            slot.Launch = v;
            save();
        });
        launch.IsEnabled = slot.Path.Length > 0;
        launch.VerticalAlignment = VerticalAlignment.Center;
        launch.Margin = new Thickness(0, 0, 6, 0);
        top.Children.Add(launch);

        var remove = ActionButton("✕");
        remove.ToolTip = "Убрать из раскладки";
        remove.Click += (_, _) =>
        {
            layout.Slots.Remove(slot);
            save();
            render();
        };
        top.Children.Add(remove);
        panel.Children.Add(top);

        // своя область — в процентах рабочей области монитора
        TextBox Percent(string label, double value, Action<double> set)
        {
            custom.Children.Add(new TextBlock { Text = label, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 4, 0) });
            var t = new TextBox
            {
                Style = UI.BoxStyle,
                Text = Math.Round(value * 100).ToString(CultureInfo.InvariantCulture),
                Width = 46,
                Margin = new Thickness(0, 0, 10, 0),
            };
            t.LostFocus += (_, _) =>
            {
                if (!double.TryParse(t.Text.Replace(',', '.').TrimEnd('%'), NumberStyles.Float, CultureInfo.InvariantCulture, out double p)) return;
                set(p / 100);
                Frac f = LayoutRules.Clamp(new Frac(slot.X, slot.Y, slot.W, slot.H));
                (slot.X, slot.Y, slot.W, slot.H) = (f.X, f.Y, f.W, f.H);
                save();
            };
            custom.Children.Add(t);
            return t;
        }
        Percent("слева %", slot.X, v => slot.X = v);
        Percent("сверху %", slot.Y, v => slot.Y = v);
        Percent("ширина %", slot.W, v => slot.W = v);
        Percent("высота %", slot.H, v => slot.H = v);
        custom.Visibility = slot.Area == "custom" ? Visibility.Visible : Visibility.Collapsed;
        panel.Children.Add(custom);
        return panel;
    }
}
