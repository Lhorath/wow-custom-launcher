using System.Diagnostics;
using System.Security.Cryptography;

internal static class Program
{
    private static int Main(string[] args)
    {
        try
        {
            Dictionary<string, string> options = ParseArguments(args);
            int processId = int.Parse(options["--pid"]);
            string targetPath = Path.GetFullPath(options["--target"]);
            string sourcePath = Path.GetFullPath(options["--source"]);
            string expectedHash = options["--sha256"];

            if (!File.Exists(targetPath) || !File.Exists(sourcePath))
                throw new FileNotFoundException("The launcher or downloaded update file is missing.");

            // The launcher may already have exited by the time this helper starts.
            try
            {
                using (Process parent = Process.GetProcessById(processId))
                {
                    if (!parent.WaitForExit(60000))
                        throw new TimeoutException("The launcher did not close in time.");
                }
            }
            catch (ArgumentException)
            {
                // No process with that ID remains; replacement can proceed.
            }

            string actualHash;
            using (SHA256 sha = SHA256.Create())
            using (FileStream stream = File.OpenRead(sourcePath))
            {
                actualHash = Convert.ToHexString(sha.ComputeHash(stream));
            }

            if (!string.Equals(actualHash, expectedHash, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("The downloaded launcher failed SHA-256 verification.");

            string backupPath = targetPath + ".backup";
            if (File.Exists(backupPath))
                File.Delete(backupPath);

            File.Move(targetPath, backupPath);
            try
            {
                File.Move(sourcePath, targetPath);
                Process.Start(new ProcessStartInfo(targetPath) { UseShellExecute = true });
                try { File.Delete(backupPath); } catch { }
            }
            catch
            {
                if (File.Exists(targetPath))
                    File.Delete(targetPath);
                File.Move(backupPath, targetPath);
                throw;
            }

            // The updater is running from the temporary update directory. Remove it
            // after the replacement is complete; failure to clean temp files is harmless.
            string updaterDirectory = AppContext.BaseDirectory;
            try
            {
                Process.Start(new ProcessStartInfo("cmd.exe",
                    $"/c timeout /t 2 /nobreak >nul & rmdir /s /q \"{updaterDirectory.TrimEnd(Path.DirectorySeparatorChar)}\"")
                {
                    CreateNoWindow = true,
                    UseShellExecute = false,
                    WorkingDirectory = Path.GetTempPath()
                });
            }
            catch { }

            return 0;
        }
        catch (Exception ex)
        {
            try
            {
                string logPath = Path.Combine(Path.GetTempPath(), "WoILauncherUpdate-error.txt");
                File.WriteAllText(logPath, ex.ToString());
            }
            catch { }
            return 1;
        }
    }

    private static Dictionary<string, string> ParseArguments(string[] args)
    {
        Dictionary<string, string> values = new(StringComparer.OrdinalIgnoreCase);
        for (int i = 0; i + 1 < args.Length; i += 2)
            values[args[i]] = args[i + 1];

        foreach (string required in new[] { "--pid", "--target", "--source", "--sha256" })
        {
            if (!values.ContainsKey(required))
                throw new ArgumentException($"Missing required argument: {required}");
        }

        return values;
    }
}