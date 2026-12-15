using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.Loader;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using System.Windows;
using CapsulDock.Plugins;
using WikarIsland.Services;

namespace CapsulDock.Services;

/// <summary>Инструмент мозга из плагина.</summary>
public sealed record PluginTool(string PluginId, string Name, string Description, IReadOnlyDictionary<string, string> Parameters,
    Func<IReadOnlyDictionary<string, string>, Task<string>> Run);

/// <summary>Найденный плагин: что это, включён ли, почему не запустился.</summary>
public sealed class PluginInfo
{
    public string Id { get; init; } = "";
    public string Name { get; init; } = "";
    public string Description { get; init; } = "";
    public string Folder { get; init; } = "";
    public string Version { get; init; } = "";
    public bool Enabled { get; set; }
    public bool Running { get; set; }
    public string? Error { get; set; }
    public List<string> Phrases { get; } = new();
    internal ICapsulPlugin? Instance { get; set; }
    internal Type? Type { get; init; }

    /// <summary>У запущенного плагина есть своя страница настроек (<see cref="ICapsulPluginSettings"/>).</summary>
    public bool HasSettings => Running && Instance is ICapsulPluginSettings;

    /// <summary>Страница настроек плагина; ошибка плагина не роняет Центр — вместо страницы будет текст ошибки.</summary>
    public FrameworkElement? CreateSettingsPage()
    {
        if (Instance is not ICapsulPluginSettings settings) return null;
        try
        {
            return settings.CreateSettingsPage();
        }
        catch (Exception ex)
        {
            Log.Write($"плагин {Id}: страница настроек не открылась — {ex.Message}");
            return new System.Windows.Controls.TextBlock { Text = "Страница настроек плагина не открылась: " + ex.Message, TextWrapping = TextWrapping.Wrap };
        }
    }
}

/// <summary>
/// DLL-плагины Дока: папка %AppData%\CapsulDock\plugins, в ней по папке на плагин (DLL плагина и его зависимости).
/// Каждый плагин грузится в свой AssemblyLoadContext (его библиотеки не мешают Доку и друг другу), контракт
/// CapsulDock.PluginApi — общий. Плагин добавляет голосовые команды, виджеты и инструменты мозга.
/// Включаются и выключаются в «Центре Капсулы» → «Плагины» (там же — их страницы настроек); упавший плагин Док не роняет.
/// </summary>
public static class PluginHost
{
    private sealed record Cmd(string PluginId, string[] Phrases, Func<PluginCommandContext, Task<string?>> Handler, string? Description);
    private sealed record Widget(string PluginId, string Kind, string Title, Func<FrameworkElement> Create);

    private static readonly object Lock = new();
    private static readonly List<PluginInfo> _plugins = new();
    private static readonly List<Cmd> _commands = new();
    private static readonly List<Widget> _widgets = new();
    private static readonly List<PluginTool> _tools = new();

