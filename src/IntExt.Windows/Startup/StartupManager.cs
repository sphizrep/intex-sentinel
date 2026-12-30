using System.Diagnostics;
using System.Runtime.Versioning;
using IntExt.Core.Ipc;
using IntExt.Core.Processes;
using IntExt.Core.Startup;
using Microsoft.Win32;

namespace IntExt.Windows.Startup;

/// <summary>
/// Programmi all'avvio dell'utente che ha installato l'app (il servizio gira come SYSTEM e legge il suo ramo del
/// registro in HKEY_USERS\&lt;SID&gt;) e di sistema. Disattivare non cancella nulla: come il Task Manager scrive il
/// segno "disattivato" in ...\Explorer\StartupApproved; per le attività pianificate usa Abilita/Disabilita.
/// </summary>
[SupportedOSPlatform("windows")]
public sealed class StartupManager(string userSid)
{
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string Run32Key = @"Software\WOW6432Node\Microsoft\Windows\CurrentVersion\Run";
    private const string ApprovedRoot = @"Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved";

    /// <summary>Sotto HKEY_USERS\&lt;SID&gt;_Classes (cioè HKCU\Software\Classes): avvio delle app dello Store.</summary>
    private const string PackagedRoot = @"Local Settings\Software\Microsoft\Windows\CurrentVersion\AppModel\SystemAppData";
    private const int TriggerBoot = 8, TriggerLogon = 9, ActionExec = 0, EnumHidden = 1;

