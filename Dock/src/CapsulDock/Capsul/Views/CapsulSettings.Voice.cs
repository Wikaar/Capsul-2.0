using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Http;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using WikarIsland.Services;

namespace WikarIsland.Views;

/// <summary>Настройки Капсулы: Neural Core, видео YouTube и голос Fish Audio.</summary>
public partial class CapsulSettings
{
    // ---------- Neural Core ----------

    private void NeuralCore_Changed(object sender, RoutedEventArgs e)
    {
        if (_loadingSettings) return;
        App.Settings.NeuralCoreAudio = NeuralCoreAudioBox.IsChecked == true;
        App.Settings.NeuralCoreAutoOpen = NeuralCoreAutoOpenBox.IsChecked == true;
        App.Settings.NeuralCoreEffect = CoreFxRainCore.IsChecked == true ? "rain-core"
            : CoreFxRing.IsChecked == true ? "ring"
            : CoreFxOff.IsChecked == true ? "off"
            : "rain";
        App.Settings.Save();
        NeuralCoreWindow.ApplySettings();
        CapsulDock.Views.CapsScreenWindow.ApplySettings();
    }

    private void NeuralCoreOpen_Click(object sender, RoutedEventArgs e) => NeuralCoreWindow.Open();

    // ---------- видео YouTube ----------

    private async void Video_Changed(object sender, RoutedEventArgs e)
    {
        if (_loadingSettings) return;
        AppSettings s = App.Settings;
        bool adBlock = VideoAdBlockBox.IsChecked == true;
        bool adBlockChanged = adBlock != s.VideoAdBlock;
        s.VideoInIsland = VideoInIslandBox.IsChecked == true;
        s.VideoStartMini = VideoMiniBox.IsChecked == true;
        s.VideoAdBlock = adBlock;
        s.Save();
        if (adBlockChanged)
        {
            await App.Music.Video.ApplyAdBlockAsync();
            UpdateAdBlockStatus();
        }
    }

    private void UpdateAdBlockStatus() =>
        VideoAdBlockStatus.Text = AdBlock.Status.Length > 0 ? AdBlock.Status
            : !AdBlock.Available ? "Блокировщика нет в этой сборке — реклама пропускается кнопкой «Пропустить», как только она появляется."
            : "Включится, когда откроешь видео. Если встроенный браузер не примет расширение, реклама пропускается кнопкой «Пропустить».";

    // ---------- Fish Audio ----------

    private void LoadFishSettings()
    {
        AppSettings s = App.Settings;
        FishKeyBox.Password = s.FishKey;
        FishVoiceBox.Text = s.FishVoiceId;
        FishModelBox.Text = s.FishModel.Length > 0 ? s.FishModel : FishAudioTts.DefaultModel;
        FishLatencyNormal.IsChecked = FishAudioTts.Latency == "normal";
        FishLatencyBalanced.IsChecked = FishAudioTts.Latency == "balanced";
        FishLatencyLow.IsChecked = FishAudioTts.Latency == "low";
        FishStatus.Text = SpeechService.IsFish(s.VoiceName)
            ? FishAudioTts.Configured ? "Капсулка говорит вашим голосом Fish Audio." : "Голос Fish Audio выбран, но нет ключа или ID голоса."
            : "Используйте голоса, на которые у вас есть права.";
    }

    private void SaveFishFields()
    {
        AppSettings s = App.Settings;
        s.FishKey = FishKeyBox.Password;
        s.FishVoiceId = FishAudioTts.VoiceId(FishVoiceBox.Text);
        s.FishModel = FishModelBox.Text.Trim().Length > 0 ? FishModelBox.Text.Trim() : FishAudioTts.DefaultModel;
        FishVoiceBox.Text = s.FishVoiceId; // из вставленной ссылки остаётся только ID
        FishModelBox.Text = s.FishModel;
    }

    private void FishSave_Click(object sender, RoutedEventArgs e)
    {
        SaveFishFields();
        AppSettings s = App.Settings;
        if (!FishAudioTts.Configured)
        {
            s.Save();
            FishStatus.Text = "Нужны ключ API и ID голоса. Ключ — кнопка «Получить ключ», ID — хвост ссылки на голос.";
            return;
        }
        s.VoiceName = SpeechService.FishVoice;
        s.Save();
        LoadVoiceSettings(); // в списке голосов отметится «Свой голос»
        LoadFishSettings();
        FishStatus.Text = "Сохранено. Теперь Капсулка говорит голосом Fish Audio (ключ зашифрован).";
        if (s.VoiceGreet) App.Speech.PrecacheButler(); // «Слушаю, сэр» — уже новым голосом
    }

    private async void FishTest_Click(object sender, RoutedEventArgs e)
    {
        SaveFishFields();
        App.Settings.Save();
        AppSettings s = App.Settings;
        FishTestButton.IsEnabled = false;
        FishStatus.Text = "Слушайте…";
        try
        {
            int ms = await App.Speech.PlayFishSampleAsync(UserAddress.Apply("Добрый день, сэр. Капсулка на связи и готова помочь."));
            string delay = ms >= 0 ? $"Голос зазвучал через {ms} мс. " : "";
            FishStatus.Text = delay + (SpeechService.IsFish(s.VoiceName)
                ? "Это ваш голос Fish Audio."
                : "Это ваш голос Fish Audio. Нажмите «Сохранить и выбрать», чтобы Капсулка говорила им.");
        }
        catch (Exception ex) when (ex is TimeoutException or System.Threading.Tasks.TaskCanceledException)
        {
            FishStatus.Text = "Fish Audio не ответил вовремя. Попробуйте ещё раз.";
        }
        catch (Exception ex) when (ex is HttpRequestException or InvalidOperationException)
        {
            FishStatus.Text = "Не получилось: " + ex.Message;
        }
        catch (Exception ex)
        {
            App.LogError(ex);
            FishStatus.Text = "Не получилось: " + ex.Message;
        }
        finally
        {
            FishTestButton.IsEnabled = true;
        }
    }

    private void FishGetKey_Click(object sender, RoutedEventArgs e) => ShellHelper.Open(FishAudioTts.KeysUrl);

    private void FishLatency_Click(object sender, RoutedEventArgs e)
    {
        if (_loadingSettings) return;
        AppSettings s = App.Settings;
        s.FishLatency = FishLatencyNormal.IsChecked == true ? "normal" : FishLatencyLow.IsChecked == true ? "low" : "balanced";
        s.Save();
        // фразы дворецкого заново — уже в новом режиме (старые файлы кэша просто перестанут использоваться)
        if (SpeechService.IsFish(s.VoiceName) && s.VoiceGreet) App.Speech.PrecacheButler();
    }
}