    public static string Folder => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "CapsulDock", "plugins");
    public static string DataRoot => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "CapsulDock", "plugins-data");

    public static event Action? Changed;

    public static IReadOnlyList<PluginInfo> Plugins
    {
        get
        {
            lock (Lock) return _plugins.ToList();
        }
    }

    public static IReadOnlyList<PluginTool> Tools
    {
        get
        {
            lock (Lock) return _tools.ToList();
        }
    }

    /// <summary>Виджеты плагинов для «Добавить виджет»: вид «plugin:id:kind».</summary>
    public static IEnumerable<(string Kind, string Title)> WidgetKinds
    {
        get
        {
            lock (Lock) return _widgets.Select(w => ($"plugin:{w.PluginId}:{w.Kind}", w.Title)).ToList();
        }
    }

    public static bool HasTool(string name)
    {
        lock (Lock) return _tools.Any(t => t.Name == name);
    }

    // ---------- загрузка ----------

    /// <summary>Найти плагины и запустить включённые. Повторный вызов — перечитать папку (новые плагины).</summary>
    public static void LoadAll()
    {
        LoadBuiltIn();
        Directory.CreateDirectory(Folder);
        foreach (string dir in Directory.GetDirectories(Folder))
        {
            lock (Lock)
                if (_plugins.Any(p => p.Folder.Equals(dir, StringComparison.OrdinalIgnoreCase))) continue;
            foreach (PluginInfo info in Discover(dir))
            {
                info.Enabled = !App.Config.DisabledPlugins.Contains(info.Id);
                lock (Lock) _plugins.Add(info);
                if (info.Enabled) Start(info);
            }
        }
        Changed?.Invoke();
    }

    private static bool _builtInLoaded;

    /// <summary>
    /// Встроенные плагины — часть самого Дока (например, «Умный дом eWeLink»): те же команды, инструменты мозга
    /// и галочка в списке плагинов, но без DLL в папке плагинов.
    /// </summary>
    private static void LoadBuiltIn()
    {
        if (_builtInLoaded) return;
        _builtInLoaded = true;
        string version = typeof(App).Assembly.GetName().Version?.ToString(3) ?? "";
        foreach (ICapsulPlugin p in new ICapsulPlugin[] { new EWeLink.EWeLinkPlugin(), new WindowsPlugin(), new LayoutsPlugin(), new ScreenPlugin(), new Phone.PhonePlugin() })
        {
            var info = new PluginInfo
            {
                Id = p.Id,
                Name = p.Name,
                Description = p.Description,
                Folder = "",
                Type = p.GetType(),
                Version = version,
                Instance = p,
            };
            info.Enabled = !App.Config.DisabledPlugins.Contains(info.Id);
            lock (Lock) _plugins.Add(info);
            if (info.Enabled) Start(info);
        }
    }

    /// <summary>Классы ICapsulPlugin во всех DLL папки (каждая папка — свой контекст загрузки).</summary>
    private static List<PluginInfo> Discover(string dir)
    {
        var found = new List<PluginInfo>();
        foreach (string dll in Directory.GetFiles(dir, "*.dll"))
        {
            string name = Path.GetFileNameWithoutExtension(dll);
            if (name.Equals("CapsulDock.PluginApi", StringComparison.OrdinalIgnoreCase)) continue; // контракт — из Дока
            Assembly asm;
            try
            {
                asm = new PluginLoadContext(dll).LoadFromAssemblyPath(dll);
            }
            catch (BadImageFormatException)
            {
                continue; // не .NET-библиотека (нативная зависимость плагина)
            }
            catch (Exception ex)
            {
                Log.Error(new InvalidOperationException("Плагин не загрузился: " + dll, ex));
                continue;
            }
            Type[] types;
            try
            {
                types = asm.GetTypes();
            }
            catch (ReflectionTypeLoadException ex)
            {
                types = ex.Types.Where(t => t != null).ToArray()!;
            }
            string version = asm.GetName().Version?.ToString(3) ?? "";
            foreach (Type t in types.Where(t => t is { IsClass: true, IsAbstract: false, IsPublic: true } && typeof(ICapsulPlugin).IsAssignableFrom(t)))
            {
                try
                {
                    var probe = (ICapsulPlugin)Activator.CreateInstance(t)!;
                    found.Add(new PluginInfo
                    {
                        Id = probe.Id.Length > 0 ? probe.Id : t.FullName ?? name,
                        Name = probe.Name.Length > 0 ? probe.Name : t.Name,
                        Description = probe.Description,
                        Folder = dir,
                        Type = t,
                        Version = version,
                        Instance = probe,
                    });
                }
                catch (Exception ex)
                {
                    found.Add(new PluginInfo { Id = t.FullName ?? name, Name = t.Name, Folder = dir, Type = t, Version = version, Error = "Не создался: " + ex.Message });
                }
            }
        }
        return found;
    }

    private static void Start(PluginInfo info)
    {
        if (info.Type == null || info.Running) return;
        try
        {
            info.Instance ??= (ICapsulPlugin)Activator.CreateInstance(info.Type)!;
            var host = new Host(info);
            Application.Current.Dispatcher.Invoke(() => info.Instance.Start(host));
            info.Running = true;
            info.Error = null;
            Log.Write($"Плагин «{info.Name}» ({info.Id} {info.Version}) запущен");
        }
        catch (Exception ex)
        {
            Unregister(info.Id);
            info.Running = false;
            info.Error = (ex is TargetInvocationException { InnerException: { } inner } ? inner : ex).Message;
            Log.Error(new InvalidOperationException($"Плагин «{info.Name}» не запустился", ex));
        }
    }

    private static void StopPlugin(PluginInfo info)
    {
        if (!info.Running) return;
        try
        {
            Application.Current.Dispatcher.Invoke(() => info.Instance?.Stop());
        }
        catch (Exception ex)
        {
            Log.Error(new InvalidOperationException($"Плагин «{info.Name}» не остановился", ex));
        }
        info.Running = false;
        info.Instance = null; // при включении — новый экземпляр
        Unregister(info.Id);
    }

    public static void SetEnabled(string id, bool on)
    {
        PluginInfo? info;
        lock (Lock) info = _plugins.FirstOrDefault(p => p.Id == id);
        if (info == null) return;
        info.Enabled = on;
        App.Config.DisabledPlugins.Remove(id);
        if (!on) App.Config.DisabledPlugins.Add(id);
        App.Config.Save();
        if (on) Start(info);
        else StopPlugin(info);
        Changed?.Invoke();
    }

    /// <summary>Док закрывается.</summary>
    public static void StopAll()
    {
        foreach (PluginInfo p in Plugins) StopPlugin(p);
    }

    /// <summary>
    /// Для встроенных плагинов: заменить набор команд, который меняется на ходу (например, свои фразы раскладок окон).
    /// key отличает этот набор от постоянных команд плагина.
    /// </summary>
    internal static void ReplaceCommands(string pluginId, string key, string[] phrases, Func<PluginCommandContext, Task<string?>> handler)
    {
        lock (Lock)
        {
            _commands.RemoveAll(c => c.PluginId == pluginId && c.Description == key);
            if (phrases.Length > 0) _commands.Add(new Cmd(pluginId, phrases, handler, key));
        }
    }

    private static void Unregister(string id)
    {
        lock (Lock)
        {
            _commands.RemoveAll(c => c.PluginId == id);
            _widgets.RemoveAll(w => w.PluginId == id);
            _tools.RemoveAll(t => t.PluginId == id);
            if (_plugins.FirstOrDefault(p => p.Id == id) is { } info) info.Phrases.Clear();
        }
    }

    // ---------- команды, виджеты, инструменты ----------

    /// <summary>Фраза подошла к команде плагина — выполнить. null — ни один плагин её не взял.</summary>
    public static async Task<string?> TryHandleAsync(string text)
    {
        List<Cmd> cmds;
        lock (Lock) cmds = _commands.ToList();
        if (cmds.Count == 0) return null;
        // точные фразы раньше шаблонов со «*»
        foreach (bool exact in new[] { true, false })
            foreach (Cmd c in cmds)
                foreach (string phrase in c.Phrases.Where(p => p.TrimEnd().EndsWith('*') != exact))
                {
                    string? rest = CommandMatcher.Match(phrase, text);
                    if (rest == null) continue;
                    try
                    {
                        string? answer = await c.Handler(new PluginCommandContext(CommandMatcher.Normalize(text), rest));
                        if (answer != null) return answer;
                    }
                    catch (Exception ex)
                    {
                        Log.Error(new InvalidOperationException($"Команда плагина {c.PluginId} упала", ex));
                        return "Плагин не справился с командой, сэр.";
                    }
                }
        return null;
    }

    /// <summary>Виджет плагина по виду «plugin:id:kind». null — плагина нет или он выключен.</summary>
    public static FrameworkElement? CreateWidget(string kind)
    {
        Widget? w;
        lock (Lock) w = _widgets.FirstOrDefault(x => $"plugin:{x.PluginId}:{x.Kind}" == kind);
        if (w == null) return null;
        try
        {
            return w.Create();
        }
        catch (Exception ex)
        {
            Log.Error(new InvalidOperationException($"Виджет плагина {w.PluginId} не создался", ex));
            return null;
        }
    }

    public static async Task<string> RunToolAsync(string name, JsonObject args)
    {
        PluginTool? tool;
        lock (Lock) tool = _tools.FirstOrDefault(t => t.Name == name);
        if (tool == null) return "Нет такого инструмента";
        var values = new Dictionary<string, string>();
        foreach (string key in tool.Parameters.Keys) values[key] = args[key]?.ToString() ?? "";
        try
        {
            return await tool.Run(values);
        }
        catch (Exception ex)
        {
            Log.Error(new InvalidOperationException($"Инструмент плагина {name} упал", ex));
            return "Инструмент плагина не сработал: " + ex.Message;
        }
    }

    // ---------- что плагин видит ----------

    private sealed class Host : IPluginHost
    {
        private readonly PluginInfo _info;

        public Host(PluginInfo info) => _info = info;

        public string DockVersion => typeof(App).Assembly.GetName().Version?.ToString(3) ?? "";
        public string AssistantName => WikarIsland.Services.AssistantName.Name;

        public string DataFolder
        {
            get
            {
                string safe = string.Concat(_info.Id.Select(c => Path.GetInvalidFileNameChars().Contains(c) ? '_' : c));
                string dir = Path.Combine(DataRoot, safe);
                Directory.CreateDirectory(dir);
                return dir;
            }
        }

        public void AddCommand(string[] phrases, Func<PluginCommandContext, Task<string?>> handler, string? description = null)
        {
            if (phrases.Length == 0) return;
            lock (Lock)
            {
                _commands.Add(new Cmd(_info.Id, phrases, handler, description));
                _info.Phrases.AddRange(phrases);
            }
        }

        public void AddWidget(string kind, string title, Func<FrameworkElement> create)
        {
            lock (Lock) _widgets.Add(new Widget(_info.Id, kind, title, create));
        }

        public void AddBrainTool(string name, string description, IReadOnlyDictionary<string, string> parameters,
            Func<IReadOnlyDictionary<string, string>, Task<string>> run)
        {
            if (!System.Text.RegularExpressions.Regex.IsMatch(name, "^[a-zA-Z0-9_-]{1,64}$"))
            {
                Services.Log.Write($"Плагин {_info.Id}: имя инструмента «{name}» — только латиница, цифры, _ и -");
                return;
            }
            lock (Lock) _tools.Add(new PluginTool(_info.Id, name, description, parameters, run));
        }

        public Task SayAsync(string text) => WikarIsland.App.Speech.SpeakAsync(text);

        public void Notify(string title, string text) =>
            WikarIsland.App.Pill.Dispatcher.BeginInvoke(() => WikarIsland.App.Pill.ShowNotification(new NotificationItem
            {
                AppName = _info.Name,
                Title = title,
                Body = text,
                Time = DateTime.Now,
            }));

        public Task<string> AskBrainAsync(string prompt) => WikarIsland.App.Assistant.AskBrainAsync(prompt);

        public void Log(string message) => Services.Log.Write($"[плагин {_info.Id}] {message}");
    }

    /// <summary>Свой контекст загрузки: зависимости плагина — из его папки, контракт и WPF — общие с Доком.</summary>
    private sealed class PluginLoadContext : AssemblyLoadContext
    {
        private readonly AssemblyDependencyResolver _resolver;
        private readonly string _dir;

        public PluginLoadContext(string mainDll) : base(Path.GetFileNameWithoutExtension(mainDll), isCollectible: false)
        {
            _resolver = new AssemblyDependencyResolver(mainDll);
            _dir = Path.GetDirectoryName(mainDll) ?? "";
        }

        protected override Assembly? Load(AssemblyName name)
        {
            // контракт плагинов обязан быть тем же экземпляром, что у Дока, — иначе ICapsulPlugin «не тот»
            if (name.Name == "CapsulDock.PluginApi") return null;
            if (Default.Assemblies.Any(a => a.GetName().Name == name.Name)) return null; // уже есть у Дока (WPF, System.*)
            string? path = _resolver.ResolveAssemblyToPath(name);
            if (path != null) return LoadFromAssemblyPath(path);
            // плагин скопировали без .deps.json — ищем библиотеку рядом
            string local = Path.Combine(_dir, name.Name + ".dll");
            return File.Exists(local) ? LoadFromAssemblyPath(local) : null;
        }

        protected override IntPtr LoadUnmanagedDll(string unmanagedDllName)
        {
            string? path = _resolver.ResolveUnmanagedDllToPath(unmanagedDllName);
            return path != null ? LoadUnmanagedDllFromPath(path) : IntPtr.Zero;
        }
    }
}
