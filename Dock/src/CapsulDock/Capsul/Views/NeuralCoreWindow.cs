namespace WikarIsland.Views;

// Existing commands and shortcuts target the same assistant as the Dock.
internal static class NeuralCoreWindow
{
    public static bool IsOpen => CapsulDock.App.AssistantVisible;
    public static void Open(bool activate = true) => CapsulDock.App.GetAssistant(activate)?.ShowChat();
    public static void CloseIfOpen() => CapsulDock.App.CloseAssistant();
    public static void Toggle()
    {
        if (IsOpen) CloseIfOpen();
        else Open();
    }
}
