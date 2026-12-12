using System;
using System.IO;
using System.Text;

namespace BadScoutWatcher
{
    /// <summary>
    /// Writes a cleaned copy of one lobby's logs to BepInEx/BSWLobbyLogs/Shared/ so it can be sent to someone. The originals are
    /// never changed. The copy has the Windows user name, IP addresses and account ids removed. Player names stay in it.
    /// </summary>
    internal static class LogExport
    {
        private const long MaxFileBytes = 20L * 1024 * 1024;
        private static readonly string[] Files = { "BSWLogs.log", "UnityLogs.log", "BepInExLogs.log" };

        public static string SharedDirectory => Path.Combine(LobbyLogger.LogDirectory, "Shared");

        // Returns the folder with the copy. Throws when the lobby folder has none of the log files.
        public static string Export(string lobbyFolder)
        {
            if (!Directory.Exists(lobbyFolder)) throw new DirectoryNotFoundException("The lobby folder is gone.");
            string name = Path.GetFileName(lobbyFolder.TrimEnd('\\', '/'));
            Directory.CreateDirectory(SharedDirectory);
            string target = Path.Combine(SharedDirectory, name);
            int n = 2;
            while (Directory.Exists(target)) target = Path.Combine(SharedDirectory, name + " (" + n++ + ")");
            Directory.CreateDirectory(target);

            int written = 0;
            foreach (string file in Files)
            {
                string source = Path.Combine(lobbyFolder, file);
                if (!File.Exists(source)) continue;
                string text = ReadShared(source);
                string header = "# Shareable copy made by BadScoutWatcher v" + BadScoutWatcherPlugin.PluginVersion +
                                ": Windows user name, IP addresses and account ids removed. Player names are still in this file." + Environment.NewLine;
                File.WriteAllText(Path.Combine(target, file), header + LogRedactor.CleanForExport(text), new UTF8Encoding(false));
                written++;
            }
            if (written == 0)
            {
                Directory.Delete(target, false);
                throw new FileNotFoundException("That lobby folder has no log files.");
            }
            return target;
        }

        // The log may still be open in the game, so it is read with sharing allowed. A file over 20 MB is cut to its last 20 MB.
        private static string ReadShared(string path)
        {
            using (var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
            {
                long start = Math.Max(0, fs.Length - MaxFileBytes);
                fs.Seek(start, SeekOrigin.Begin);
                var buffer = new byte[fs.Length - start];
                int read = fs.Read(buffer, 0, buffer.Length);
                string text = Encoding.UTF8.GetString(buffer, 0, read);
                if (start > 0)
                {
                    int firstBreak = text.IndexOf('\n');
                    if (firstBreak >= 0) text = "(the start of this file was cut: it was over 20 MB)" + Environment.NewLine + text.Substring(firstBreak + 1);
                }
                return text;
            }
        }
    }
}
