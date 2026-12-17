using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using UnityEngine;

namespace OperatorRuPro
{
    public class SessionState
    {
        public int ConsecutiveCrashes { get; set; } = 0;
        public string LastGameVersion { get; set; } = "";
        public string LastCrashReport { get; set; } = "";
    }

    internal static class CrashGuard
    {
        private static string _lockPath;
        private static string _statePath;
        private static string _modDir;

        internal static bool IsSafeMode { get; private set; }
        internal static SessionState State { get; private set; } = new();
        internal static List<string> PatchWarnings { get; } = new();

        internal static void Initialize(string modDir)
        {
            _modDir = modDir;
            _lockPath = Path.Combine(modDir, "session.lock");
            _statePath = Path.Combine(modDir, "session_state.json");

            LoadState();

            if (File.Exists(_lockPath))
            {
                // Предыдущая сессия завершилась аварийно
                State.ConsecutiveCrashes++;
                State.LastCrashReport = WriteCrashReport();
                Plugin.Logger.LogWarning($"CrashGuard: зафиксирован вылет (#{State.ConsecutiveCrashes}). Отчёт: {State.LastCrashReport}");
            }
            else
            {
                State.ConsecutiveCrashes = 0;
            }

            if (State.ConsecutiveCrashes >= 2)
            {
                IsSafeMode = true;
                Plugin.Logger.LogWarning("CrashGuard: включён Safe Mode (2 вылета подряд). Harmony-патчи отключены.");
            }

            File.WriteAllText(_lockPath, DateTime.UtcNow.ToString("O"));
            SaveState();
        }

        internal static void MarkCleanExit()
        {
            try
            {
                if (File.Exists(_lockPath))
                    File.Delete(_lockPath);

                State.ConsecutiveCrashes = 0;
                SaveState();
            }
            catch { }
        }

        internal static void ResetSafeMode()
        {
            State.ConsecutiveCrashes = 0;
            IsSafeMode = false;
            SaveState();
        }

        private static string WriteCrashReport()
        {
            try
            {
                string logPath = Path.Combine(BepInEx.Paths.BepInExRootPath, "LogOutput.log");
                string[] lastLines = File.Exists(logPath)
                    ? File.ReadAllLines(logPath).TakeLast(50).ToArray()
                    : Array.Empty<string>();

                var report = new
                {
                    timestamp_utc = DateTime.UtcNow.ToString("O"),
                    mod_version = Plugin.PluginVersion,
                    game_version = Application.version,
                    consecutive_crashes = State.ConsecutiveCrashes,
                    log_tail = lastLines
                };

                string fileName = $"crash_{DateTime.UtcNow:yyyyMMdd_HHmmss}.json";
                string fullPath = Path.Combine(_modDir, fileName);
                File.WriteAllText(fullPath, JsonSerializer.Serialize(report, new JsonSerializerOptions { WriteIndented = true }));
                return fileName;
            }
            catch
            {
                return "";
            }
        }

        private static void LoadState()
        {
            try
            {
                if (File.Exists(_statePath))
                    State = JsonSerializer.Deserialize<SessionState>(File.ReadAllText(_statePath)) ?? new SessionState();
            }
            catch
            {
                State = new SessionState();
            }
        }

        internal static void SaveState()
        {
            try
            {
                File.WriteAllText(_statePath, JsonSerializer.Serialize(State, new JsonSerializerOptions { WriteIndented = true }));
            }
            catch { }
        }
    }
}
