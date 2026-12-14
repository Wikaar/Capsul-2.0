using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using WikarIsland.Services;

namespace WikarIsland.Views;

/// <summary>Настройки: профиль (имя, пол, обращение), тема и неоновая окантовка.</summary>
public partial class PanelWindow
{
    /// <summary>Цвет неона из настроек или null, если окантовка выключена или цвет испорчен.</summary>
    public static Color? NeonColor()
    {
        string hex = App.Settings.NeonColor;
        if (string.IsNullOrWhiteSpace(hex)) return null;
        try
        {
            return (Color)ColorConverter.ConvertFromString(hex.Trim());
        }
        catch
        {
            return null;
        }
    }

    /// <summary>Окантовка раскрытой капсулы: неон, если выбран, иначе тонкая линия (в светлой теме — чтобы край был виден).</summary>
    public void ApplyMusicOutline() => ApplyPanelOutline();

    private void ApplyPanelOutline()
    {
        Color? neon = NeonColor();
        if (AssistantHost.MusicOutlineColor() is Color music && (App.Settings.NeonPanel || neon == null))
        {
            PanelOutline.BorderBrush = new SolidColorBrush(music);
            PanelOutline.BorderThickness = new Thickness(2);
            PanelOutline.Visibility = Visibility.Visible;
        }
        else if (neon is Color c && App.Settings.NeonPanel)
        {
            PanelOutline.BorderBrush = new SolidColorBrush(c);
            PanelOutline.BorderThickness = new Thickness(2);
            PanelOutline.Visibility = Visibility.Visible;
        }
        else if (Theme.IsLight)
        {
            PanelOutline.BorderBrush = new SolidColorBrush(Color.FromArgb(0x40, 0, 0, 0));
            PanelOutline.BorderThickness = new Thickness(1.5);
            PanelOutline.Visibility = Visibility.Visible;
        }
        else
        {
            PanelOutline.Visibility = Visibility.Collapsed;
        }
    }
}
