namespace CapsulDock.Views;

/// <summary>
/// «Память и обучение». Разметка Капсулы даёт блок «Долгая память» (помнить, замечать самой, переспрашивать, папка),
/// затем привычки и обучение в общении (<see cref="LearningPage"/>).
/// </summary>
public sealed partial class CenterWindow
{
    private void BuildMemoryPage(Blocks b)
    {
        AssistantSettings.FillMemory(b);
        LearningPage.Fill(b, this);
    }
}
