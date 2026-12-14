using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using WikarIsland.Services;

namespace WikarIsland.Controls;

/// <summary>
/// Общий драйвер ядра Капсуля: фаза из состояния голосового помощника, пульс — из звука Капсулки,
/// Матрица за ядром при ответе, статусная строка. Им пользуются окно ядра и Капс-экран.
/// </summary>
public sealed class CoreDriver : IDisposable
{
    private readonly BrainCoreControl _core;
    private readonly MatrixOverlay _matrix;
    private readonly TextBlock _status;
    private bool _attached;
    private bool _paused;
    private DateTime _errorUntil = DateTime.MinValue;
    private NeuralCoreState _shown = (NeuralCoreState)(-1);

    public CoreDriver(BrainCoreControl core, MatrixOverlay matrix, TextBlock status)
    {
        _core = core;
        _matrix = matrix;
        _status = status;
    }

    public NeuralCoreState Shown => _shown;

    /// <summary>Фаза ядра сменилась (поток окна).</summary>
    public event Action<NeuralCoreState>? StateChanged;

    /// <summary>
    /// Пауза: ядро и Матрица не рисуются (визуализатор сам пропускает кадры, когда не виден) —
    /// окно свёрнуто или монитор закрыт игрой.
    /// </summary>
    public bool Paused
    {
        get => _paused;
        set
        {
            if (_paused == value) return;
            _paused = value;
            _core.Visibility = value ? Visibility.Hidden : Visibility.Visible;
            _matrix.Visibility = _core.Visibility;
            _core.Paused = value;
            if (!_attached) return;
            // на паузе ни покадровых вызовов, ни анализа звука
            if (value) StopFrames();
            else StartFrames();
        }
    }

    public void Attach()
    {
        if (_attached) return;
        _attached = true;
        App.Voice.Changed += UpdateState;
        App.Speech.SpeakingChanged += UpdateState;
        AssistantAudioMeter.Error += OnError;
        if (!_paused) StartFrames();
        UpdateState();
    }

    private bool _frames;

    private void StartFrames()
    {
        if (_frames) return;
        _frames = true;
        AssistantAudioMeter.Attach();
        // значения звука переносятся в ядро на том же кадре отрисовки WPF, на котором оно рисуется (без своего таймера)
        CompositionTarget.Rendering += OnRendering;
    }

    private void StopFrames()
    {
        if (!_frames) return;
        _frames = false;
        CompositionTarget.Rendering -= OnRendering;
        AssistantAudioMeter.Detach();
    }

    public void Detach()
    {
        if (!_attached) return;
        _attached = false;
        StopFrames();
        App.Voice.Changed -= UpdateState;
        App.Speech.SpeakingChanged -= UpdateState;
        AssistantAudioMeter.Error -= OnError;
    }

    public void Dispose() => Detach();

    private void OnRendering(object? sender, EventArgs e)
    {
        if (!_attached || _paused) return;
        if (_shown == NeuralCoreState.Error && DateTime.Now >= _errorUntil) UpdateState();
        _core.SetAudioLevel(AssistantAudioMeter.Level);
        _core.SetFrequencyBands(AssistantAudioMeter.Bass, AssistantAudioMeter.Mid, AssistantAudioMeter.High);
        _matrix.Tick(_shown == NeuralCoreState.Speaking, AssistantAudioMeter.Level);
    }

    private void OnError()
    {
        _errorUntil = DateTime.Now.AddSeconds(2.5);
        UpdateState();
    }

    /// <summary>
    /// Фаза — по состоянию помощника (оно главное). Вне разговора Капсулка тоже может говорить
    /// (предупреждения, прослушивание голоса в настройках) — тогда тоже «говорю».
    /// </summary>
    private void UpdateState()
    {
        if (!_core.Dispatcher.CheckAccess())
        {
            _core.Dispatcher.BeginInvoke(new Action(UpdateState));
            return;
        }
        if (!_attached) return;
        NeuralCoreState state = DateTime.Now < _errorUntil ? NeuralCoreState.Error : App.Voice.State switch
        {
            VoiceState.Listening => NeuralCoreState.Listening,
            VoiceState.Thinking => NeuralCoreState.Thinking,
            VoiceState.Speaking => NeuralCoreState.Speaking,
            _ => App.Speech.IsSpeaking ? NeuralCoreState.Speaking : NeuralCoreState.Standby,
        };
        if (state == _shown) return;
        _shown = state;
        _core.SetState(state);
        _status.Text = "КАПСУЛЬ · " + state switch
        {
            NeuralCoreState.Listening => "СЛУШАЮ",
            NeuralCoreState.Thinking => "ДУМАЮ",
            NeuralCoreState.Speaking => "ГОВОРЮ",
            NeuralCoreState.Error => "СБОЙ",
            _ => "ОЖИДАНИЕ",
        };
        StateChanged?.Invoke(state);
    }

    /// <summary>Нажатие на ядро: Капсулка замолкает и перестаёт слушать — снова ждёт слово «Капсулка».</summary>
    public static void InterruptVoice(string where)
    {
        if (App.Voice.State is VoiceState.Off or VoiceState.Waiting) return;
        App.LogVoice(where + ": прервано нажатием");
        App.Voice.Cancel();
    }
}