    private static readonly IReadOnlyList<string> TrustedDirectories = ProtectedProcesses.DefaultTrustedDirectories(
        Environment.GetFolderPath(Environment.SpecialFolder.Windows),
        Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
        Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86),
        Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData));

    public StartupDto Read()
    {
        var entries = new List<StartupEntryDto>();
        var problems = new List<string>();
        using var machine = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64);
        using var user = Registry.Users.OpenSubKey(userSid);
        var vars = UserVariables(user);
        string Expand(string s) => CommandLine.Expand(s, vars, Environment.GetEnvironmentVariable);

        if (user is null) problems.Add(L.T("startup-manager.users-registry-branch-isnt-loaded-personal"));
        else ReadRun(user, RunKey, StartupLocation.RunUser, entries, Expand);
        ReadRun(machine, RunKey, StartupLocation.RunMachine, entries, Expand);
        ReadRun(machine, Run32Key, StartupLocation.RunMachine32, entries, Expand);

        if (UserStartupFolder(user, vars) is { } userFolder) ReadFolder(userFolder, StartupLocation.FolderUser, user, entries);
        ReadFolder(Environment.GetFolderPath(Environment.SpecialFolder.CommonStartup), StartupLocation.FolderCommon, machine, entries);

        try
        {
            ReadPackaged(entries);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            problems.Add(L.T("startup-manager.store-apps-that-run-at-startup", ex.Message));
        }

        try
        {
            ReadTasks(entries, Expand);
        }
        catch (Exception ex)
        {
            problems.Add(L.T("startup-manager.scheduled-tasks-cant-be-read", ex.Message));
        }
        return new StartupDto(DateTimeOffset.Now, entries, problems);
    }

    /// <summary>Attiva o disattiva una voce letta da <see cref="Read"/>. Null se riuscito, altrimenti il motivo.</summary>
    public string? SetEnabled(string id, bool enabled)
    {
        if (!StartupLocations.TryParseId(id, out var location, out var name)) return L.T("startup-manager.startup-item-not-valid");
        var entry = Read().Entries.FirstOrDefault(e => e.Id == id);
        if (entry is null) return L.T("startup-manager.startup-item-no-longer-exists-refresh");
        if (entry.ProtectedReason is { } reason) return reason;
        if (entry.Enabled == enabled) return null;

        if (location == StartupLocation.Task)
        {
            var slash = name.LastIndexOf('\\');
            var folder = slash <= 0 ? "\\" : name[..slash];
            dynamic scheduler = NewScheduler();
            var task = scheduler.GetFolder(folder).GetTask(name[(slash + 1)..]);
            task.Enabled = enabled;
            return null;
        }

        if (location == StartupLocation.Packaged)
        {
            using var classes = Registry.Users.OpenSubKey(userSid + "_Classes");
            using var task = classes?.OpenSubKey($@"{PackagedRoot}\{name}", writable: true);
            if (task is null) return L.T("startup-manager.startup-item-no-longer-exists-refresh");
            task.SetValue("State", PackagedStartup.ValueFor(enabled), RegistryValueKind.DWord);
            return task.GetValue("State") is int state && PackagedStartup.IsEnabled(state) == enabled
                ? null : L.T("startup-manager.windows-didnt-save-change-try-again");
        }

        var (subKey, isMachine) = StartupLocations.ApprovedKey(location)!.Value;
        using var root = isMachine
            ? RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64)
            : Registry.Users.OpenSubKey(userSid, writable: true);
        if (root is null) return L.T("startup-manager.users-registry-branch-isnt-loaded");
        using var key = root.CreateSubKey($@"{ApprovedRoot}\{subKey}", writable: true);
        key.SetValue(name, StartupApproved.Make(enabled, DateTimeOffset.Now), RegistryValueKind.Binary);
        // Rilettura: lo stato che vedrà il Task Manager deve essere quello chiesto.
        return StartupApproved.IsEnabled(key.GetValue(name) as byte[]) == enabled
            ? null : L.T("startup-manager.windows-didnt-save-change-try-again");
    }

    /// <summary>
    /// Dove sta il segno attivo/disattivato di una voce, per mostrarlo all'utente (es. per controllarlo con regedit).
    /// </summary>
    public static string? StateLocation(StartupLocation location, string name) => location switch
    {
        StartupLocation.Task => L.T("startup-manager.task-scheduler", name),
        StartupLocation.Packaged => L.T("startup-manager.hkcu-software-classes-value-state", PackagedRoot, name),
        _ => StartupLocations.ApprovedKey(location) is { } k
            ? L.T("startup-manager.value", k.Machine ? "HKLM" : "HKCU", ApprovedRoot, k.SubKey, name)
            : null,
    };

    private void ReadPackaged(List<StartupEntryDto> entries)
    {
        using var classes = Registry.Users.OpenSubKey(userSid + "_Classes");
        using var root = classes?.OpenSubKey(PackagedRoot);
        if (root is null) return;
        foreach (var package in root.GetSubKeyNames())
        {
            using var packageKey = root.OpenSubKey(package);
            if (packageKey is null) continue;
            foreach (var taskName in packageKey.GetSubKeyNames())
            {
                using var task = packageKey.OpenSubKey(taskName);
                // Solo le attività di avvio hanno il valore State (le altre sottochiavi sono dati dell'app).
                if (task?.GetValue("State") is not int state || task.GetValueKind("State") != RegistryValueKind.DWord) continue;
                var name = $@"{package}\{taskName}";
                var entry = Make(StartupLocation.Packaged, name, L.T("startup-manager.store-app-task", package, taskName), null,
                    PackagedStartup.IsEnabled(state)) with { Trigger = L.T("startup-manager.at-sign-in-store-app") };
                if (PackagedStartup.IsPolicy(state))
                    entry = entry with { ProtectedReason = L.T("startup-manager.windows-or-organisation-policy-decides-whether") };
                entries.Add(entry);
            }
        }
    }

    // ---------------- Lettura ----------------

    private static void ReadRun(RegistryKey root, string path, StartupLocation location, List<StartupEntryDto> entries, Func<string, string> expand)
    {
        using var key = root.OpenSubKey(path);
        if (key is null) return;
        using var approved = root.OpenSubKey($@"{ApprovedRoot}\{StartupLocations.ApprovedKey(location)!.Value.SubKey}");
        foreach (var name in key.GetValueNames())
        {
            if (name.Length == 0) continue; // valore "(Predefinito)"
            var command = key.GetValue(name, null, RegistryValueOptions.DoNotExpandEnvironmentNames)?.ToString() ?? "";
            var flag = approved?.GetValue(name) as byte[];
            entries.Add(Make(location, name, command, CommandLine.ExecutablePath(command, expand), StartupApproved.IsEnabled(flag))
                with { DisabledSince = StartupApproved.DisabledSince(flag) });
        }
    }

    private static void ReadFolder(string? folder, StartupLocation location, RegistryKey? approvedRoot, List<StartupEntryDto> entries)
    {
        // Una cartella di avvio spostata su un percorso di rete non si apre dal servizio (vedi CommandLine.IsNetworkOrDevicePath).
        if (string.IsNullOrEmpty(folder) || CommandLine.IsNetworkOrDevicePath(folder) || !Directory.Exists(folder)) return;
        using var approved = approvedRoot?.OpenSubKey($@"{ApprovedRoot}\StartupFolder");
        foreach (var file in Directory.EnumerateFiles(folder))
        {
            var fileName = Path.GetFileName(file);
            if (fileName.Equals("desktop.ini", StringComparison.OrdinalIgnoreCase)) continue;
            var target = file.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase) ? ShortcutTarget(file) : file;
            var flag = approved?.GetValue(fileName) as byte[];
            entries.Add(Make(location, fileName, target is null ? file : $"{file}  →  {target}", target ?? file, StartupApproved.IsEnabled(flag))
                with { DisabledSince = StartupApproved.DisabledSince(flag) });
        }
    }

    private static void ReadTasks(List<StartupEntryDto> entries, Func<string, string> expand)
    {
        dynamic scheduler = NewScheduler();
        var folders = new Stack<dynamic>();
        folders.Push(scheduler.GetFolder("\\"));
        while (folders.TryPop(out var folder))
        {
            dynamic subFolders, tasks;
            try
            {
                subFolders = folder.GetFolders(0);
                tasks = folder.GetTasks(EnumHidden);
            }
            catch (Exception)
            {
                continue; // cartella senza permessi di lettura: si salta
            }
            foreach (var sub in subFolders) folders.Push(sub);
            foreach (var task in tasks)
            {
                try
                {
                    AddTask(task, entries, expand);
                }
                catch (Exception)
                {
                    // Un'attività illeggibile (definizione corrotta o senza permessi) non ferma le altre.
                }
            }
        }
    }

    private static void AddTask(dynamic task, List<StartupEntryDto> entries, Func<string, string> expand)
    {
        var definition = task.Definition;
        var triggers = new List<string>();
        foreach (var trigger in definition.Triggers)
        {
            if (!(bool)trigger.Enabled) continue;
            var type = (int)trigger.Type;
            if (type == TriggerLogon)
            {
                var who = (string?)trigger.UserId;
                triggers.Add(string.IsNullOrEmpty(who) ? L.T("startup-manager.when-any-user-signs-in") : L.T("startup-manager.when-signs-in", who));
            }
            else if (type == TriggerBoot)
            {
                triggers.Add(L.T("startup-manager.when-pc-starts"));
            }
        }
        if (triggers.Count == 0) return;

        string command = "", path = "";
        foreach (var action in definition.Actions)
        {
            if ((int)action.Type != ActionExec) continue;
            path = (string?)action.Path ?? "";
            var args = (string?)action.Arguments;
            command = string.IsNullOrEmpty(args) ? path : $"{path} {args}";
            break;
        }
        var taskPath = (string)task.Path;
        var exe = CommandLine.ExecutablePath(path.Contains(' ') && !path.StartsWith('"') ? $"\"{path}\"" : path, expand);
        entries.Add(Make(StartupLocation.Task, taskPath, command.Length == 0 ? L.T("startup-manager.action-cant-be-run-directly-e") : command, exe, (bool)task.Enabled)
            with { Trigger = string.Join(", ", triggers.Distinct()), IsWindows = ProtectedStartup.IsWindowsTask(taskPath) });
    }

    private static StartupEntryDto Make(StartupLocation location, string name, string command, string? path, bool enabled)
    {
        // I percorsi di rete non si aprono (vedi CommandLine.IsNetworkOrDevicePath): non si sa se il file esiste.
        var remote = CommandLine.IsNetworkOrDevicePath(path);
        var exists = path is not null && !remote && File.Exists(path);
        string? publisher = null;
        if (exists)
        {
            try
            {
                publisher = FileVersionInfo.GetVersionInfo(path!).CompanyName?.Trim() is { Length: > 0 } c ? c : null;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
            }
        }
        return new StartupEntryDto(StartupLocations.MakeId(location, name), location, name, command, path, enabled)
        {
            FileExists = path is null || remote || exists,
            StateLocation = StateLocation(location, name),
            Publisher = publisher,
            ProtectedReason = ProtectedStartup.Reason(location, name, path, TrustedDirectories),
        };
    }

    // ---------------- Utente ----------------

    /// <summary>Variabili come APPDATA e USERPROFILE dell'utente (il servizio, come SYSTEM, avrebbe le sue).</summary>
    private static Dictionary<string, string> UserVariables(RegistryKey? user)
    {
        var vars = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (user is null) return vars;
        foreach (var path in new[] { "Volatile Environment", "Environment" })
        {
            using var key = user.OpenSubKey(path);
            if (key is null) continue;
            foreach (var name in key.GetValueNames())
            {
                if (name.Length == 0 || vars.ContainsKey(name)) continue;
                if (key.GetValue(name)?.ToString() is { Length: > 0 } value) vars[name] = value;
            }
        }
        // TEMP e TMP dell'utente usano %USERPROFILE%: espandili con le variabili appena lette.
        foreach (var name in vars.Keys.ToList())
            vars[name] = CommandLine.Expand(vars[name], vars.Where(kv => kv.Key != name).ToDictionary(kv => kv.Key, kv => kv.Value, StringComparer.OrdinalIgnoreCase),
                Environment.GetEnvironmentVariable);
        return vars;
    }

    private static string? UserStartupFolder(RegistryKey? user, Dictionary<string, string> vars)
    {
        if (user is null) return null;
        using var shell = user.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Explorer\User Shell Folders");
        if (shell?.GetValue("Startup", null, RegistryValueOptions.DoNotExpandEnvironmentNames) is string raw)
            return CommandLine.Expand(raw, vars, Environment.GetEnvironmentVariable);
        return vars.TryGetValue("APPDATA", out var appData)
            ? Path.Combine(appData, @"Microsoft\Windows\Start Menu\Programs\Startup")
            : null;
    }

    // ---------------- COM ----------------

    private static dynamic NewScheduler()
    {
        var type = Type.GetTypeFromProgID("Schedule.Service") ?? throw new InvalidOperationException(L.T("startup-manager.task-scheduler-not-available"));
        dynamic scheduler = Activator.CreateInstance(type)!;
        scheduler.Connect();
        return scheduler;
    }

    private static string? ShortcutTarget(string lnk)
    {
        try
        {
            var type = Type.GetTypeFromProgID("WScript.Shell");
            if (type is null) return null;
            dynamic shell = Activator.CreateInstance(type)!;
            var shortcut = shell.CreateShortcut(lnk);
            var target = (string?)shortcut.TargetPath;
            return string.IsNullOrEmpty(target) ? null : target;
        }
        catch (Exception)
        {
            return null;
        }
    }
}
