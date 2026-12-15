using System;
using System.IO;
using System.Text;
using BepInEx;
using BepInEx.Logging;
using HarmonyLib;
using ScheduleOne.UI.MainMenu;

namespace ScheduleOneVR
{
    internal static class TransitionLog
    {
        static ManualLogSource log;
        static bool warned, backupFailed;
        internal static void Install(ManualLogSource source, Harmony harmony)
        {
            log = source;
            try
            {
                var load = AccessTools.Method(typeof(ContinueScreen), "LoadGame", new[] { typeof(int) });
                if (load == null) throw new MissingMethodException("ContinueScreen.LoadGame");
                harmony.Patch(load, prefix: new HarmonyMethod(typeof(TransitionLog), nameof(BeforeContinue)));
            }
            catch (Exception e) { log.LogWarning("Continue checkpoint unavailable: " + e.Message); }
        }

        static void BeforeContinue() => Mark("Continue requested");

        internal static void Mark(string message)
        {
            if (log == null) return;
            string line = "[Transition] " + message;
            // A separate write-through record survives builds that buffer their listeners.
            if (!backupFailed)
            {
                try
                {
                    byte[] data = Encoding.UTF8.GetBytes(DateTime.UtcNow.ToString("O") + " " + line + Environment.NewLine);
                    using var file = new FileStream(Path.Combine(Paths.BepInExRootPath, "ScheduleOneVR-transition.log"),
                        FileMode.Append, FileAccess.Write, FileShare.ReadWrite, 4096, FileOptions.WriteThrough);
                    file.Write(data, 0, data.Length);
                    file.Flush(true);
                }
                catch (Exception e)
                {
                    backupFailed = true;
                    log.LogWarning("Transition backup unavailable: " + e.Message);
                }
            }
            try
            {
                log.LogInfo(line);
                bool flushed = false;
                foreach (var listener in Logger.Listeners)
                {
                    if (listener is not DiskLogListener disk || disk.LogWriter == null) continue;
                    disk.LogWriter.Flush();
                    flushed = true;
                }
                if (!flushed && !warned)
                {
                    warned = true;
                    log.LogWarning("No active BepInEx disk writer. See ScheduleOneVR-transition.log.");
                }
            }
            catch (Exception e)
            {
                if (!warned) log.LogWarning("LogOutput flush unavailable: " + e.Message);
                warned = true;
            }
        }
    }
}
