using System;
using System.Reflection;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Effects;

namespace WikarIsland.Controls;

/// <summary>
/// Фильтр видеоролика мозга (BrainVideo.fx): убирает чёрный фон, перекрашивает в красный при сбое
/// и высветляет в белое при «слушаю». Шейдер собран в ресурс Capsul.BrainVideo.ps; если его нет —
/// <see cref="Available"/> = false, и ядро показывает ролик без фильтра.
/// </summary>
public sealed class BrainVideoEffect : ShaderEffect
{
    private static readonly PixelShader? Shader = Load();

    public static bool Available => Shader != null;

    public static readonly DependencyProperty InputProperty =
        RegisterPixelShaderSamplerProperty(nameof(Input), typeof(BrainVideoEffect), 0);

    public static readonly DependencyProperty TintProperty = DependencyProperty.Register(nameof(Tint), typeof(double),
        typeof(BrainVideoEffect), new UIPropertyMetadata(0.0, PixelShaderConstantCallback(0)));

    public static readonly DependencyProperty GainProperty = DependencyProperty.Register(nameof(Gain), typeof(double),
        typeof(BrainVideoEffect), new UIPropertyMetadata(1.0, PixelShaderConstantCallback(1)));

    public static readonly DependencyProperty WhitenProperty = DependencyProperty.Register(nameof(Whiten), typeof(double),
        typeof(BrainVideoEffect), new UIPropertyMetadata(0.0, PixelShaderConstantCallback(2)));

    public BrainVideoEffect()
    {
        PixelShader = Shader;
        UpdateShaderValue(InputProperty);
        UpdateShaderValue(TintProperty);
        UpdateShaderValue(GainProperty);
        UpdateShaderValue(WhitenProperty);
    }

    public Brush Input { get => (Brush)GetValue(InputProperty); set => SetValue(InputProperty, value); }
    public double Tint { get => (double)GetValue(TintProperty); set => SetValue(TintProperty, value); }
    public double Gain { get => (double)GetValue(GainProperty); set => SetValue(GainProperty, value); }
    public double Whiten { get => (double)GetValue(WhitenProperty); set => SetValue(WhitenProperty, value); }

    private static PixelShader? Load()
    {
        try
        {
            using var s = Assembly.GetExecutingAssembly().GetManifestResourceStream("Capsul.BrainVideo.ps");
            if (s == null) return null;
            var ps = new PixelShader();
            ps.SetStreamSource(s);
            ps.Freeze();
            return ps;
        }
        catch
        {
            return null;
        }
    }
}
