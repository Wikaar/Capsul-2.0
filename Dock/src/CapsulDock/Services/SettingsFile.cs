using System;
using System.IO;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace CapsulDock.Services;

/// <summary>
/// Один файл настроек на весь Capsul Dock: блоки «Dock», «Capsul», «EWeLink» в одном JSON.
/// Чистая логика без WPF (её проверяют тесты): чтение, запись блока и перенос старых отдельных файлов.
/// Старый файл после переноса не удаляется, а переименовывается в «.bak» — это резервная копия.
/// </summary>
public sealed class SettingsFile
{
    public const int CurrentVersion = 1;

    private static readonly JsonSerializerOptions Indented = new() { WriteIndented = true };

    private readonly object _gate = new();
    private readonly JsonObject _root;

    public string Path { get; }

    /// <summary>Пока true, на диск ничего не пишется (идёт восстановление из копии).</summary>
    public Func<bool>? Frozen { get; set; }

    /// <summary>Журнал (в тестах — никуда).</summary>
    public Action<string>? Log { get; set; }

    private readonly string? _singleBlock;

    // A flat local profile keeps the Desktop JSON compatible and outside Dock backups.
    public SettingsFile(string path, string? singleBlock = null)
    {
        Path = path;
        _singleBlock = singleBlock;
        var data = Read(path);
        _root = singleBlock == null ? data : new JsonObject { [singleBlock] = data };
    }

    private JsonObject Read(string path)
    {
        try
        {
            if (File.Exists(path) && JsonNode.Parse(File.ReadAllText(path)) is JsonObject root) return root;
        }
        catch (Exception ex)
        {
            Log?.Invoke("общий файл настроек не прочитался: " + ex.Message);
            // повреждённый файл кладём рядом, чтобы его можно было достать руками
            try { File.Copy(path, path + ".broken", true); } catch { }
        }
        return new JsonObject();
    }

    /// <summary>Есть ли блок в общем файле.</summary>
    public bool Has(string block)
    {
        lock (_gate) return _root[block] is JsonObject;
    }

    /// <summary>
    /// JSON блока. Если рядом лежит старый отдельный файл (первый запуск новой версии или восстановили старую копию),
    /// блок берётся из него, сохраняется в общий файл, а старый файл переименовывается в «.bak».
    /// Нет ни того, ни другого — null.
    /// </summary>
    public string? Take(string block, string? legacyPath)
    {
        lock (_gate)
        {
            if (legacyPath != null && File.Exists(legacyPath))
            {
                try
                {
                    if (JsonNode.Parse(File.ReadAllText(legacyPath)) is JsonObject legacy)
                    {
                        _root[block] = legacy;
                        WriteLocked();
                        Log?.Invoke($"настройки «{block}» перенесены в общий файл из {legacyPath}");
                    }
                    else
                    {
                        Log?.Invoke($"старый файл {legacyPath} пустой — не переношу");
                    }
                }
                catch (Exception ex)
                {
                    Log?.Invoke($"старый файл {legacyPath} не прочитался: {ex.Message}");
                }
                Retire(legacyPath);
            }
            return _root[block] is JsonObject node ? node.ToJsonString() : null;
        }
    }

    /// <summary>Записать блок и сохранить файл целиком.</summary>
    public void Put(string block, JsonNode? value)
    {
        lock (_gate)
        {
            if (Frozen?.Invoke() == true) return;
            if (_singleBlock != null && (_singleBlock != block || value is not JsonObject))
                throw new ArgumentException("Expected a single profile object.", nameof(block));
            bool existed = _root.TryGetPropertyValue(block, out var previous);
            _root[block] = value;
            try { WriteLocked(); }
            catch
            {
                if (existed) _root[block] = previous;
                else _root.Remove(block);
                throw;
            }
        }
    }

    private void WriteLocked()
    {
        if (Frozen?.Invoke() == true) return;
        if (_singleBlock == null) _root["Version"] = CurrentVersion;
        Directory.CreateDirectory(System.IO.Path.GetDirectoryName(Path)!);
        string tmp = Path + ".tmp";
        var document = _singleBlock == null ? _root : _root[_singleBlock]!;
        File.WriteAllText(tmp, document.ToJsonString(Indented));
        File.Move(tmp, Path, true);
    }

    /// <summary>Старый файл → «.bak» (если «.bak» уже есть — с отметкой времени, первую копию не трогаем).</summary>
    private void Retire(string legacyPath)
    {
        try
        {
            string bak = legacyPath + ".bak";
            if (File.Exists(bak)) bak = legacyPath + $".bak-{DateTime.Now:yyyyMMdd-HHmmss}";
            File.Move(legacyPath, bak);
        }
        catch (Exception ex)
        {
            Log?.Invoke($"старый файл {legacyPath} не переименовался: {ex.Message}");
        }
    }
}
