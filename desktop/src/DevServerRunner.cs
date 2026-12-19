using System;
using System.Diagnostics;
using System.Text;
using System.Text.RegularExpressions;

namespace AiUiTuner
{
    internal sealed class DevServerRunner : IDisposable
    {
        private static readonly Regex AnsiRegex = new Regex(@"\x1B\[[0-9;]*[a-zA-Z]", RegexOptions.Compiled);
        private static readonly Regex UrlRegex = new Regex(@"https?://(localhost|127\.0\.0\.1|0\.0\.0\.0|\[::1\]):\d+[^\s""'<>]*", RegexOptions.IgnoreCase | RegexOptions.Compiled);

        private Process _proc;
        private bool _urlEmitted;

        public event Action<string> OnOutputLine;
        public event Action<string> OnUrlDetected;
        public event Action<int> OnExited;

        public bool IsRunning
        {
            get
            {
                try { return _proc != null && !_proc.HasExited; }
                catch { return false; }
            }
        }

        public void Start(string workDir, string scriptName)
        {
            string cmd = "npm run " + (string.IsNullOrEmpty(scriptName) ? "dev" : scriptName);
            StartCommand(workDir, cmd);
        }

        public void StartCommand(string workDir, string commandLine)
        {
            Stop();
            _urlEmitted = false;

            string safeCmd = string.IsNullOrEmpty(commandLine) ? "npm run dev" : commandLine.Trim();
            ProcessStartInfo psi = new ProcessStartInfo();
            psi.FileName = "cmd.exe";
            psi.Arguments = "/c " + safeCmd;
            psi.WorkingDirectory = workDir;
            psi.UseShellExecute = false;
            psi.CreateNoWindow = true;
            psi.RedirectStandardOutput = true;
            psi.RedirectStandardError = true;
            psi.StandardOutputEncoding = Encoding.UTF8;
            psi.StandardErrorEncoding = Encoding.UTF8;

            _proc = new Process();
            _proc.StartInfo = psi;
            _proc.EnableRaisingEvents = true;
            _proc.OutputDataReceived += HandleLine;
            _proc.ErrorDataReceived += HandleLine;
            _proc.Exited += delegate
            {
                int code = -1;
                try { code = _proc.ExitCode; } catch { }
                if (OnExited != null) OnExited(code);
            };

            _proc.Start();
            _proc.BeginOutputReadLine();
            _proc.BeginErrorReadLine();
        }

        private void HandleLine(object sender, DataReceivedEventArgs e)
        {
            if (string.IsNullOrEmpty(e.Data)) return;
            string clean = AnsiRegex.Replace(e.Data, "").Trim();
            if (string.IsNullOrEmpty(clean)) return;

            if (OnOutputLine != null) OnOutputLine(clean);

            if (!_urlEmitted)
            {
                Match m = UrlRegex.Match(clean);
                if (m.Success)
                {
                    _urlEmitted = true;
                    string url = m.Value.TrimEnd('/', '.', ',');
                    url = url.Replace("://0.0.0.0:", "://127.0.0.1:");
                    if (OnUrlDetected != null) OnUrlDetected(url);
                }
            }
        }

        public void Stop()
        {
            if (_proc == null) return;
            try
            {
                if (!_proc.HasExited)
                {
                    Process killer = new Process();
                    killer.StartInfo = new ProcessStartInfo("taskkill", "/PID " + _proc.Id + " /T /F")
                    {
                        CreateNoWindow = true,
                        UseShellExecute = false
                    };
                    killer.Start();
                    killer.WaitForExit(3000);
                }
            }
            catch
            {
            }
            try { _proc.Dispose(); } catch { }
            _proc = null;
        }

        public void Dispose()
        {
            Stop();
        }
    }
}
