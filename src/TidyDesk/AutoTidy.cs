using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security;
using System.Text;

namespace TidyDesk;

/// <summary>Otomatik toplamaların kısa kaydı: panelde "son otomatik toplama" ve hatalar için.</summary>
public static class AutoLog
{
    private const int MaxLines = 200;

    public sealed class Entry
    {
        public DateTime When { get; set; }
        public string LocationId { get; set; }
        public int Moved { get; set; }
        public int Failed { get; set; }
        public string Error { get; set; }
    }

    private static string FileIn(string dataDir) => Path.Combine(dataDir, "auto.log");

    public static void Write(string dataDir, string locationId, int moved, int failed, string error)
    {
        try
        {
            Directory.CreateDirectory(dataDir);
            var file = FileIn(dataDir);
            var line = string.Join("|", DateTime.Now.ToString("o", CultureInfo.InvariantCulture), locationId,
                                   moved.ToString(CultureInfo.InvariantCulture), failed.ToString(CultureInfo.InvariantCulture),
                                   (error ?? "").Replace('|', '/').Replace('\r', ' ').Replace('\n', ' '));
            var lines = File.Exists(file) ? File.ReadAllLines(file).ToList() : new List<string>();
            lines.Add(line);
            File.WriteAllLines(file, lines.Skip(Math.Max(0, lines.Count - MaxLines)));
        }
        catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) { }
    }

    /// <summary>Verilen konumun son otomatik toplaması (yoksa null).</summary>
    public static Entry Last(string dataDir, string locationId)
    {
        try
        {
            var file = FileIn(dataDir);
            if (!File.Exists(file))
                return null;
            return File.ReadAllLines(file).Reverse().Select(Parse)
                       .FirstOrDefault(e => e != null && string.Equals(e.LocationId, locationId, StringComparison.OrdinalIgnoreCase));
        }
        catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) { return null; }
    }

    private static Entry Parse(string line)
    {
        var p = line.Split('|');
        if (p.Length < 5 || !DateTime.TryParse(p[0], CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var when))
            return null;
        int.TryParse(p[2], NumberStyles.Integer, CultureInfo.InvariantCulture, out var moved);
        int.TryParse(p[3], NumberStyles.Integer, CultureInfo.InvariantCulture, out var failed);
        return new Entry { When = when, LocationId = p[1], Moved = moved, Failed = failed, Error = p[4] };
    }
}

/// <summary>
/// Otomatik toplamaları Windows Görev Zamanlayıcısı'na kaydeder. Arka planda çalışan bir TidyDesk yoktur:
/// zamanı gelince Windows "TidyDesk.exe auto &lt;konum&gt;" komutunu çalıştırır, o da toplayıp kapanır.
/// Görevler "\TidyDesk\" klasöründe durur ve yalnızca kullanıcı oturum açmışken çalışır.
/// </summary>
public static class AutoScheduler
{
    private const string TaskFolder = "KozyDesk";

    public static string TaskName(string locationId) => $@"{TaskFolder}\Auto {locationId}";

