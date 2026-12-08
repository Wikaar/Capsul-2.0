namespace Capsule.Infrastructure;

public static class UserDataPaths
{
    public static string Root => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Wikaar", "Capsule");
    public static string Conversations => Path.Combine(Root, "conversations.json");
    public static string Settings => Path.Combine(Root, "settings.json");
    public static string Logs => Path.Combine(Root, "Logs");
}
