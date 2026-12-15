using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using CapsulDock.Services;

namespace CapsulDock.Views;

/// <summary>«Виджеты»: что лежит на рабочем столе, размер, закрепление и место каждого виджета.</summary>
public sealed partial class CenterWindow
{
    private void BuildWidgetsPage(Blocks b)
    {
        b.Section("Виджеты на рабочем столе");
        var enabled = UI.Check("Показывать сохранённые виджеты", App.Config.ShowDesktopWidgets, App.SetDesktopWidgets);
        b.Add(enabled);
        b.Add(UI.Hint("Часы, календарь, погода, музыка, система, расход Claude и виджеты плагинов — отдельными карточками на рабочем столе. " +
                      "Лежат под окнами и не пропадают по Win+D. Размер меняется и мышью: правый край — ширина, нижний — высота, угол — весь виджет."));
        b.Add(UI.Button("Добавить виджет…", App.ShowWidgetGallery, left: true));
        var list = new StackPanel { Margin = new Thickness(0, 8, 0, 0) };
        b.Add(list);

        void Render()
        {
            enabled.IsChecked = App.Config.ShowDesktopWidgets;
            list.Children.Clear();
            var kinds = DesktopWidgetWindow.Kinds;
            if (App.DesktopWidgetWindows.Count == 0)
            {
                list.Children.Add(UI.Hint("На рабочем столе виджетов нет."));
                return;
            }
            foreach (DesktopWidgetWindow w in App.DesktopWidgetWindows.ToList())
            {
                DesktopWidgetConfig c = w.Config;
                string title = kinds.FirstOrDefault(k => k.Kind == c.Kind).Title ?? c.Kind;
                var card = new StackPanel { Margin = new Thickness(0, 6, 0, 8) };
                card.Children.Add(new TextBlock { Text = title, FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap });
                card.Children.Add(UI.Hint($"Место на экране: {c.X}, {c.Y} (пиксели). {(w.IsVisible ? "" : "Сейчас спрятан — его монитор занят Капс-экраном.")}"));
                card.Children.Add(UI.Check("Закрепить на месте (перетаскивание выключено)", c.Locked, w.SetLocked));

                var scaleText = new TextBlock { Text = $"{c.Scale:0.00}×", Width = 50, VerticalAlignment = VerticalAlignment.Center };
                var slider = new Slider { Minimum = 0.5, Maximum = 2, Value = c.Scale <= 0 ? 1 : c.Scale, IsMoveToPointEnabled = true, VerticalAlignment = VerticalAlignment.Center };
                slider.ValueChanged += (_, e) => scaleText.Text = $"{e.NewValue:0.00}×";
                slider.PreviewMouseLeftButtonUp += (_, _) => w.SetScale(Math.Round(slider.Value, 2));
                slider.LostKeyboardFocus += (_, _) => w.SetScale(Math.Round(slider.Value, 2));
                var scaleRow = new DockPanel { Margin = new Thickness(0, 4, 0, 0) };
                var label = new TextBlock { Text = "Масштаб", Width = 190, VerticalAlignment = VerticalAlignment.Center };
                DockPanel.SetDock(label, Dock.Left);
                DockPanel.SetDock(scaleText, Dock.Right);
                scaleRow.Children.Add(label);
                scaleRow.Children.Add(scaleText);
                scaleRow.Children.Add(slider);
                card.Children.Add(scaleRow);

                var buttons = new WrapPanel();
                buttons.Children.Add(UI.Button("Обычный размер", () =>
                {
                    w.ResetSize();
                    Render();
                }, left: true));
                buttons.Children.Add(UI.Button("На основной монитор", () =>
                {
                    w.MoveToPrimary();
                    Render();
                }, left: true));
                buttons.Children.Add(UI.Button("Убрать с рабочего стола", () => App.RemoveDesktopWidget(w), left: true));
                card.Children.Add(buttons);
                list.Children.Add(card);
            }
        }

        Render();
        void Changed() => Dispatcher.BeginInvoke(Render);
        App.DesktopWidgetsChanged += Changed;
        Unloaded += (_, _) => App.DesktopWidgetsChanged -= Changed;
    }
}