    /// <summary>
    /// Görevleri ayarlarla eşitler: açık zamanlamalar kaydedilir/güncellenir, kapananlar silinir.
    /// Değişmeyen görevlere dokunulmaz. Kayıtlı görevlerin listesi <c>tasks.txt</c>'de tutulur.
    /// </summary>
    /// <returns>Kaydedilemeyen konumlar ve nedenleri.</returns>
    public static List<(string LocationId, string Error)> Sync(IEnumerable<(string LocationId, Schedule Schedule)> wanted,
                                                                string exe, string dataDir)
    {
        var errors = new List<(string, string)>();
        var stateFile = Path.Combine(dataDir, "tasks.txt");
        var registered = ReadState(stateFile);
        var next = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        foreach (var (id, schedule) in wanted.Where(w => w.Schedule.IsOn))
        {
            var xml = BuildXml(schedule, exe, id, DateTime.Today);
            var signature = Signature(schedule, exe);
            if (registered.TryGetValue(id, out var old) && old == signature)
            {
                next[id] = signature; // değişmedi
                continue;
            }
            var error = Create(TaskName(id), xml);
            if (error == null)
                next[id] = signature;
            else
                errors.Add((id, error));
        }

        foreach (var id in registered.Keys.Where(id => !next.ContainsKey(id)))
            if (!errors.Any(e => e.Item1 == id))
                Delete(TaskName(id));

        try
        {
            Directory.CreateDirectory(dataDir);
            SafeFile.WriteAllLines(stateFile, next.Select(p => p.Key + "|" + p.Value));
        }
        catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) { }
        return errors;
    }

    /// <summary>Bütün TidyDesk görevlerini siler (ör. kaldırırken).</summary>
    public static void RemoveAll(string dataDir)
    {
        var stateFile = Path.Combine(dataDir, "tasks.txt");
        foreach (var id in ReadState(stateFile).Keys)
            Delete(TaskName(id));
        try { File.Delete(stateFile); } catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) { }
    }

    internal static string Signature(Schedule s, string exe) =>
        string.Join(";", s.Serialize("x"), exe, "v1");

    /// <summary>Görev Zamanlayıcısı XML'i. Saati kaçırılan görev (bilgisayar kapalıydı) açılınca hemen çalışır.</summary>
    internal static string BuildXml(Schedule schedule, string exe, string locationId, DateTime today)
    {
        var user = SecurityElement.Escape(Environment.UserDomainName + "\\" + Environment.UserName);
        string trigger;
        if (schedule.Mode == ScheduleMode.AtLogon)
        {
            // Masaüstü ve Dosya Gezgini tamamen açılsın diye biraz beklenir.
            trigger = $"<LogonTrigger><Enabled>true</Enabled><UserId>{user}</UserId><Delay>PT2M</Delay></LogonTrigger>";
        }
        else
        {
            var start = today.Date + schedule.Time;
            trigger = "<CalendarTrigger>"
                    + $"<StartBoundary>{start.ToString("yyyy-MM-dd'T'HH:mm:ss", CultureInfo.InvariantCulture)}</StartBoundary>"
                    + "<Enabled>true</Enabled>"
                    + $"<ScheduleByDay><DaysInterval>{schedule.Days.ToString(CultureInfo.InvariantCulture)}</DaysInterval></ScheduleByDay>"
                    + "</CalendarTrigger>";
        }

        return "<?xml version=\"1.0\" encoding=\"UTF-16\"?>\n"
             + "<Task version=\"1.2\" xmlns=\"http://schemas.microsoft.com/windows/2004/02/mit/task\">"
             + $"<RegistrationInfo><Author>Kozy Desk</Author><Description>{SecurityElement.Escape(Strings.TaskDescription)}</Description></RegistrationInfo>"
             + $"<Triggers>{trigger}</Triggers>"
             + $"<Principals><Principal id=\"Author\"><UserId>{user}</UserId><LogonType>InteractiveToken</LogonType>"
             + "<RunLevel>LeastPrivilege</RunLevel></Principal></Principals>"
             + "<Settings><MultipleInstancesPolicy>IgnoreNew</MultipleInstancesPolicy>"
             + "<DisallowStartIfOnBatteries>false</DisallowStartIfOnBatteries><StopIfGoingOnBatteries>false</StopIfGoingOnBatteries>"
             + "<StartWhenAvailable>true</StartWhenAvailable><RunOnlyIfNetworkAvailable>false</RunOnlyIfNetworkAvailable>"
             + "<IdleSettings><StopOnIdleEnd>false</StopOnIdleEnd><RestartOnIdle>false</RestartOnIdle></IdleSettings>"
             + "<AllowStartOnDemand>true</AllowStartOnDemand><Enabled>true</Enabled><Hidden>false</Hidden>"
             + "<ExecutionTimeLimit>PT10M</ExecutionTimeLimit><Priority>7</Priority></Settings>"
             + "<Actions Context=\"Author\"><Exec>"
             + $"<Command>\"{SecurityElement.Escape(exe)}\"</Command>"
             + $"<Arguments>auto {SecurityElement.Escape(locationId)}</Arguments>"
             + "</Exec></Actions></Task>";
    }

    private static Dictionary<string, string> ReadState(string file)
    {
        var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        try
        {
            if (File.Exists(file))
                foreach (var line in File.ReadAllLines(file))
                {
                    var bar = line.IndexOf('|');
                    if (bar > 0)
                        map[line.Substring(0, bar)] = line.Substring(bar + 1);
                }
        }
        catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) { }
        return map;
    }

    private static string Create(string name, string xml)
    {
        var file = Path.Combine(Path.GetTempPath(), "KozyDesk-task-" + Guid.NewGuid().ToString("N") + ".xml");
        try
        {
            File.WriteAllText(file, xml, Encoding.Unicode);
            return RunSchtasks($"/Create /TN \"{name}\" /XML \"{file}\" /F");
        }
        catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) { return ex.Message; }
        finally
        {
            try { File.Delete(file); } catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) { }
        }
    }

    private static void Delete(string name) => RunSchtasks($"/Delete /TN \"{name}\" /F");

    internal static bool Exists(string locationId) => RunSchtasks($"/Query /TN \"{TaskName(locationId)}\"") == null;

    /// <returns>Hata yoksa null, varsa schtasks'in mesajı.</returns>
    private static string RunSchtasks(string arguments)
    {
        try
        {
            var info = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "schtasks.exe"), arguments)
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardError = true,
                RedirectStandardOutput = true,
            };
            using var process = Process.Start(info);
            var error = process.StandardError.ReadToEnd();
            process.StandardOutput.ReadToEnd();
            process.WaitForExit(15000);
            return process.ExitCode == 0 ? null : (error.Trim().Length > 0 ? error.Trim() : "schtasks " + process.ExitCode);
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception || ex is InvalidOperationException)
        {
            return ex.Message;
        }
    }
}
