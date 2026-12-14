using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.Json;
using Microsoft.Data.Sqlite;

namespace WikarIsland.Services.Habits;

/// <summary>
/// Журнал активности для привычек — SQLite в папке данных Дока (%AppData%\CapsulDock\habits.db), только на этом компьютере.
/// Пишутся только имена программ, короткие голосовые команды и время: без заголовков и содержимого окон, буфера обмена,
/// паролей и ключей. Записи старше 90 дней сворачиваются в статистику (таблица stats) и удаляются.
/// </summary>
public static class ActivityLog
{
    public const int KeepDays = 90;
    private static readonly object Lock = new();
    private static bool _ready;

    public static string FilePath =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "CapsulDock", "habits.db");

    private static SqliteConnection Open()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
        var c = new SqliteConnection($"Data Source={FilePath}");
        c.Open();
        if (!_ready)
        {
            Exec(c, """
                CREATE TABLE IF NOT EXISTS events (id INTEGER PRIMARY KEY AUTOINCREMENT, time TEXT NOT NULL, dow INTEGER NOT NULL,
                    kind TEXT NOT NULL, app TEXT NOT NULL, seconds REAL NOT NULL DEFAULT 0, prev TEXT NOT NULL DEFAULT '');
                CREATE INDEX IF NOT EXISTS events_time ON events(time);
                CREATE TABLE IF NOT EXISTS stats (dow INTEGER, slot INTEGER, kind TEXT, app TEXT, prev TEXT,
                    days INTEGER, count INTEGER, seconds REAL, PRIMARY KEY (dow, slot, kind, app, prev));
                CREATE TABLE IF NOT EXISTS names (app TEXT PRIMARY KEY, display TEXT NOT NULL);
                CREATE TABLE IF NOT EXISTS kv (key TEXT PRIMARY KEY, value TEXT NOT NULL);
                """);
            _ready = true;
        }
        return c;
    }

    private static void Exec(SqliteConnection c, string sql)
    {
        using SqliteCommand cmd = c.CreateCommand();
        cmd.CommandText = sql;
        cmd.ExecuteNonQuery();
    }

    /// <summary>Записать событие (если журнал включён). Ошибки базы не мешают работе Дока.</summary>
    public static void Add(ActivityEvent e)
    {
        if (App.Settings?.HabitsLog != true) return;
        string app = e.App.Trim();
        if (app.Length == 0 || app.Length > 80) return;
        lock (Lock)
        {
            try
            {
                using SqliteConnection c = Open();
                using SqliteCommand cmd = c.CreateCommand();
                cmd.CommandText = "INSERT INTO events (time, dow, kind, app, seconds, prev) VALUES ($t, $d, $k, $a, $s, $p)";
                cmd.Parameters.AddWithValue("$t", e.Time.ToString("s", CultureInfo.InvariantCulture));
                cmd.Parameters.AddWithValue("$d", HabitAnalyzer.Dow(e.Time));
                cmd.Parameters.AddWithValue("$k", e.Kind);
                cmd.Parameters.AddWithValue("$a", app);
                cmd.Parameters.AddWithValue("$s", Math.Round(e.Seconds));
                cmd.Parameters.AddWithValue("$p", e.Prev ?? "");
                cmd.ExecuteNonQuery();
            }
            catch (Exception ex)
            {
                App.LogError(ex);
            }
        }
    }

    /// <summary>Как показывать программу: «valheim» → «Valheim» (описание из exe, если есть).</summary>
    public static void SetDisplay(string app, string display)
    {
        if (app.Length == 0 || display.Length == 0) return;
        lock (Lock)
        {
            try
            {
                using SqliteConnection c = Open();
                using SqliteCommand cmd = c.CreateCommand();
                cmd.CommandText = "INSERT INTO names (app, display) VALUES ($a, $d) ON CONFLICT(app) DO UPDATE SET display = $d";
                cmd.Parameters.AddWithValue("$a", app.ToLowerInvariant());
                cmd.Parameters.AddWithValue("$d", display);
                cmd.ExecuteNonQuery();
            }
            catch (Exception ex)
            {
                App.LogError(ex);
            }
        }
    }

    public static Dictionary<string, string> Displays()
    {
        var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        lock (Lock)
        {
            try
            {
                using SqliteConnection c = Open();
                using SqliteCommand cmd = c.CreateCommand();
                cmd.CommandText = "SELECT app, display FROM names";
                using SqliteDataReader r = cmd.ExecuteReader();
                while (r.Read()) map[r.GetString(0)] = r.GetString(1);
            }
            catch (Exception ex)
            {
                App.LogError(ex);
            }
        }
        return map;
    }

    /// <summary>Свежие записи (за последние 90 дней).</summary>
    public static List<ActivityEvent> Recent()
    {
        var list = new List<ActivityEvent>();
        lock (Lock)
        {
            try
            {
                using SqliteConnection c = Open();
                using SqliteCommand cmd = c.CreateCommand();
                cmd.CommandText = "SELECT time, kind, app, seconds, prev FROM events WHERE time >= $from ORDER BY time";
                cmd.Parameters.AddWithValue("$from", DateTime.Today.AddDays(-KeepDays).ToString("s", CultureInfo.InvariantCulture));
                using SqliteDataReader r = cmd.ExecuteReader();
                while (r.Read())
                    list.Add(new ActivityEvent(DateTime.Parse(r.GetString(0), CultureInfo.InvariantCulture), r.GetString(1), r.GetString(2), r.GetDouble(3), r.GetString(4)));
            }
            catch (Exception ex)
            {
                App.LogError(ex);
            }
        }
        return list;
    }

    public static List<StatRow> Stats()
    {
        var list = new List<StatRow>();
        lock (Lock)
        {
            try
            {
                using SqliteConnection c = Open();
                using SqliteCommand cmd = c.CreateCommand();
                cmd.CommandText = "SELECT dow, slot, kind, app, prev, days, count, seconds FROM stats";
                using SqliteDataReader r = cmd.ExecuteReader();
                while (r.Read())
                    list.Add(new StatRow(r.GetInt32(0), r.GetInt32(1), r.GetString(2), r.GetString(3), r.GetString(4), r.GetInt32(5), r.GetInt32(6), r.GetDouble(7)));
            }
            catch (Exception ex)
            {
                App.LogError(ex);
            }
        }
        return list;
    }

    /// <summary>Записи старше 90 дней — целыми днями в статистику, сами записи удаляются.</summary>
    public static int RollupOld()
    {
        lock (Lock)
        {
            try
            {
                using SqliteConnection c = Open();
                string border = DateTime.Today.AddDays(-KeepDays).ToString("s", CultureInfo.InvariantCulture);
                var old = new List<ActivityEvent>();
                using (SqliteCommand cmd = c.CreateCommand())
                {
                    cmd.CommandText = "SELECT time, kind, app, seconds, prev FROM events WHERE time < $b";
                    cmd.Parameters.AddWithValue("$b", border);
                    using SqliteDataReader r = cmd.ExecuteReader();
                    while (r.Read())
                        old.Add(new ActivityEvent(DateTime.Parse(r.GetString(0), CultureInfo.InvariantCulture), r.GetString(1), r.GetString(2), r.GetDouble(3), r.GetString(4)));
                }
                if (old.Count == 0) return 0;
                using SqliteTransaction tx = c.BeginTransaction();
                foreach (StatRow s in HabitAnalyzer.Rollup(old))
                {
                    using SqliteCommand up = c.CreateCommand();
                    up.Transaction = tx;
                    up.CommandText = """
                        INSERT INTO stats (dow, slot, kind, app, prev, days, count, seconds) VALUES ($d, $sl, $k, $a, $p, $days, $n, $sec)
                        ON CONFLICT(dow, slot, kind, app, prev) DO UPDATE SET days = days + $days, count = count + $n, seconds = seconds + $sec
                        """;
                    up.Parameters.AddWithValue("$d", s.Dow);
                    up.Parameters.AddWithValue("$sl", s.Slot);
                    up.Parameters.AddWithValue("$k", s.Kind);
                    up.Parameters.AddWithValue("$a", s.App);
                    up.Parameters.AddWithValue("$p", s.Prev);
                    up.Parameters.AddWithValue("$days", s.Days);
                    up.Parameters.AddWithValue("$n", s.Count);
                    up.Parameters.AddWithValue("$sec", s.Seconds);
                    up.ExecuteNonQuery();
                }
                using (SqliteCommand del = c.CreateCommand())
                {
                    del.Transaction = tx;
                    del.CommandText = "DELETE FROM events WHERE time < $b";
                    del.Parameters.AddWithValue("$b", border);
                    del.ExecuteNonQuery();
                }
                tx.Commit();
                return old.Count;
            }
            catch (Exception ex)
            {
                App.LogError(ex);
                return 0;
            }
        }
    }

    /// <summary>Сколько записей в журнале (для настроек).</summary>
    public static long Count()
    {
        lock (Lock)
        {
            try
            {
                using SqliteConnection c = Open();
                using SqliteCommand cmd = c.CreateCommand();
                cmd.CommandText = "SELECT COUNT(*) FROM events";
                return (long)(cmd.ExecuteScalar() ?? 0L);
            }
            catch
            {
                return 0;
            }
        }
    }

    // ---------- привычки и их отказы: JSON в таблице kv ----------

    public static T? Get<T>(string key)
    {
        lock (Lock)
        {
            try
            {
                using SqliteConnection c = Open();
                using SqliteCommand cmd = c.CreateCommand();
                cmd.CommandText = "SELECT value FROM kv WHERE key = $k";
                cmd.Parameters.AddWithValue("$k", key);
                return cmd.ExecuteScalar() is string json ? JsonSerializer.Deserialize<T>(json) : default;
            }
            catch (Exception ex)
            {
                App.LogError(ex);
                return default;
            }
        }
    }

    public static void Set<T>(string key, T value)
    {
        lock (Lock)
        {
            try
            {
                using SqliteConnection c = Open();
                using SqliteCommand cmd = c.CreateCommand();
                cmd.CommandText = "INSERT INTO kv (key, value) VALUES ($k, $v) ON CONFLICT(key) DO UPDATE SET value = $v";
                cmd.Parameters.AddWithValue("$k", key);
                cmd.Parameters.AddWithValue("$v", JsonSerializer.Serialize(value));
                cmd.ExecuteNonQuery();
            }
            catch (Exception ex)
            {
                App.LogError(ex);
            }
        }
    }

    /// <summary>Полная очистка: журнал, статистика, найденные привычки и отказы.</summary>
    public static void Clear()
    {
        lock (Lock)
        {
            try
            {
                using SqliteConnection c = Open();
                Exec(c, "DELETE FROM events; DELETE FROM stats; DELETE FROM names; DELETE FROM kv; VACUUM;");
            }
            catch (Exception ex)
            {
                App.LogError(ex);
            }
        }
    }
}
