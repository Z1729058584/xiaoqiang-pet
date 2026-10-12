using System.IO;
using System.Text.Json;
using Microsoft.Data.Sqlite;
using XiaoQiangPet.Models;

namespace XiaoQiangPet.Services;

public sealed class PlanStore
{
    public string DatabasePath { get; }
    public PlanStore(string? directory = null)
    {
        directory ??= Environment.GetEnvironmentVariable("XIAOQIANG_DATA_DIR") ??
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "XiaoQiangPet");
        DatabasePath = Path.Combine(directory, "plans", "plans.db");
    }

    private SqliteConnection Open()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(DatabasePath)!);
        var connection = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = DatabasePath, DefaultTimeout = 5, Pooling = false }.ToString());
        try
        {
            connection.Open();
            using var command = connection.CreateCommand();
            command.CommandText = """
                PRAGMA journal_mode=WAL;
                CREATE TABLE IF NOT EXISTS plan_schema(version INTEGER NOT NULL);
                INSERT INTO plan_schema SELECT 1 WHERE NOT EXISTS(SELECT 1 FROM plan_schema);
                CREATE TABLE IF NOT EXISTS plans(id TEXT PRIMARY KEY, payload TEXT NOT NULL);
                CREATE TABLE IF NOT EXISTS entries(id TEXT PRIMARY KEY, plan_id TEXT NOT NULL, payload TEXT NOT NULL);
                CREATE INDEX IF NOT EXISTS entries_plan ON entries(plan_id);
                CREATE TABLE IF NOT EXISTS logs(id INTEGER PRIMARY KEY AUTOINCREMENT, entry_id TEXT NOT NULL, payload TEXT NOT NULL);
                """;
            command.ExecuteNonQuery();
            command.CommandText = "SELECT version FROM plan_schema";
            if (Convert.ToInt32(command.ExecuteScalar()) != 1) throw new InvalidDataException("计划数据库版本不兼容，请使用对应新版；原数据未重置。");
            return connection;
        }
        catch { connection.Dispose(); throw; }
    }

    private static SqliteCommand Command(SqliteConnection db, SqliteTransaction tx, string sql, params (string, object?)[] values)
    {
        var command = db.CreateCommand(); command.Transaction = tx; command.CommandText = sql;
        foreach (var (name, value) in values) command.Parameters.AddWithValue(name, value ?? DBNull.Value);
        return command;
    }
    private static List<T> Read<T>(SqliteConnection db, SqliteTransaction tx, string table)
    {
        using var cmd = Command(db, tx, $"SELECT payload FROM {table}");
        using var reader = cmd.ExecuteReader();
        var result = new List<T>();
        while (reader.Read()) result.Add(JsonSerializer.Deserialize<T>(reader.GetString(0)) ?? throw new InvalidDataException("计划数据不完整，未自动重置。"));
        return result;
    }
    private static void SaveTemplate(SqliteConnection db, SqliteTransaction tx, PlanTemplate plan)
    {
        using var cmd = Command(db, tx, "INSERT INTO plans VALUES($id,$json) ON CONFLICT(id) DO UPDATE SET payload=$json", ("$id", plan.Id), ("$json", JsonSerializer.Serialize(plan)));
        cmd.ExecuteNonQuery();
    }
    private static void SaveEntry(SqliteConnection db, SqliteTransaction tx, PlanEntry entry)
    {
        using var cmd = Command(db, tx, "INSERT INTO entries VALUES($id,$plan,$json) ON CONFLICT(id) DO UPDATE SET payload=$json", ("$id", entry.Id), ("$plan", entry.PlanId), ("$json", JsonSerializer.Serialize(entry)));
        cmd.ExecuteNonQuery();
    }
    private static void Log(SqliteConnection db, SqliteTransaction tx, string entry, string action, string note)
    {
        using var cmd = Command(db, tx, "INSERT INTO logs(entry_id,payload) VALUES($id,$json)", ("$id", entry), ("$json", JsonSerializer.Serialize(new PlanLog(entry, action, note, DateTimeOffset.UtcNow))));
        cmd.ExecuteNonQuery();
    }
    public static void Validate(PlanDraft draft)
    {
        if (string.IsNullOrWhiteSpace(draft.Title) || draft.Title.Length > 200) throw new InvalidDataException("计划名称需为 1–200 字。");
        if (draft.Start.Year < 2020 || draft.Start.Year > 2100) throw new InvalidDataException("日期需在 2020–2100 年内。");
        if (draft.Minutes is < 1 or > 1440) throw new InvalidDataException("预计时长需为 1–1440 分钟。");
        if (draft.Steps.Length > 30 || draft.Steps.Any(s => string.IsNullOrWhiteSpace(s) || s.Length > 300)) throw new InvalidDataException("最多 30 个步骤，每步 1–300 字。");
    }
    public string Create(PlanDraft draft)
    {
        Validate(draft);
        using var db = Open(); using var tx = db.BeginTransaction();
        var id = Guid.NewGuid().ToString("N");
        var plan = new PlanTemplate(id, draft, draft.Start.Date);
        SaveTemplate(db, tx, plan);
        InsertOccurrence(db, tx, plan, draft.Start.Date);
        tx.Commit(); return id;
    }
    private static void InsertOccurrence(SqliteConnection db, SqliteTransaction tx, PlanTemplate plan, DateTime day)
    {
        var due = day.Date + plan.Draft.Start.TimeOfDay;
        var entry = new PlanEntry(plan.Id + ":" + day.ToString("yyyy-MM-dd"), plan.Id, plan.Draft.Title.Trim(), due, "pending", plan.Draft.Minutes,
            plan.Draft.Steps.Select(s => new PlanStep(s.Trim())).ToArray(), plan.Draft.Remind, plan.Draft.Remind ? due : null);
        SaveEntry(db, tx, entry); Log(db, tx, entry.Id, "建立", "已确认计划，等待执行");
    }
    private static void Materialize(SqliteConnection db, SqliteTransaction tx, DateTime now)
    {
        foreach (var plan in Read<PlanTemplate>(db, tx, "plans").Where(p => p.Draft.Daily && !p.Archived && p.GeneratedThrough.Date < now.Date))
        {
            // Persist each calendar day's instance, including missed days; never overwrite yesterday.
            for (var day = plan.GeneratedThrough.Date.AddDays(1); day <= now.Date; day = day.AddDays(1)) InsertOccurrence(db, tx, plan, day);
            SaveTemplate(db, tx, plan with { GeneratedThrough = now.Date });
        }
    }
    public IReadOnlyList<PlanEntry> List(DateTime now)
    {
        using var db = Open(); using var tx = db.BeginTransaction();
        Materialize(db, tx, now);
        var items = Read<PlanEntry>(db, tx, "entries").OrderBy(e => e.Due).ToArray();
        tx.Commit(); return items;
    }
    public IReadOnlyList<PlanLog> History(string id)
    {
        using var db = Open(); using var tx = db.BeginTransaction();
        using var cmd = Command(db, tx, "SELECT payload FROM logs WHERE entry_id=$id ORDER BY id", ("$id", id));
        using var reader = cmd.ExecuteReader(); var result = new List<PlanLog>();
        while (reader.Read()) result.Add(JsonSerializer.Deserialize<PlanLog>(reader.GetString(0))!);
        return result;
    }
    public void Change(string id, int revision, string action, string note, DateTime now, DateTime? due = null, int step = -1)
    {
        if (note.Length > 2000) throw new InvalidDataException("执行备注最多 2000 字。");
        using var db = Open(); using var tx = db.BeginTransaction();
        using var cmd = Command(db, tx, "SELECT payload FROM entries WHERE id=$id", ("$id", id));
        var json = cmd.ExecuteScalar() as string ?? throw new InvalidDataException("计划不存在。");
        var entry = JsonSerializer.Deserialize<PlanEntry>(json)!;
        if (entry.Revision != revision) throw new InvalidOperationException("计划已被其他窗口更新，请刷新后重试。");
        var terminal = entry.Status is "done" or "skipped";
        if (terminal && action != "note") throw new InvalidOperationException("已结束的记录不能继续执行，请新建计划。");
        var changed = action switch
        {
            "start" when entry.Status is "pending" or "paused" => entry with { Status = "running", NextReminder = null },
            "pause" when entry.Status == "running" => entry with { Status = "paused" },
            "complete" when entry.Steps.All(s => s.Done) => entry with { Status = "done", NextReminder = null },
            "skip" => entry with { Status = "skipped", NextReminder = null },
            "snooze" => entry with { NextReminder = now.AddMinutes(15), Remind = true },
            "postpone" when due.HasValue && due.Value > now && due.Value.Year <= 2100 => entry with { Due = due.Value, NextReminder = entry.Remind ? due.Value : null },
            "step" when step >= 0 && step < entry.Steps.Length => entry with { Steps = entry.Steps.Select((s, i) => i == step ? s with { Done = !s.Done } : s).ToArray() },
            "note" when !string.IsNullOrWhiteSpace(note) => entry,
            _ => throw new InvalidOperationException("操作不适用于当前状态；完成前请确认所有步骤。")
        };
        SaveEntry(db, tx, changed with { Revision = entry.Revision + 1 });
        var label = action switch { "start" => "开始", "pause" => "暂停", "complete" => "确认完成", "skip" => "跳过本次", "snooze" => "稍后提醒", "postpone" => "延期", "step" => "步骤确认", _ => "备注" };
        Log(db, tx, id, label, action == "postpone" ? $"{entry.Due:yyyy-MM-dd HH:mm} → {changed.Due:yyyy-MM-dd HH:mm} {note}" : action == "step" ? $"{changed.Steps[step].Title}：{(changed.Steps[step].Done ? "完成" : "未完成")} {note}" : note);
        tx.Commit();
    }
    public void Archive(string planId, DateTime now)
    {
        using var db = Open(); using var tx = db.BeginTransaction();
        Materialize(db, tx, now);
        var plan = Read<PlanTemplate>(db, tx, "plans").Single(p => p.Id == planId);
        SaveTemplate(db, tx, plan with { Archived = true });
        foreach (var entry in Read<PlanEntry>(db, tx, "entries").Where(e => e.PlanId == planId))
        {
            // Stopping recurrence retains every existing occurrence, including overdue work.
            Log(db, tx, entry.Id, "停止重复", "现有记录保留，不再生成每日任务");
        }
        tx.Commit();
    }
    public IReadOnlyList<PlanEntry> ClaimReminders(DateTime now)
    {
        using var db = Open(); using var tx = db.BeginTransaction(); Materialize(db, tx, now);
        var due = Read<PlanEntry>(db, tx, "entries").Where(e => e.Status is not ("done" or "skipped") && e.Remind && e.NextReminder <= now).ToArray();
        foreach (var entry in due)
        {
            SaveEntry(db, tx, entry with { NextReminder = null });
            Log(db, tx, entry.Id, "提醒已调度", "已提交本机提醒，不代表用户已看到或任务已完成");
        }
        tx.Commit(); return due;
    }
    public void Backup(string destination)
    {
        if (File.Exists(destination)) throw new IOException("备份文件已存在，请换一个文件名。");
        using var db = Open();
        using (new FileStream(destination, FileMode.CreateNew, FileAccess.Write)) { }
        using var backup = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = destination, Pooling = false }.ToString());
        backup.Open(); db.BackupDatabase(backup);
    }
    public void Export(string destination, DateTime now)
    {
        using var db = Open(); using var tx = db.BeginTransaction(); Materialize(db, tx, now);
        var snapshot = new { SchemaVersion = 1, ExportedAt = DateTimeOffset.UtcNow, Plans = Read<PlanTemplate>(db, tx, "plans"), Entries = Read<PlanEntry>(db, tx, "entries"), Logs = Read<PlanLog>(db, tx, "logs") };
        using var output = new FileStream(destination, FileMode.CreateNew, FileAccess.Write);
        JsonSerializer.Serialize(output, snapshot, new JsonSerializerOptions { WriteIndented = true });
        tx.Commit();
    }
}
