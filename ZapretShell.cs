using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Diagnostics;
using System.Net.Sockets;
using System.Net.Security;
using System.Security.Authentication;
using System.Security.Cryptography.X509Certificates;
using System.Security.Principal;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;

public static class NativeMethods
{
    [DllImport("user32.dll")]
    public static extern bool SetForegroundWindow(IntPtr hWnd);

    [DllImport("user32.dll")]
    public static extern bool SetProcessDPIAware();

    [DllImport("user32.dll", SetLastError = true)]
    public static extern bool DestroyIcon(IntPtr hIcon);

    [DllImport("dwmapi.dll")]
    public static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int attrValue, int attrSize);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    public static extern IntPtr CreateJobObject(IntPtr lpJobAttributes, string lpName);

    [DllImport("kernel32.dll", SetLastError = true)]
    public static extern bool SetInformationJobObject(IntPtr hJob, int infoType, IntPtr lpJobObjectInfo, uint cbJobObjectInfoLength);

    [DllImport("kernel32.dll", SetLastError = true)]
    public static extern bool AssignProcessToJobObject(IntPtr hJob, IntPtr hProcess);

    [DllImport("kernel32.dll", SetLastError = true)]
    public static extern bool TerminateJobObject(IntPtr hJob, uint uExitCode);

    [DllImport("kernel32.dll", SetLastError = true)]
    public static extern bool CloseHandle(IntPtr hObject);

    [StructLayout(LayoutKind.Sequential)]
    public struct JOBOBJECT_BASIC_LIMIT_INFORMATION
    {
        public Int64 PerProcessUserTimeLimit;
        public Int64 PerJobUserTimeLimit;
        public UInt32 LimitFlags;
        public UIntPtr MinimumWorkingSetSize;
        public UIntPtr MaximumWorkingSetSize;
        public UInt32 ActiveProcessLimit;
        public UIntPtr Affinity;
        public UInt32 PriorityClass;
        public UInt32 SchedulingClass;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct IO_COUNTERS
    {
        public UInt64 ReadOperationCount;
        public UInt64 WriteOperationCount;
        public UInt64 OtherOperationCount;
        public UInt64 ReadTransferCount;
        public UInt64 WriteTransferCount;
        public UInt64 OtherTransferCount;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct JOBOBJECT_EXTENDED_LIMIT_INFORMATION
    {
        public JOBOBJECT_BASIC_LIMIT_INFORMATION BasicLimitInformation;
        public IO_COUNTERS IoInfo;
        public UIntPtr ProcessMemoryLimit;
        public UIntPtr JobMemoryLimit;
        public UIntPtr PeakProcessMemoryUsed;
        public UIntPtr PeakJobMemoryUsed;
    }

    public static void ApplyDarkTitleBar(IntPtr handle, bool isDark)
    {
        try
        {
            int darkAttr = isDark ? 1 : 0;
            DwmSetWindowAttribute(handle, 20, ref darkAttr, sizeof(int));
            DwmSetWindowAttribute(handle, 19, ref darkAttr, sizeof(int));
        }
        catch {}
    }
}

public class ProcessJob : IDisposable
{
    private const int JobObjectExtendedLimitInformation = 9;
    private const uint JOB_OBJECT_LIMIT_KILL_ON_JOB_CLOSE = 0x2000;

    private IntPtr handle = IntPtr.Zero;
    private readonly object sync = new object();

    public ProcessJob()
    {
        try
        {
            handle = NativeMethods.CreateJobObject(IntPtr.Zero, null);
            if (handle == IntPtr.Zero) return;

            NativeMethods.JOBOBJECT_EXTENDED_LIMIT_INFORMATION info = new NativeMethods.JOBOBJECT_EXTENDED_LIMIT_INFORMATION();
            info.BasicLimitInformation.LimitFlags = JOB_OBJECT_LIMIT_KILL_ON_JOB_CLOSE;

            int length = Marshal.SizeOf(typeof(NativeMethods.JOBOBJECT_EXTENDED_LIMIT_INFORMATION));
            IntPtr ptr = Marshal.AllocHGlobal(length);
            try
            {
                Marshal.StructureToPtr(info, ptr, false);
                NativeMethods.SetInformationJobObject(handle, JobObjectExtendedLimitInformation, ptr, (uint)length);
            }
            finally
            {
                Marshal.FreeHGlobal(ptr);
            }
        }
        catch
        {
            CloseInternal();
        }
    }

    public bool AddProcess(Process proc)
    {
        if (proc == null) return false;
        lock (sync)
        {
            if (handle == IntPtr.Zero) return false;
            try
            {
                return NativeMethods.AssignProcessToJobObject(handle, proc.Handle);
            }
            catch
            {
                return false;
            }
        }
    }

    public void TerminateAndClose()
    {
        lock (sync)
        {
            if (handle != IntPtr.Zero)
            {
                try { NativeMethods.TerminateJobObject(handle, 0); } catch {}
                CloseInternal();
            }
        }
    }

    private void CloseInternal()
    {
        if (handle != IntPtr.Zero)
        {
            try { NativeMethods.CloseHandle(handle); } catch {}
            handle = IntPtr.Zero;
        }
    }

    public void Dispose()
    {
        TerminateAndClose();
    }
}

public static class ZapretEngine
{
    public static readonly string[] ProcessNames = new string[] { "winws2", "winws" };

    public static readonly string[] TargetNames = new string[] { "Discord", "CDN", "YouTube", "YT Media" };
    public static readonly string[] TargetHosts = new string[]
    {
        "gateway.discord.gg",
        "cdn.discordapp.com",
        "www.youtube.com",
        "i.ytimg.com"
    };
    public static readonly string[] TargetPaths = new string[]
    {
        "/",
        "/",
        "/generate_204",
        "/generate_204"
    };  

    private static readonly string[] ExcludedBats = new string[]
    {
        "_zapret_bg_runner.bat",
        "service.bat",
        "build_exe.bat",
        "add_autostart.bat",
        "remove_autostart.bat"
    };

    private static readonly object jobLock = new object();
    private static ProcessJob activeJob = null;
    private static int activeCmdPid = 0;

    public static bool IsZapretFolder(string dir)
    {
        try
        {
            if (string.IsNullOrEmpty(dir) || !Directory.Exists(dir)) return false;
            return File.Exists(Path.Combine(dir, "bin", "winws2.exe")) ||
                   File.Exists(Path.Combine(dir, "bin", "winws.exe"));
        }
        catch { return false; }
    }

    public static string AutoDetectFolder(string appDir)
    {
        try
        {
            if (IsZapretFolder(appDir)) return appDir.TrimEnd(Path.DirectorySeparatorChar);

            DirectoryInfo parent = Directory.GetParent(appDir.TrimEnd(Path.DirectorySeparatorChar));
            if (parent == null || !parent.Exists) return "";

            string best = "";
            int bestRank = -1;
            string normalizedApp = appDir.TrimEnd(Path.DirectorySeparatorChar);

            foreach (DirectoryInfo d in parent.GetDirectories())
            {
                string full = d.FullName.TrimEnd(Path.DirectorySeparatorChar);
                if (string.Equals(full, normalizedApp, StringComparison.OrdinalIgnoreCase))
                    continue;
                if (!IsZapretFolder(full)) continue;

                int rank = File.Exists(Path.Combine(full, "bin", "winws2.exe")) ? 2 : 1;
                if (d.Name.IndexOf("zapret", StringComparison.OrdinalIgnoreCase) >= 0) rank += 1;
                if (rank > bestRank)
                {
                    bestRank = rank;
                    best = full;
                }
            }
            return best;
        }
        catch { return ""; }
    }

    public static string DetectVersion(string dir)
    {
        try
        {
            if (string.IsNullOrEmpty(dir) || !Directory.Exists(dir)) return "";
            string sb = Path.Combine(dir, "service.bat");
            if (File.Exists(sb))
            {
                foreach (string line in File.ReadAllLines(sb, Encoding.UTF8))
                {
                    Match m = Regex.Match(line, @"LOCAL_VERSION=([0-9][0-9.]*)", RegexOptions.IgnoreCase);
                    if (m.Success) return m.Groups[1].Value;
                }
            }
            if (File.Exists(Path.Combine(dir, "bin", "winws2.exe"))) return "2.x";
            if (File.Exists(Path.Combine(dir, "bin", "winws.exe"))) return "1.x";
        }
        catch {}
        return "";
    }

    public static string DetectEngineInFolder(string dir)
    {
        try
        {
            if (!string.IsNullOrEmpty(dir) && Directory.Exists(dir))
            {
                if (File.Exists(Path.Combine(dir, "bin", "winws2.exe"))) return "winws2.exe";
                if (File.Exists(Path.Combine(dir, "bin", "winws.exe"))) return "winws.exe";
            }
        }
        catch {}
        return "";
    }

    public static bool IsProcessRunning(string processName)
    {
        try
        {
            Process[] procs = Process.GetProcessesByName(processName);
            bool found = procs.Length > 0;
            foreach (Process p in procs)
            {
                try { p.Dispose(); } catch {}
            }
            return found;
        }
        catch { return false; }
    }

    public static bool IsAnyRunning()
    {
        foreach (string name in ProcessNames)
        {
            if (IsProcessRunning(name)) return true;
        }

        int pid = activeCmdPid;
        if (pid > 0)
        {
            try
            {
                using (Process p = Process.GetProcessById(pid))
                {
                    if (!p.HasExited) return true;
                }
            }
            catch { activeCmdPid = 0; }
        }
        return false;
    }

    public static bool IsEngineRunning()
    {
        foreach (string name in ProcessNames)
        {
            if (IsProcessRunning(name)) return true;
        }
        return false;
    }

    public static string GetRunningEngineName()
    {
        if (IsProcessRunning("winws2")) return "winws2.exe";
        if (IsProcessRunning("winws")) return "winws.exe";
        return "";
    }

    private static string QueryServiceOutput(string serviceName, out int exitCode)
    {
        exitCode = -1;
        try
        {
            ProcessStartInfo psi = new ProcessStartInfo("sc.exe", "query \"" + serviceName + "\"");
            psi.UseShellExecute = false;
            psi.CreateNoWindow = true;
            psi.WindowStyle = ProcessWindowStyle.Hidden;
            psi.RedirectStandardOutput = true;
            using (Process p = Process.Start(psi))
            {
                if (p == null) return "";
                string output = p.StandardOutput.ReadToEnd();
                p.WaitForExit(2000);
                exitCode = p.ExitCode;
                return output;
            }
        }
        catch { return ""; }
    }

    public static bool IsZapretServiceRunning()
    {
        int code;
        string output = QueryServiceOutput("zapret", out code);
        if (code == 1060 || string.IsNullOrEmpty(output)) return false;
        return output.IndexOf("RUNNING", StringComparison.OrdinalIgnoreCase) >= 0;
    }

    public static List<string> GetStrategies(string folder)
    {
        List<string> result = new List<string>();
        if (string.IsNullOrEmpty(folder) || !Directory.Exists(folder))
            return result;

        try
        {
            string[] files = Directory.GetFiles(folder, "*.bat");
            foreach (string f in files)
            {
                string name = Path.GetFileName(f);
                if (string.IsNullOrEmpty(name) || name.StartsWith("_", StringComparison.Ordinal))
                    continue;

                bool skip = false;
                foreach (string ex in ExcludedBats)
                {
                    if (string.Equals(name, ex, StringComparison.OrdinalIgnoreCase))
                    {
                        skip = true;
                        break;
                    }
                }
                if (!skip) result.Add(name);
            }

            result.Sort(delegate(string a, string b)
            {
                bool ga = string.Equals(a, "general.bat", StringComparison.OrdinalIgnoreCase);
                bool gb = string.Equals(b, "general.bat", StringComparison.OrdinalIgnoreCase);
                if (ga != gb) return ga ? -1 : 1;
                return NaturalCompare(a, b);
            });
        }
        catch {}
        return result;
    }

    public static List<string> GetQuickStrategies(string folder)
    {
        List<string> all = GetStrategies(folder);
        List<string> res = new List<string>();
        if (all.Count == 0) return res;

        string[] preferred = new string[]
        {
            "general.bat",
            "general (ALT).bat",
            "general (ALT2).bat",
            "general (ALT3).bat",
            "general (ALT4).bat",
            "general (ALT6).bat",
            "general (ALT7).bat",
            "general (ALT8).bat",
            "general (ALT9).bat",
            "general (ALT10).bat",
            "general (FAKE TLS AUTO).bat",
            "general (SIMPLE FAKE).bat"
        };

        foreach (string p in preferred)
        {
            foreach (string candidate in all)
            {
                if (string.Equals(candidate, p, StringComparison.OrdinalIgnoreCase))
                {
                    if (!IsMarkedNotRecommended(folder, candidate) && !res.Contains(candidate))
                        res.Add(candidate);
                    break;
                }
            }
            if (res.Count >= 10) break;
        }

        foreach (string candidate in all)
        {
            if (res.Count >= 10) break;
            if (!res.Contains(candidate) && !IsMarkedNotRecommended(folder, candidate))
                res.Add(candidate);
        }

        foreach (string candidate in all)
        {
            if (res.Count >= 10) break;
            if (!res.Contains(candidate))
                res.Add(candidate);
        }

        return res;
    }

    private static bool IsMarkedNotRecommended(string folder, string batName)
    {
        try
        {
            string full = Path.Combine(folder, batName);
            using (StreamReader sr = new StreamReader(full, Encoding.UTF8))
            {
                for (int i = 0; i < 8; i++)
                {
                    string line = sr.ReadLine();
                    if (line == null) break;
                    if (line.IndexOf("NOT RECOMMENDED", StringComparison.OrdinalIgnoreCase) >= 0)
                        return true;
                }
            }
        }
        catch {}
        return false;
    }

    public static int NaturalCompare(string a, string b)
    {
        if (a == null) a = "";
        if (b == null) b = "";
        int i = 0, j = 0;
        while (i < a.Length && j < b.Length)
        {
            if (char.IsDigit(a[i]) && char.IsDigit(b[j]))
            {
                int si = i, sj = j;
                while (i < a.Length && char.IsDigit(a[i])) i++;
                while (j < b.Length && char.IsDigit(b[j])) j++;
                long na = 0, nb = 0;
                long.TryParse(a.Substring(si, i - si), out na);
                long.TryParse(b.Substring(sj, j - sj), out nb);
                if (na != nb) return na < nb ? -1 : 1;
            }
            else
            {
                char ca = char.ToLowerInvariant(a[i]);
                char cb = char.ToLowerInvariant(b[j]);
                if (ca != cb) return ca < cb ? -1 : 1;
                i++;
                j++;
            }
        }
        return (a.Length - i).CompareTo(b.Length - j);
    }

    public static string PrepareRunnerBat(string folder, string batName)
    {
        string batPath = Path.Combine(folder, batName);
        string runnerPath = Path.Combine(folder, "_zapret_bg_runner.bat");
        try
        {
            string content = File.ReadAllText(batPath, Encoding.UTF8);
            content = Regex.Replace(content, @"\s+/min\s+", " /b ", RegexOptions.IgnoreCase);
            content = Regex.Replace(content, @"^[ \t]*call[ \t]+service\.bat[ \t]+check_updates[ \t]*\r?$", "", RegexOptions.IgnoreCase | RegexOptions.Multiline);
            File.WriteAllText(runnerPath, content, new UTF8Encoding(false));
            return runnerPath;
        }
        catch
        {
            return batPath;
        }
    }

    public static bool StartBat(string folder, string batName)
    {
        string batPath = Path.Combine(folder, batName);
        if (!File.Exists(batPath)) return false;

        string runnerPath = PrepareRunnerBat(folder, batName);

        ProcessJob newJob = new ProcessJob();

        ProcessStartInfo psi = new ProcessStartInfo();
        psi.FileName = "cmd.exe";
        psi.Arguments = "/c \"\"" + runnerPath + "\"\"";
        psi.WorkingDirectory = folder;
        psi.UseShellExecute = false;
        psi.CreateNoWindow = true;
        psi.WindowStyle = ProcessWindowStyle.Hidden;
        try { psi.EnvironmentVariables["NO_UPDATE_CHECK"] = "1"; } catch {}

        try
        {
            Process proc = Process.Start(psi);
            if (proc != null)
            {
                newJob.AddProcess(proc);
                lock (jobLock)
                {
                    if (activeJob != null) activeJob.TerminateAndClose();
                    activeJob = newJob;
                    activeCmdPid = proc.Id;
                }
                proc.Dispose();
                return true;
            }
        }
        catch {}

        newJob.Dispose();
        return false;
    }

    public static bool WaitForEngineStart(int timeoutMs, Func<bool> isCancelled)
    {
        int waited = 0;
        while (waited < timeoutMs)
        {
            if (isCancelled != null && isCancelled()) return false;
            if (IsEngineRunning()) return true;
            Thread.Sleep(100);
            waited += 100;
        }
        return IsEngineRunning();
    }

    public static void StopAll(string folder, bool unloadDriver)
    {
        int pidToKill = 0;
        lock (jobLock)
        {
            if (activeJob != null)
            {
                activeJob.TerminateAndClose();
                activeJob = null;
            }
            pidToKill = activeCmdPid;
            activeCmdPid = 0;
        }

        if (pidToKill > 0)
        {
            RunHiddenCommand("taskkill.exe", "/F /T /PID " + pidToKill, 2000);
        }

        KillAllEngines();
        WaitForEnginesExit(2000);

        Thread.Sleep(120);
        if (IsEngineRunning())
        {
            KillAllEngines();
            WaitForEnginesExit(1500);
        }

        if (unloadDriver)
        {
            UnloadWinDivertDrivers();
        }

        if (!string.IsNullOrEmpty(folder))
        {
            string runnerPath = Path.Combine(folder, "_zapret_bg_runner.bat");
            for (int i = 0; i < 3; i++)
            {
                try
                {
                    if (!File.Exists(runnerPath)) break;
                    File.Delete(runnerPath);
                    break;
                }
                catch { Thread.Sleep(100); }
            }
        }
    }

    private static void KillAllEngines()
    {
        foreach (string procName in ProcessNames)
        {
            try
            {
                Process[] procs = Process.GetProcessesByName(procName);
                foreach (Process p in procs)
                {
                    try { p.Kill(); } catch {}
                    try { p.Dispose(); } catch {}
                }
            }
            catch {}

            if (IsProcessRunning(procName))
            {
                RunHiddenCommand("taskkill.exe", "/F /IM " + procName + ".exe /T", 2000);
            }
        }
    }

    private static void WaitForEnginesExit(int timeoutMs)
    {
        int waited = 0;
        while (waited < timeoutMs && IsEngineRunning())
        {
            Thread.Sleep(80);
            waited += 80;
        }
    }

    private static void UnloadWinDivertDrivers()
    {
        string[] driverNames = new string[] { "WinDivert", "WinDivert14", "WinDivert1.4" };
        foreach (string drv in driverNames)
        {
            int code;
            string output = QueryServiceOutput(drv, out code);
            if (code == 1060 || string.IsNullOrEmpty(output) || output.IndexOf("1060", StringComparison.Ordinal) >= 0)
                continue;

            if (output.IndexOf("STOPPED", StringComparison.OrdinalIgnoreCase) < 0)
            {
                RunHiddenCommand("sc.exe", "stop \"" + drv + "\"", 3000);
                for (int i = 0; i < 15; i++)
                {
                    int curCode;
                    string curOut = QueryServiceOutput(drv, out curCode);
                    if (curCode == 1060 ||
                        string.IsNullOrEmpty(curOut) ||
                        curOut.IndexOf("1060", StringComparison.Ordinal) >= 0 ||
                        curOut.IndexOf("STOPPED", StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        break;
                    }
                    Thread.Sleep(100);
                }
            }

            RunHiddenCommand("sc.exe", "delete \"" + drv + "\"", 2000);
        }
    }

    public static void RunHiddenCommand(string fileName, string args, int timeoutMs)
    {
        try
        {
            ProcessStartInfo psi = new ProcessStartInfo(fileName, args);
            psi.UseShellExecute = false;
            psi.CreateNoWindow = true;
            psi.WindowStyle = ProcessWindowStyle.Hidden;
            using (Process p = Process.Start(psi))
            {
                if (p != null) p.WaitForExit(timeoutMs);
            }
        }
        catch {}
    }

    private static bool ValidateServerCertificate(object sender, X509Certificate cert, X509Chain chain, SslPolicyErrors sslPolicyErrors)
    {
        return sslPolicyErrors == SslPolicyErrors.None;
    }

    public static int TestHttpsTarget(string host, string path, int timeoutMs)
    {
        TcpClient client = null;
        try
        {
            Stopwatch sw = Stopwatch.StartNew();
            client = new TcpClient();
            IAsyncResult ar = client.BeginConnect(host, 443, null, null);
            bool connected = ar.AsyncWaitHandle.WaitOne(timeoutMs);
            if (!connected)
            {
                try { client.Close(); } catch {}
                try { ar.AsyncWaitHandle.Close(); } catch {}
                return -1;
            }
            client.EndConnect(ar);
            try { ar.AsyncWaitHandle.Close(); } catch {}

            int remaining = timeoutMs - (int)sw.ElapsedMilliseconds;
            if (remaining < 500) remaining = 500;
            client.ReceiveTimeout = remaining;
            client.SendTimeout = remaining;

            using (NetworkStream netStream = client.GetStream())
            using (SslStream ssl = new SslStream(netStream, false, ValidateServerCertificate))
            {
                ssl.ReadTimeout = remaining;
                ssl.WriteTimeout = remaining;

                // 3072 = SslProtocols.Tls12
                ssl.AuthenticateAsClient(host, null, (SslProtocols)3072, false);

                string request = "HEAD " + path + " HTTP/1.1\r\n"
                               + "Host: " + host + "\r\n"
                               + "User-Agent: Mozilla/5.0\r\n"
                               + "Connection: close\r\n\r\n";
                byte[] reqBytes = Encoding.ASCII.GetBytes(request);
                ssl.Write(reqBytes, 0, reqBytes.Length);
                ssl.Flush();

                byte[] buf = new byte[256];
                int total = 0;
                while (total < 12)
                {
                    int n = ssl.Read(buf, total, buf.Length - total);
                    if (n <= 0) break;
                    total += n;
                }
                if (total < 8) return -1;

                string resp = Encoding.ASCII.GetString(buf, 0, total);
                if (!resp.StartsWith("HTTP/", StringComparison.OrdinalIgnoreCase))
                    return -1;

                sw.Stop();
                int ms = (int)sw.ElapsedMilliseconds;
                return ms < 1 ? 1 : ms;
            }
        }
        catch
        {
            return -1;
        }
        finally
        {
            if (client != null)
            {
                try { client.Close(); } catch {}
            }
        }
    }

    public static int[] MeasureAllTargets(int timeoutMs, Func<bool> isCancelled)
    {
        int count = TargetHosts.Length;
        int[] ms = new int[count];
        for (int i = 0; i < count; i++) ms[i] = -1;

        Thread[] threads = new Thread[count];
        for (int i = 0; i < count; i++)
        {
            int idx = i;
            threads[i] = new Thread(delegate()
            {
                if (isCancelled != null && isCancelled()) return;
                ms[idx] = TestHttpsTarget(TargetHosts[idx], TargetPaths[idx], timeoutMs);
            });
            threads[i].IsBackground = true;
            threads[i].Start();
        }

        int waited = 0;
        int maxWait = timeoutMs + 900;
        while (waited < maxWait)
        {
            if (isCancelled != null && isCancelled()) break;
            bool anyAlive = false;
            for (int i = 0; i < count; i++)
            {
                if (threads[i].IsAlive) { anyAlive = true; break; }
            }
            if (!anyAlive) break;
            Thread.Sleep(50);
            waited += 50;
        }

        return ms;
    }
}

public class StrategyResult
{
    public string Bat;
    public int[] Ms = new int[] { -1, -1, -1, -1 };
    public bool Tested;
    public bool StartFailed;
    public int OkCount;
    public int AvgMs;

    public void Compute()
    {
        int ok = 0;
        int sum = 0;
        for (int i = 0; i < Ms.Length; i++)
        {
            if (Ms[i] > 0)
            {
                ok++;
                sum += Ms[i];
            }
        }
        OkCount = ok;
        AvgMs = ok > 0 ? (sum / ok) : 0;
    }

    public bool IsBetterThan(StrategyResult other)
    {
        if (other == null) return Tested && !StartFailed && OkCount > 0;
        if (!Tested || StartFailed || OkCount == 0) return false;
        if (!other.Tested || other.StartFailed || other.OkCount == 0) return true;
        if (OkCount != other.OkCount) return OkCount > other.OkCount;
        return AvgMs < other.AvgMs;
    }

    public static int CompareRank(StrategyResult a, StrategyResult b)
    {
        if (a.Tested != b.Tested) return a.Tested ? -1 : 1;
        if (a.StartFailed != b.StartFailed) return a.StartFailed ? 1 : -1;
        if (a.OkCount != b.OkCount) return b.OkCount.CompareTo(a.OkCount);
        if (a.OkCount > 0 && a.AvgMs != b.AvgMs) return a.AvgMs.CompareTo(b.AvgMs);
        return ZapretEngine.NaturalCompare(a.Bat, b.Bat);
    }
}

public class ThemeButton : Button
{
    public Color NormalBack;
    public Color HoverBack;
    public Color DisabledBack;
    public Color NormalFore;
    public Color DisabledFore;
    public Color BorderCol;
    public Color ArrowCol;
    public bool IsDropdown;
    private bool isHovered = false;

    public ThemeButton()
    {
        this.SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer, true);
        this.FlatStyle = FlatStyle.Flat;
        this.Cursor = Cursors.Hand;
        ArrowCol = Color.FromArgb(140, 140, 155);
        IsDropdown = false;
    }

    protected override void OnMouseEnter(EventArgs e)
    {
        if (!isHovered) { isHovered = true; this.Invalidate(); }
        base.OnMouseEnter(e);
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        if (isHovered) { isHovered = false; this.Invalidate(); }
        base.OnMouseLeave(e);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        Graphics g = e.Graphics;
        Color bg = !this.Enabled ? DisabledBack : (isHovered ? HoverBack : NormalBack);
        Color fg = !this.Enabled ? DisabledFore : NormalFore;

        using (SolidBrush b = new SolidBrush(bg))
        {
            g.FillRectangle(b, this.ClientRectangle);
        }

        if (BorderCol != Color.Empty)
        {
            using (Pen p = new Pen(BorderCol, 1))
            {
                g.DrawRectangle(p, 0, 0, this.Width - 1, this.Height - 1);
            }
        }

        if (IsDropdown)
        {
            Rectangle textRect = new Rectangle(10, 0, this.Width - 34, this.Height);
            TextRenderer.DrawText(
                g,
                this.Text,
                this.Font,
                textRect,
                fg,
                TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix
            );
            Rectangle arrowRect = new Rectangle(this.Width - 26, 0, 20, this.Height);
            TextRenderer.DrawText(
                g,
                "\u25BE",
                this.Font,
                arrowRect,
                ArrowCol,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine
            );
        }
        else
        {
            TextRenderer.DrawText(
                g,
                this.Text,
                this.Font,
                this.ClientRectangle,
                fg,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix
            );
        }
    }
}

public class StrategyTableView : Control
{
    private float dpiScale;
    private int headerH;
    private int rowH;
    private int visibleRows;

    private List<StrategyResult> items = new List<StrategyResult>();
    private int firstRow = 0;
    private int selectedIndex = -1;
    private int currentScanIndex = -1;
    private int bestIndex = -1;
    private bool isScanning = false;

    private bool isHoverScroll = false;
    private bool isDraggingScroll = false;
    private int dragStartY = 0;
    private int dragStartFirstRow = 0;

    public Font HeaderFont;
    public Font RowFont;
    public Font BoldRowFont;

    public Color CardColor;
    public Color HeaderBgColor;
    public Color BorderColor;
    public Color RowSepColor;
    public Color TextColor;
    public Color MutedColor;
    public Color OkColor;
    public Color FailColor;
    public Color SelectedRowBg;
    public Color BestRowBg;
    public Color ScanRowBg;
    public Color ScrollThumbColor;
    public Color ScrollThumbHoverColor;

    public event EventHandler SelectedIndexChanged;
    public event EventHandler RowDoubleClicked;

    private int S(int val)
    {
        return (int)Math.Round(val * dpiScale);
    }

    public StrategyTableView(float dpi, int headerHeight, int rowHeight, int maxVisibleRows)
    {
        dpiScale = dpi;
        headerH = headerHeight;
        rowH = rowHeight;
        visibleRows = maxVisibleRows;

        this.SetStyle(
            ControlStyles.UserPaint |
            ControlStyles.AllPaintingInWmPaint |
            ControlStyles.OptimizedDoubleBuffer |
            ControlStyles.ResizeRedraw |
            ControlStyles.Selectable,
            true
        );
        this.TabStop = true;
    }

    public int SelectedIndex
    {
        get { return selectedIndex; }
        set
        {
            int next = (value >= 0 && value < items.Count) ? value : -1;
            if (selectedIndex != next)
            {
                selectedIndex = next;
                EventHandler h = SelectedIndexChanged;
                if (h != null) h(this, EventArgs.Empty);
                this.Invalidate();
            }
        }
    }

    public int CurrentScanIndex
    {
        get { return currentScanIndex; }
        set { if (currentScanIndex != value) { currentScanIndex = value; this.Invalidate(); } }
    }

    public int BestIndex
    {
        get { return bestIndex; }
        set { if (bestIndex != value) { bestIndex = value; this.Invalidate(); } }
    }

    public bool IsScanning
    {
        get { return isScanning; }
        set { if (isScanning != value) { isScanning = value; this.Invalidate(); } }
    }

    public void SetItems(List<StrategyResult> list)
    {
        items = list ?? new List<StrategyResult>();
        firstRow = 0;
        selectedIndex = -1;
        EventHandler h = SelectedIndexChanged;
        if (h != null) h(this, EventArgs.Empty);
        this.Invalidate();
    }

    public void EnsureVisible(int index)
    {
        if (index < 0 || index >= items.Count) return;
        if (index < firstRow)
            SetFirstRow(index);
        else if (index >= firstRow + visibleRows)
            SetFirstRow(index - visibleRows + 1);
    }

    public void ScrollByDelta(int wheelDelta)
    {
        if (items.Count <= visibleRows || wheelDelta == 0) return;
        int notches = wheelDelta / 120;
        if (notches == 0) notches = wheelDelta > 0 ? 1 : -1;
        SetFirstRow(firstRow - notches * 2);
    }

    private void SetFirstRow(int next)
    {
        int maxFirst = Math.Max(0, items.Count - visibleRows);
        if (next < 0) next = 0;
        if (next > maxFirst) next = maxFirst;
        if (firstRow != next)
        {
            firstRow = next;
            this.Invalidate();
        }
    }

    private bool HasScrollBar()
    {
        return items.Count > visibleRows;
    }

    private Rectangle GetThumbRect()
    {
        if (!HasScrollBar()) return Rectangle.Empty;
        int trackTop = headerH + S(4);
        int trackBottom = this.ClientSize.Height - S(4);
        int trackH = trackBottom - trackTop;
        if (trackH < S(20)) return Rectangle.Empty;

        int thumbW = Math.Max(4, S(4));
        int thumbX = this.ClientSize.Width - thumbW - S(3);
        int thumbH = Math.Max(S(24), (int)Math.Round(trackH * (double)visibleRows / items.Count));
        if (thumbH > trackH) thumbH = trackH;

        int maxFirst = Math.Max(1, items.Count - visibleRows);
        int thumbY = trackTop + (int)Math.Round((trackH - thumbH) * (double)firstRow / maxFirst);
        return new Rectangle(thumbX, thumbY, thumbW, thumbH);
    }

    private bool IsInScrollZone(Point p)
    {
        return HasScrollBar() && p.Y >= headerH && p.X >= this.ClientSize.Width - S(14);
    }

    protected override bool IsInputKey(Keys keyData)
    {
        switch (keyData)
        {
            case Keys.Up:
            case Keys.Down:
            case Keys.PageUp:
            case Keys.PageDown:
            case Keys.Home:
            case Keys.End:
                return true;
        }
        return base.IsInputKey(keyData);
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (items.Count > 0)
        {
            int cur = selectedIndex;
            if (e.KeyCode == Keys.Down)
            {
                int next = cur < 0 ? 0 : Math.Min(items.Count - 1, cur + 1);
                SelectedIndex = next;
                EnsureVisible(next);
                e.Handled = true;
            }
            else if (e.KeyCode == Keys.Up)
            {
                int next = cur < 0 ? 0 : Math.Max(0, cur - 1);
                SelectedIndex = next;
                EnsureVisible(next);
                e.Handled = true;
            }
            else if (e.KeyCode == Keys.PageDown)
            {
                int next = cur < 0 ? Math.Min(items.Count - 1, visibleRows - 1) : Math.Min(items.Count - 1, cur + visibleRows);
                SelectedIndex = next;
                EnsureVisible(next);
                e.Handled = true;
            }
            else if (e.KeyCode == Keys.PageUp)
            {
                int next = cur < 0 ? 0 : Math.Max(0, cur - visibleRows);
                SelectedIndex = next;
                EnsureVisible(next);
                e.Handled = true;
            }
            else if (e.KeyCode == Keys.Home)
            {
                SelectedIndex = 0;
                EnsureVisible(0);
                e.Handled = true;
            }
            else if (e.KeyCode == Keys.End)
            {
                int last = items.Count - 1;
                SelectedIndex = last;
                EnsureVisible(last);
                e.Handled = true;
            }
        }
        base.OnKeyDown(e);
    }

    protected override void OnMouseWheel(MouseEventArgs e)
    {
        ScrollByDelta(e.Delta);
        HandledMouseEventArgs he = e as HandledMouseEventArgs;
        if (he != null) he.Handled = true;
        base.OnMouseWheel(e);
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        this.Focus();
        if (e.Button == MouseButtons.Left)
        {
            if (IsInScrollZone(e.Location))
            {
                Rectangle thumb = GetThumbRect();
                if (!thumb.IsEmpty)
                {
                    if (e.Y >= thumb.Top - S(2) && e.Y <= thumb.Bottom + S(2))
                    {
                        isDraggingScroll = true;
                        dragStartY = e.Y;
                        dragStartFirstRow = firstRow;
                        this.Capture = true;
                        this.Invalidate();
                    }
                    else if (e.Y < thumb.Top)
                    {
                        SetFirstRow(firstRow - visibleRows);
                    }
                    else
                    {
                        SetFirstRow(firstRow + visibleRows);
                    }
                }
                return;
            }

            if (e.Y >= headerH)
            {
                int idx = firstRow + (e.Y - headerH) / rowH;
                if (idx >= 0 && idx < items.Count)
                {
                    SelectedIndex = idx;
                }
            }
        }
        base.OnMouseDown(e);
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        if (isDraggingScroll && HasScrollBar())
        {
            int trackTop = headerH + S(4);
            int trackBottom = this.ClientSize.Height - S(4);
            int trackH = trackBottom - trackTop;
            Rectangle thumb = GetThumbRect();
            int travel = trackH - thumb.Height;
            int maxFirst = Math.Max(1, items.Count - visibleRows);
            if (travel > 0)
            {
                int deltaY = e.Y - dragStartY;
                int next = dragStartFirstRow + (int)Math.Round((double)deltaY * maxFirst / travel);
                SetFirstRow(next);
            }
            return;
        }

        bool hoverNow = IsInScrollZone(e.Location);
        if (hoverNow != isHoverScroll)
        {
            isHoverScroll = hoverNow;
            this.Invalidate();
        }
        base.OnMouseMove(e);
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        if (isDraggingScroll)
        {
            isDraggingScroll = false;
            this.Capture = false;
            isHoverScroll = IsInScrollZone(e.Location);
            this.Invalidate();
        }
        base.OnMouseUp(e);
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        if (isHoverScroll && !isDraggingScroll)
        {
            isHoverScroll = false;
            this.Invalidate();
        }
        base.OnMouseLeave(e);
    }

    protected override void OnMouseDoubleClick(MouseEventArgs e)
    {
        if (e.Button == MouseButtons.Left && e.Y >= headerH && !IsInScrollZone(e.Location))
        {
            int idx = firstRow + (e.Y - headerH) / rowH;
            if (idx >= 0 && idx < items.Count)
            {
                SelectedIndex = idx;
                EventHandler h = RowDoubleClicked;
                if (h != null) h(this, EventArgs.Empty);
            }
        }
        base.OnMouseDoubleClick(e);
    }

    private static void FillPill(Graphics g, Rectangle r, Color c)
    {
        if (r.Width <= 0 || r.Height <= 0) return;
        SmoothingMode prev = g.SmoothingMode;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        try
        {
            using (SolidBrush b = new SolidBrush(c))
            {
                if (r.Height <= r.Width)
                {
                    g.FillEllipse(b, r);
                    return;
                }
                int d = r.Width;
                using (GraphicsPath p = new GraphicsPath())
                {
                    p.AddArc(r.X, r.Y, d, d, 180, 180);
                    p.AddArc(r.X, r.Bottom - d, d, d, 0, 180);
                    p.CloseFigure();
                    g.FillPath(b, p);
                }
            }
        }
        finally
        {
            g.SmoothingMode = prev;
        }
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        Graphics g = e.Graphics;
        int w = this.ClientSize.Width;
        int h = this.ClientSize.Height;

        using (SolidBrush bg = new SolidBrush(CardColor))
            g.FillRectangle(bg, 0, 0, w, h);

        int scrollGutter = S(12);
        int wResult = S(94);
        int wTarget = S(72);
        int wName = w - scrollGutter - wResult - wTarget * 4;
        if (wName < S(120)) wName = S(120);

        int[] colX = new int[6];
        int[] colW = new int[6];
        colX[0] = 0; colW[0] = wName;
        colX[1] = colX[0] + colW[0]; colW[1] = wTarget;
        colX[2] = colX[1] + colW[1]; colW[2] = wTarget;
        colX[3] = colX[2] + colW[2]; colW[3] = wTarget;
        colX[4] = colX[3] + colW[3]; colW[4] = wTarget;
        colX[5] = colX[4] + colW[4]; colW[5] = wResult;

        // Шапка таблицы (на всю ширину без зазоров)
        using (SolidBrush hb = new SolidBrush(HeaderBgColor))
            g.FillRectangle(hb, 0, 0, w, headerH);
        using (Pen bp = new Pen(BorderColor, 1))
            g.DrawLine(bp, 0, headerH - 1, w, headerH - 1);

        string[] headers = new string[]
        {
            "Стратегия",
            ZapretEngine.TargetNames[0],
            ZapretEngine.TargetNames[1],
            ZapretEngine.TargetNames[2],
            ZapretEngine.TargetNames[3],
            "Итог"
        };

        for (int c = 0; c < 6; c++)
        {
            TextFormatFlags hf = TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix;
            if (c == 0) hf |= TextFormatFlags.Left;
            else if (c == 5) hf |= TextFormatFlags.Right;
            else hf |= TextFormatFlags.HorizontalCenter;

            int padL = (c == 0) ? S(10) : S(4);
            int padR = (c == 5) ? S(6) : S(4);
            Rectangle hr = new Rectangle(colX[c] + padL, 0, colW[c] - padL - padR, headerH);
            TextRenderer.DrawText(g, headers[c], HeaderFont, hr, MutedColor, hf);
        }

        // Строки
        int endRow = Math.Min(items.Count, firstRow + visibleRows);
        using (Pen sep = new Pen(RowSepColor, 1))
        {
            for (int i = firstRow; i < endRow; i++)
            {
                StrategyResult r = items[i];
                int y = headerH + (i - firstRow) * rowH;

                bool isCurrent = isScanning && i == currentScanIndex;
                bool isBest = i == bestIndex && bestIndex >= 0;
                bool isSel = i == selectedIndex;

                Color rowBg = CardColor;
                if (isCurrent) rowBg = ScanRowBg;
                else if (isSel) rowBg = SelectedRowBg;
                else if (isBest) rowBg = BestRowBg;

                if (rowBg != CardColor)
                {
                    using (SolidBrush rb = new SolidBrush(rowBg))
                        g.FillRectangle(rb, 0, y, w, rowH);
                }

                if (i < endRow - 1 || y + rowH < h)
                {
                    g.DrawLine(sep, 0, y + rowH - 1, w, y + rowH - 1);
                }

                for (int c = 0; c < 6; c++)
                {
                    string text = "";
                    Color fg = TextColor;
                    Font f = RowFont;
                    TextFormatFlags flags = TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix;

                    if (c == 0)
                    {
                        flags |= TextFormatFlags.Left;
                        if (isBest)
                        {
                            text = "\u2605 " + r.Bat;
                            fg = OkColor;
                            f = BoldRowFont;
                        }
                        else if (isCurrent)
                        {
                            text = "\u25B6 " + r.Bat;
                            f = BoldRowFont;
                        }
                        else
                        {
                            text = r.Bat;
                        }
                    }
                    else if (c >= 1 && c <= 4)
                    {
                        flags |= TextFormatFlags.HorizontalCenter;
                        int tIdx = c - 1;
                        if (!r.Tested)
                        {
                            text = isCurrent ? "..." : "\u00B7";
                            fg = MutedColor;
                        }
                        else if (r.StartFailed)
                        {
                            text = "\u2014";
                            fg = FailColor;
                        }
                        else if (r.Ms[tIdx] > 0)
                        {
                            text = r.Ms[tIdx] + " мс";
                            fg = OkColor;
                        }
                        else
                        {
                            text = "нет";
                            fg = FailColor;
                        }
                    }
                    else
                    {
                        flags |= TextFormatFlags.Right;
                        if (!r.Tested)
                        {
                            text = "\u2014";
                            fg = MutedColor;
                        }
                        else if (r.StartFailed)
                        {
                            text = "ошибка";
                            fg = FailColor;
                        }
                        else if (r.OkCount > 0)
                        {
                            text = r.OkCount + "/4 \u00B7 " + r.AvgMs + " мс";
                            fg = r.OkCount == 4 ? OkColor : TextColor;
                            if (isBest) f = BoldRowFont;
                        }
                        else
                        {
                            text = "0/4";
                            fg = FailColor;
                        }
                    }

                    int padL = (c == 0) ? S(10) : S(4);
                    int padR = (c == 5) ? S(6) : S(4);
                    Rectangle cr = new Rectangle(colX[c] + padL, y, colW[c] - padL - padR, rowH);
                    TextRenderer.DrawText(g, text, f, cr, fg, flags);
                }
            }
        }

        // Тонкий минималистичный индикатор прокрутки (только если строк больше видимой области)
        if (HasScrollBar())
        {
            Rectangle thumb = GetThumbRect();
            if (!thumb.IsEmpty)
            {
                Color thumbCol = (isHoverScroll || isDraggingScroll) ? ScrollThumbHoverColor : ScrollThumbColor;
                FillPill(g, thumb, thumbCol);
            }
        }
    }
}

public class SystemMenuColorTable : ProfessionalColorTable
{
    private bool dark;
    public SystemMenuColorTable(bool isDark) { dark = isDark; }

    public override Color ToolStripDropDownBackground { get { return dark ? Color.FromArgb(28, 28, 34) : Color.FromArgb(255, 255, 255); } }
    public override Color MenuBorder { get { return dark ? Color.FromArgb(56, 56, 68) : Color.FromArgb(210, 210, 218); } }
    public override Color MenuItemBorder { get { return dark ? Color.FromArgb(72, 72, 88) : Color.FromArgb(195, 195, 205); } }
    public override Color MenuItemSelected { get { return dark ? Color.FromArgb(44, 44, 54) : Color.FromArgb(238, 238, 244); } }
    public override Color MenuItemSelectedGradientBegin { get { return MenuItemSelected; } }
    public override Color MenuItemSelectedGradientEnd { get { return MenuItemSelected; } }
    public override Color SeparatorDark { get { return dark ? Color.FromArgb(48, 48, 58) : Color.FromArgb(225, 225, 232); } }
    public override Color SeparatorLight { get { return SeparatorDark; } }
}

public class SystemMenuRenderer : ToolStripProfessionalRenderer
{
    private bool dark;
    public SystemMenuRenderer(bool isDark) : base(new SystemMenuColorTable(isDark)) { dark = isDark; }

    protected override void OnRenderItemText(ToolStripItemTextRenderEventArgs e)
    {
        if (dark)
            e.TextColor = e.Item.Enabled ? Color.FromArgb(240, 240, 245) : Color.FromArgb(120, 120, 135);
        else
            e.TextColor = e.Item.Enabled ? Color.FromArgb(24, 24, 28) : Color.FromArgb(140, 140, 150);
        base.OnRenderItemText(e);
    }
}

public class StrategyPickerForm : Form
{
    private string folder;
    private string currentBat;
    private bool isDark;
    private float dpiScale;

    private ThemeButton btnModeQuick;
    private ThemeButton btnModeAll;
    private ThemeButton btnTestCurrent;
    private ThemeButton btnScan;
    private ThemeButton btnClose;
    private ThemeButton btnApply;
    private ThemeButton btnApplyStart;

    private Label lblProgress;
    private Label lblBest;
    private Panel progressPanel;
    private Panel listHost;
    private StrategyTableView tableView;

    private Font headerFont;
    private Font rowFont;
    private Font boldRowFont;

    private Color bgColor;
    private Color cardColor;
    private Color headerBgColor;
    private Color borderColor;
    private Color rowSepColor;
    private Color textColor;
    private Color mutedColor;
    private Color okColor;
    private Color failColor;
    private Color selectedRowBg;
    private Color bestRowBg;
    private Color scanRowBg;
    private Color scrollThumbColor;
    private Color scrollThumbHoverColor;
    private Color activeTabBg;
    private Color activeTabBorder;

    private bool fullMode = false;
    private bool scanning = false;
    private bool touchedEngine = false;
    private volatile bool cancelRequested = false;
    private int scanDone = 0;
    private int scanTotal = 0;
    private int bestIndex = -1;
    private Thread workerThread;

    private List<StrategyResult> results = new List<StrategyResult>();
    private int totalAllCount = 0;
    private int totalQuickCount = 0;

    public string SelectedBat { get; private set; }
    public bool StartAfterApply { get; private set; }

    private int S(int val)
    {
        return (int)Math.Round(val * dpiScale);
    }

    public StrategyPickerForm(string zapretFolder, string activeBat, bool darkTheme, float dpi, Icon icon)
    {
        folder = zapretFolder;
        currentBat = activeBat ?? "";
        isDark = darkTheme;
        dpiScale = dpi;
        SelectedBat = "";
        StartAfterApply = false;

        totalAllCount = ZapretEngine.GetStrategies(folder).Count;
        totalQuickCount = ZapretEngine.GetQuickStrategies(folder).Count;

        this.Text = "Zapret \u2014 Подбор стратегии";
        this.StartPosition = FormStartPosition.CenterParent;
        this.FormBorderStyle = FormBorderStyle.FixedDialog;
        this.MaximizeBox = false;
        this.MinimizeBox = false;
        this.Font = new Font("Segoe UI", 9f, FontStyle.Regular);
        if (icon != null) this.Icon = icon;

        headerFont = new Font("Segoe UI", 8.2f, FontStyle.Bold);
        rowFont = new Font("Segoe UI", 8.8f, FontStyle.Regular);
        boldRowFont = new Font("Segoe UI", 8.8f, FontStyle.Bold);

        InitColors();
        BuildUI();
        ApplyTheme();
        LoadCandidateRows();
    }

    private void InitColors()
    {
        if (isDark)
        {
            bgColor = Color.FromArgb(18, 18, 22);
            cardColor = Color.FromArgb(26, 26, 32);
            headerBgColor = Color.FromArgb(32, 32, 40);
            borderColor = Color.FromArgb(46, 46, 58);
            rowSepColor = Color.FromArgb(36, 36, 44);
            textColor = Color.FromArgb(240, 240, 245);
            mutedColor = Color.FromArgb(145, 145, 160);
            okColor = Color.FromArgb(74, 222, 128);
            failColor = Color.FromArgb(248, 113, 113);
            selectedRowBg = Color.FromArgb(42, 46, 60);
            bestRowBg = Color.FromArgb(22, 42, 30);
            scanRowBg = Color.FromArgb(34, 40, 56);
            scrollThumbColor = Color.FromArgb(64, 64, 78);
            scrollThumbHoverColor = Color.FromArgb(104, 104, 124);
            activeTabBg = Color.FromArgb(38, 42, 54);
            activeTabBorder = Color.FromArgb(80, 90, 118);
        }
        else
        {
            bgColor = Color.FromArgb(243, 243, 246);
            cardColor = Color.FromArgb(255, 255, 255);
            headerBgColor = Color.FromArgb(246, 246, 250);
            borderColor = Color.FromArgb(214, 214, 222);
            rowSepColor = Color.FromArgb(236, 236, 242);
            textColor = Color.FromArgb(24, 24, 28);
            mutedColor = Color.FromArgb(105, 105, 120);
            okColor = Color.FromArgb(22, 163, 74);
            failColor = Color.FromArgb(220, 38, 38);
            selectedRowBg = Color.FromArgb(230, 238, 250);
            bestRowBg = Color.FromArgb(232, 248, 238);
            scanRowBg = Color.FromArgb(238, 243, 252);
            scrollThumbColor = Color.FromArgb(196, 196, 208);
            scrollThumbHoverColor = Color.FromArgb(150, 150, 166);
            activeTabBg = Color.FromArgb(232, 238, 250);
            activeTabBorder = Color.FromArgb(145, 165, 205);
        }
    }

    private void BuildUI()
    {
        int pad = S(16);
        int fullW = S(628);

        int tableHeaderH = S(28);
        int tableRowH = S(27);
        int tableVisibleRows = 10;
        int listHostH = tableHeaderH + tableVisibleRows * tableRowH + 2;
        int bottomBtnY = S(94) + listHostH + S(12);

        this.ClientSize = new Size(S(660), bottomBtnY + S(38) + S(16));

        btnModeQuick = new ThemeButton();
        btnModeQuick.Text = "Быстрый (" + totalQuickCount + ")";
        btnModeQuick.Location = new Point(pad, S(14));
        btnModeQuick.Size = new Size(S(132), S(32));
        btnModeQuick.Click += delegate {
            if (scanning) return;
            fullMode = false;
            UpdateModeButtons();
            LoadCandidateRows();
        };
        this.Controls.Add(btnModeQuick);

        btnModeAll = new ThemeButton();
        btnModeAll.Text = "Все (" + totalAllCount + ")";
        btnModeAll.Location = new Point(pad + S(138), S(14));
        btnModeAll.Size = new Size(S(98), S(32));
        btnModeAll.Click += delegate {
            if (scanning) return;
            fullMode = true;
            UpdateModeButtons();
            LoadCandidateRows();
        };
        this.Controls.Add(btnModeAll);

        btnTestCurrent = new ThemeButton();
        btnTestCurrent.Text = "Тест текущего";
        btnTestCurrent.Location = new Point(pad + S(248), S(14));
        btnTestCurrent.Size = new Size(S(144), S(32));
        btnTestCurrent.Click += delegate { StartSingleCurrentTest(); };
        this.Controls.Add(btnTestCurrent);

        btnScan = new ThemeButton();
        btnScan.Text = "\u25B6  Подобрать";
        btnScan.Font = new Font("Segoe UI", 9f, FontStyle.Bold);
        btnScan.Location = new Point(pad + S(400), S(14));
        btnScan.Size = new Size(S(228), S(32));
        btnScan.Click += delegate {
            if (scanning) StopScan();
            else StartBatchScan();
        };
        this.Controls.Add(btnScan);

        lblProgress = new Label();
        lblProgress.Text = "Проверка по TLS 1.2 + HTTP HEAD (без ложных TCP-откликов)";
        lblProgress.Font = new Font("Segoe UI", 8.4f, FontStyle.Regular);
        lblProgress.Location = new Point(pad, S(55));
        lblProgress.Size = new Size(S(380), S(18));
        lblProgress.AutoEllipsis = true;
        this.Controls.Add(lblProgress);

        lblBest = new Label();
        lblBest.Text = "Лучшая: \u2014";
        lblBest.Font = new Font("Segoe UI", 8.4f, FontStyle.Bold);
        lblBest.TextAlign = ContentAlignment.MiddleRight;
        lblBest.Location = new Point(pad + S(386), S(55));
        lblBest.Size = new Size(S(242), S(18));
        lblBest.AutoEllipsis = true;
        this.Controls.Add(lblBest);

        progressPanel = new Panel();
        progressPanel.Location = new Point(pad, S(77));
        progressPanel.Size = new Size(fullW, S(6));
        progressPanel.Paint += delegate(object s, PaintEventArgs e) {
            using (SolidBrush bg = new SolidBrush(headerBgColor))
                e.Graphics.FillRectangle(bg, progressPanel.ClientRectangle);
            if (scanTotal > 0 && scanDone > 0)
            {
                int w = (int)Math.Round(progressPanel.Width * (double)scanDone / scanTotal);
                if (w > progressPanel.Width) w = progressPanel.Width;
                using (SolidBrush fg = new SolidBrush(okColor))
                    e.Graphics.FillRectangle(fg, 0, 0, w, progressPanel.Height);
            }
        };
        this.Controls.Add(progressPanel);

        listHost = new Panel();
        listHost.Location = new Point(pad, S(94));
        listHost.Size = new Size(fullW, listHostH);
        listHost.Padding = new Padding(1);
        listHost.Paint += delegate(object s, PaintEventArgs e) {
            using (Pen p = new Pen(borderColor, 1))
                e.Graphics.DrawRectangle(p, 0, 0, listHost.Width - 1, listHost.Height - 1);
        };
        this.Controls.Add(listHost);

        tableView = new StrategyTableView(dpiScale, tableHeaderH, tableRowH, tableVisibleRows);
        tableView.Dock = DockStyle.Fill;
        tableView.HeaderFont = headerFont;
        tableView.RowFont = rowFont;
        tableView.BoldRowFont = boldRowFont;
        tableView.SelectedIndexChanged += delegate { UpdateActionButtons(); };
        tableView.RowDoubleClicked += delegate {
            if (!scanning && GetChosenBat().Length > 0)
                FinishWithSelection(true);
        };
        listHost.Controls.Add(tableView);

        btnClose = new ThemeButton();
        btnClose.Text = "Закрыть";
        btnClose.Location = new Point(pad, bottomBtnY);
        btnClose.Size = new Size(S(104), S(38));
        btnClose.Click += delegate { this.Close(); };
        this.Controls.Add(btnClose);

        btnApply = new ThemeButton();
        btnApply.Text = "Выбрать";
        btnApply.Location = new Point(pad + S(300), bottomBtnY);
        btnApply.Size = new Size(S(120), S(38));
        btnApply.Click += delegate { FinishWithSelection(false); };
        this.Controls.Add(btnApply);

        btnApplyStart = new ThemeButton();
        btnApplyStart.Text = "\u25B6  Выбрать и запустить";
        btnApplyStart.Font = new Font("Segoe UI", 9f, FontStyle.Bold);
        btnApplyStart.Location = new Point(pad + S(428), bottomBtnY);
        btnApplyStart.Size = new Size(S(200), S(38));
        btnApplyStart.Click += delegate { FinishWithSelection(true); };
        this.Controls.Add(btnApplyStart);

        this.FormClosing += OnPickerFormClosing;
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        NativeMethods.ApplyDarkTitleBar(this.Handle, isDark);
    }

    protected override void OnMouseWheel(MouseEventArgs e)
    {
        HandledMouseEventArgs he = e as HandledMouseEventArgs;
        if (he != null && he.Handled) return;
        if (tableView != null) tableView.ScrollByDelta(e.Delta);
        base.OnMouseWheel(e);
    }

    private void ApplyTheme()
    {
        this.BackColor = bgColor;
        this.ForeColor = textColor;
        lblProgress.ForeColor = mutedColor;
        lblBest.ForeColor = okColor;
        listHost.BackColor = borderColor;

        tableView.CardColor = cardColor;
        tableView.HeaderBgColor = headerBgColor;
        tableView.BorderColor = borderColor;
        tableView.RowSepColor = rowSepColor;
        tableView.TextColor = textColor;
        tableView.MutedColor = mutedColor;
        tableView.OkColor = okColor;
        tableView.FailColor = failColor;
        tableView.SelectedRowBg = selectedRowBg;
        tableView.BestRowBg = bestRowBg;
        tableView.ScanRowBg = scanRowBg;
        tableView.ScrollThumbColor = scrollThumbColor;
        tableView.ScrollThumbHoverColor = scrollThumbHoverColor;

        Color btnNormal = isDark ? Color.FromArgb(28, 28, 36) : Color.FromArgb(255, 255, 255);
        Color btnHover = isDark ? Color.FromArgb(38, 38, 48) : Color.FromArgb(236, 236, 242);
        Color btnDisBg = isDark ? Color.FromArgb(24, 24, 30) : Color.FromArgb(232, 232, 236);
        Color btnDisFg = isDark ? Color.FromArgb(95, 95, 110) : Color.FromArgb(145, 145, 155);

        ThemeButton[] neutralBtns = new ThemeButton[] { btnModeQuick, btnModeAll, btnTestCurrent, btnClose, btnApply };
        foreach (ThemeButton b in neutralBtns)
        {
            b.NormalBack = btnNormal;
            b.HoverBack = btnHover;
            b.DisabledBack = btnDisBg;
            b.NormalFore = textColor;
            b.DisabledFore = btnDisFg;
            b.BorderCol = borderColor;
        }

        btnApplyStart.NormalBack = Color.FromArgb(22, 163, 74);
        btnApplyStart.HoverBack = Color.FromArgb(21, 128, 61);
        btnApplyStart.DisabledBack = isDark ? Color.FromArgb(24, 28, 26) : Color.FromArgb(228, 232, 230);
        btnApplyStart.NormalFore = Color.White;
        btnApplyStart.DisabledFore = isDark ? Color.FromArgb(90, 100, 95) : Color.FromArgb(145, 150, 148);
        btnApplyStart.BorderCol = Color.Empty;

        UpdateModeButtons();
        UpdateScanButton();
        UpdateActionButtons();
        tableView.Invalidate();
    }

    private void UpdateModeButtons()
    {
        Color btnNormal = isDark ? Color.FromArgb(28, 28, 36) : Color.FromArgb(255, 255, 255);

        btnModeQuick.NormalBack = !fullMode ? activeTabBg : btnNormal;
        btnModeQuick.BorderCol = !fullMode ? activeTabBorder : borderColor;
        btnModeAll.NormalBack = fullMode ? activeTabBg : btnNormal;
        btnModeAll.BorderCol = fullMode ? activeTabBorder : borderColor;

        btnModeQuick.Enabled = !scanning;
        btnModeAll.Enabled = !scanning;
        btnTestCurrent.Enabled = !scanning && !string.IsNullOrEmpty(currentBat);

        btnModeQuick.Invalidate();
        btnModeAll.Invalidate();
        btnTestCurrent.Invalidate();
    }

    private void UpdateScanButton()
    {
        if (scanning)
        {
            btnScan.Text = "\u25A0  Остановить";
            btnScan.NormalBack = Color.FromArgb(220, 38, 38);
            btnScan.HoverBack = Color.FromArgb(185, 28, 28);
            btnScan.NormalFore = Color.White;
            btnScan.BorderCol = Color.Empty;
        }
        else
        {
            btnScan.Text = "\u25B6  Подобрать";
            btnScan.NormalBack = Color.FromArgb(22, 163, 74);
            btnScan.HoverBack = Color.FromArgb(21, 128, 61);
            btnScan.NormalFore = Color.White;
            btnScan.BorderCol = Color.Empty;
        }
        btnScan.Invalidate();
    }

    private string GetChosenBat()
    {
        if (tableView != null && tableView.SelectedIndex >= 0 && tableView.SelectedIndex < results.Count)
            return results[tableView.SelectedIndex].Bat;
        if (bestIndex >= 0 && bestIndex < results.Count)
            return results[bestIndex].Bat;
        return "";
    }

    private void UpdateActionButtons()
    {
        string chosen = GetChosenBat();
        bool canApply = !scanning && !string.IsNullOrEmpty(chosen);
        btnApply.Enabled = canApply;
        btnApplyStart.Enabled = canApply;
        btnApply.Invalidate();
        btnApplyStart.Invalidate();
    }

    private void LoadCandidateRows()
    {
        List<string> bats = fullMode ? ZapretEngine.GetStrategies(folder) : ZapretEngine.GetQuickStrategies(folder);
        results = new List<StrategyResult>();
        for (int i = 0; i < bats.Count; i++)
        {
            StrategyResult r = new StrategyResult();
            r.Bat = bats[i];
            results.Add(r);
        }

        scanDone = 0;
        scanTotal = results.Count;
        bestIndex = -1;
        tableView.IsScanning = false;
        tableView.CurrentScanIndex = -1;
        tableView.BestIndex = -1;
        tableView.SetItems(results);

        lblBest.Text = "Лучшая: \u2014";
        progressPanel.Invalidate();
        UpdateActionButtons();
    }

    private void StartSingleCurrentTest()
    {
        if (scanning) return;
        if (string.IsNullOrEmpty(currentBat))
        {
            MessageBox.Show(this, "Сначала выберите BAT-файл в главном окне.", "Zapret \u2014 Подбор", MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }

        bool alreadyRunning = ZapretEngine.IsEngineRunning();
        if (!alreadyRunning && ZapretEngine.IsZapretServiceRunning())
        {
            MessageBox.Show(this,
                "Обнаружена запущенная служба Windows «zapret».\r\nУдалите её через service.bat (пункт Remove Services), иначе скрипты не смогут запуститься.",
                "Zapret \u2014 Подбор", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }

        results = new List<StrategyResult>();
        StrategyResult single = new StrategyResult();
        single.Bat = currentBat;
        results.Add(single);

        scanning = true;
        cancelRequested = false;
        scanDone = 0;
        scanTotal = 1;
        bestIndex = -1;

        tableView.IsScanning = true;
        tableView.BestIndex = -1;
        tableView.CurrentScanIndex = 0;
        tableView.SetItems(results);

        lblBest.Text = "Лучшая: \u2014";
        lblProgress.Text = alreadyRunning
            ? "Проверка активной стратегии: " + currentBat + "..."
            : "Запуск и проверка: " + currentBat + "...";

        UpdateModeButtons();
        UpdateScanButton();
        UpdateActionButtons();
        progressPanel.Invalidate();

        workerThread = new Thread(delegate()
        {
            bool startedByUs = false;
            try
            {
                if (!alreadyRunning)
                {
                    touchedEngine = true;
                    ZapretEngine.StopAll(folder, false);
                    if (!ZapretEngine.StartBat(folder, currentBat) ||
                        !ZapretEngine.WaitForEngineStart(5000, delegate { return cancelRequested; }))
                    {
                        single.Tested = true;
                        single.StartFailed = true;
                    }
                    else
                    {
                        startedByUs = true;
                        SleepInterruptible(1000);
                        if (!ZapretEngine.IsEngineRunning())
                        {
                            single.Tested = true;
                            single.StartFailed = true;
                        }
                    }
                }

                if (!single.StartFailed && !cancelRequested)
                {
                    single.Ms = ZapretEngine.MeasureAllTargets(3000, delegate { return cancelRequested; });
                    single.Tested = true;
                    single.Compute();
                }
            }
            finally
            {
                if (startedByUs)
                {
                    ZapretEngine.StopAll(folder, true);
                }
            }

            SafeUi(delegate {
                scanDone = 1;
                scanning = false;
                tableView.IsScanning = false;
                tableView.CurrentScanIndex = -1;

                if (single.Tested && !single.StartFailed && single.OkCount > 0)
                {
                    bestIndex = 0;
                    tableView.BestIndex = 0;
                    lblBest.Text = "Результат: " + single.OkCount + "/4 \u00B7 " + single.AvgMs + " мс";
                }
                else
                {
                    tableView.BestIndex = -1;
                    lblBest.Text = single.StartFailed ? "Ошибка запуска" : "Доступных узлов: 0/4";
                }
                lblProgress.Text = cancelRequested
                    ? "Проверка отменена."
                    : (alreadyRunning ? "Проверка активной стратегии завершена." : "Тест завершён (процесс остановлен).");

                tableView.SelectedIndex = 0;
                UpdateModeButtons();
                UpdateScanButton();
                UpdateActionButtons();
                progressPanel.Invalidate();
                tableView.Invalidate();
            });
        });
        workerThread.IsBackground = true;
        workerThread.Start();
    }

    private void StartBatchScan()
    {
        if (scanning) return;

        if (ZapretEngine.IsZapretServiceRunning())
        {
            MessageBox.Show(this,
                "Обнаружена запущенная служба Windows «zapret».\r\nУдалите её через service.bat (пункт Remove Services), иначе перебор стратегий не сработает.",
                "Zapret \u2014 Подбор", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }

        if (ZapretEngine.IsEngineRunning())
        {
            DialogResult dr = MessageBox.Show(this,
                "Сейчас запущен Zapret.\r\nНа время подбора он будет остановлен. Продолжить?",
                "Zapret \u2014 Подбор", MessageBoxButtons.OKCancel, MessageBoxIcon.Question);
            if (dr != DialogResult.OK) return;
        }

        LoadCandidateRows();
        if (results.Count == 0)
        {
            MessageBox.Show(this, "В выбранной папке не найдено подходящих .bat-скриптов.", "Zapret \u2014 Подбор", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }

        scanning = true;
        touchedEngine = true;
        cancelRequested = false;
        scanDone = 0;
        scanTotal = results.Count;
        bestIndex = -1;
        tableView.IsScanning = true;
        tableView.BestIndex = -1;
        tableView.CurrentScanIndex = -1;
        lblBest.Text = "Лучшая: \u2014";

        UpdateModeButtons();
        UpdateScanButton();
        UpdateActionButtons();
        progressPanel.Invalidate();

        List<StrategyResult> workList = new List<StrategyResult>(results);

        workerThread = new Thread(delegate()
        {
            ZapretEngine.StopAll(folder, false);

            for (int i = 0; i < workList.Count; i++)
            {
                if (cancelRequested) break;

                int idx = i;
                StrategyResult r = workList[i];

                SafeUi(delegate {
                    tableView.CurrentScanIndex = idx;
                    tableView.EnsureVisible(idx);
                    lblProgress.Text = "Проверка " + (idx + 1) + " из " + workList.Count + ": " + r.Bat;
                    tableView.Invalidate();
                });

                bool started = ZapretEngine.StartBat(folder, r.Bat) &&
                               ZapretEngine.WaitForEngineStart(5000, delegate { return cancelRequested; });

                if (cancelRequested)
                {
                    ZapretEngine.StopAll(folder, false);
                    break;
                }

                if (!started)
                {
                    r.Tested = true;
                    r.StartFailed = true;
                }
                else
                {
                    SleepInterruptible(1000);
                    if (cancelRequested)
                    {
                        ZapretEngine.StopAll(folder, false);
                        break;
                    }

                    if (!ZapretEngine.IsEngineRunning())
                    {
                        r.Tested = true;
                        r.StartFailed = true;
                    }
                    else
                    {
                        r.Ms = ZapretEngine.MeasureAllTargets(3000, delegate { return cancelRequested; });
                        if (!cancelRequested)
                        {
                            r.Tested = true;
                            r.Compute();
                        }
                    }
                }

                ZapretEngine.StopAll(folder, false);
                if (cancelRequested) break;

                int newBest = FindBestIndex(workList);
                SafeUi(delegate {
                    scanDone = idx + 1;
                    bestIndex = newBest;
                    tableView.BestIndex = newBest;
                    lblBest.Text = bestIndex >= 0
                        ? "Лучшая: " + workList[bestIndex].Bat
                        : "Лучшая: не найдена";
                    progressPanel.Invalidate();
                    tableView.Invalidate();
                });
            }

            ZapretEngine.StopAll(folder, true);

            workList.Sort(StrategyResult.CompareRank);
            int finalBest = FindBestIndex(workList);

            SafeUi(delegate {
                results = workList;
                scanning = false;
                bestIndex = finalBest;

                tableView.IsScanning = false;
                tableView.CurrentScanIndex = -1;
                tableView.BestIndex = finalBest;
                tableView.SetItems(results);

                lblBest.Text = bestIndex >= 0
                    ? "Лучшая: " + results[bestIndex].Bat
                    : "Лучшая: не найдена";
                lblProgress.Text = cancelRequested
                    ? "Подбор остановлен (проверено " + scanDone + " из " + scanTotal + ")."
                    : "Подбор завершён — список отсортирован по результату.";

                if (bestIndex >= 0 && bestIndex < results.Count)
                {
                    tableView.SelectedIndex = bestIndex;
                    tableView.EnsureVisible(bestIndex);
                }

                UpdateModeButtons();
                UpdateScanButton();
                UpdateActionButtons();
                progressPanel.Invalidate();
                tableView.Invalidate();
            });
        });
        workerThread.IsBackground = true;
        workerThread.Start();
    }

    private static int FindBestIndex(List<StrategyResult> list)
    {
        int best = -1;
        StrategyResult bestRes = null;
        for (int i = 0; i < list.Count; i++)
        {
            if (list[i].IsBetterThan(bestRes))
            {
                best = i;
                bestRes = list[i];
            }
        }
        return best;
    }

    private void SleepInterruptible(int totalMs)
    {
        int slept = 0;
        while (slept < totalMs && !cancelRequested)
        {
            Thread.Sleep(100);
            slept += 100;
        }
    }

    private void StopScan()
    {
        cancelRequested = true;
        lblProgress.Text = "Остановка проверки...";
    }

    private void FinishWithSelection(bool startAfter)
    {
        if (scanning) return;
        string chosen = GetChosenBat();
        if (string.IsNullOrEmpty(chosen)) return;
        SelectedBat = chosen;
        StartAfterApply = startAfter;
        this.DialogResult = DialogResult.OK;
        this.Close();
    }

    private void SafeUi(MethodInvoker action)
    {
        try
        {
            if (this.IsHandleCreated && !this.IsDisposed)
                this.BeginInvoke(action);
        }
        catch {}
    }

    private void OnPickerFormClosing(object sender, FormClosingEventArgs e)
    {
        cancelRequested = true;
        if (workerThread != null && workerThread.IsAlive)
        {
            try { workerThread.Join(3000); } catch {}
        }
        if (touchedEngine)
        {
            ZapretEngine.StopAll(folder, true);
        }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            if (headerFont != null) headerFont.Dispose();
            if (rowFont != null) rowFont.Dispose();
            if (boldRowFont != null) boldRowFont.Dispose();
        }
        base.Dispose(disposing);
    }
}

public class ZapretApp : Form
{
    private Panel headerCard;
    private Panel folderBox;
    private Label lblTitle;
    private Label lblStatusBadge;
    private Label lblSubStatus;
    private Label lblFolderCap;
    private Label lblBatCap;
    private ThemeButton btnBrowse;
    private ThemeButton btnSelectBat;
    private ThemeButton btnPicker;
    private ContextMenuStrip batMenu;
    private ThemeButton btnStart;
    private ThemeButton btnStop;
    private ToolTip pathToolTip;

    private NotifyIcon trayIcon;
    private ContextMenuStrip trayMenu;
    private ToolStripMenuItem trayStatusItem;
    private ToolStripMenuItem trayToggleItem;
    private System.Windows.Forms.Timer statusTimer;

    private Icon appMainIcon;
    private Icon iconRunning;
    private Icon iconStopped;

    private string baseDir;
    private string configPath;
    private string legacyConfigPath;
    private string selectedFolder = "";
    private string selectedBat = "";
    private string detectedVersion = "";
    private string detectedEngine = "";
    private float dpiScale = 1.0f;

    private bool isDarkTheme = true;
    private Color borderColor = Color.FromArgb(48, 48, 58);
    private Color folderTextColor = Color.FromArgb(215, 215, 225);

    private int lastRunningState = -1;
    private string lastSubKey = null;
    private bool allowVisible = true;
    private bool isShuttingDown = false;

    private EventWaitHandle restoreEvent;
    private RegisteredWaitHandle registeredWait;

    private int S(int val)
    {
        return (int)Math.Round(val * dpiScale);
    }

    protected override void SetVisibleCore(bool value)
    {
        if (!allowVisible)
        {
            value = false;
            if (!this.IsHandleCreated) CreateHandle();
        }
        base.SetVisibleCore(value);
    }

    public ZapretApp(EventWaitHandle evt, bool startInTray, bool autoStartBat)
    {
        restoreEvent = evt;
        allowVisible = !startInTray;

        using (Graphics g = this.CreateGraphics())
        {
            dpiScale = g.DpiX / 96.0f;
        }

        baseDir = AppDomain.CurrentDomain.BaseDirectory;
        configPath = Path.Combine(baseDir, "zapret.cfg");
        legacyConfigPath = Path.Combine(baseDir, "zapret_launcher.cfg");

        iconRunning = CreateModernIcon(Color.FromArgb(34, 197, 94));
        iconStopped = CreateModernIcon(Color.FromArgb(113, 113, 122));

        try
        {
            appMainIcon = Icon.ExtractAssociatedIcon(Application.ExecutablePath);
        }
        catch {}
        if (appMainIcon == null) appMainIcon = iconStopped;

        this.Text = "Zapret";
        this.ClientSize = new Size(S(420), S(274));
        this.StartPosition = FormStartPosition.CenterScreen;
        this.FormBorderStyle = FormBorderStyle.FixedSingle;
        this.MaximizeBox = false;
        this.Font = new Font("Segoe UI", 9.2f, FontStyle.Regular);
        this.Icon = appMainIcon;

        pathToolTip = new ToolTip();
        pathToolTip.InitialDelay = 250;
        pathToolTip.ReshowDelay = 100;
        pathToolTip.AutoPopDelay = 10000;
        pathToolTip.ShowAlways = true;

        int pad = S(16);
        int fullW = S(388);

        // --- ВЕРХНЯЯ КАРТОЧКА СТАТУСА ---
        headerCard = new Panel();
        headerCard.Location = new Point(pad, S(14));
        headerCard.Size = new Size(fullW, S(58));
        headerCard.Paint += delegate(object s, PaintEventArgs e) {
            using (Pen p = new Pen(borderColor, 1))
                e.Graphics.DrawRectangle(p, 0, 0, headerCard.Width - 1, headerCard.Height - 1);
        };
        this.Controls.Add(headerCard);

        lblTitle = new Label();
        lblTitle.Text = "Zapret";
        lblTitle.Font = new Font("Segoe UI", 12f, FontStyle.Bold);
        lblTitle.Location = new Point(S(14), S(8));
        lblTitle.AutoSize = true;
        headerCard.Controls.Add(lblTitle);

        lblSubStatus = new Label();
        lblSubStatus.Text = "Процесс не запущен";
        lblSubStatus.Font = new Font("Segoe UI", 8.5f, FontStyle.Regular);
        lblSubStatus.Location = new Point(S(15), S(32));
        lblSubStatus.Size = new Size(S(244), S(18));
        lblSubStatus.AutoEllipsis = true;
        headerCard.Controls.Add(lblSubStatus);

        lblStatusBadge = new Label();
        lblStatusBadge.Text = "\u25CF  Остановлен";
        lblStatusBadge.Font = new Font("Segoe UI", 9f, FontStyle.Bold);
        lblStatusBadge.TextAlign = ContentAlignment.MiddleRight;
        lblStatusBadge.Location = new Point(S(262), S(18));
        lblStatusBadge.Size = new Size(S(112), S(22));
        headerCard.Controls.Add(lblStatusBadge);

        // --- 1. ВЫБОР ПАПКИ ---
        lblFolderCap = new Label();
        lblFolderCap.Text = "ПАПКА С ФАЙЛАМИ";
        lblFolderCap.Font = new Font("Segoe UI", 7.8f, FontStyle.Bold);
        lblFolderCap.Location = new Point(pad, S(86));
        lblFolderCap.AutoSize = true;
        this.Controls.Add(lblFolderCap);

        folderBox = new Panel();
        folderBox.Location = new Point(pad, S(105));
        folderBox.Size = new Size(S(296), S(34));
        folderBox.Paint += delegate(object s, PaintEventArgs e) {
            using (Pen p = new Pen(borderColor, 1))
                e.Graphics.DrawRectangle(p, 0, 0, folderBox.Width - 1, folderBox.Height - 1);

            string display = string.IsNullOrEmpty(selectedFolder) ? "Не выбрана" : selectedFolder;
            Rectangle textRect = new Rectangle(S(10), 0, folderBox.Width - S(20), folderBox.Height);
            TextRenderer.DrawText(
                e.Graphics,
                display,
                this.Font,
                textRect,
                folderTextColor,
                TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix
            );
        };
        this.Controls.Add(folderBox);

        btnBrowse = new ThemeButton();
        btnBrowse.Text = "Обзор";
        btnBrowse.Location = new Point(pad + S(304), S(105));
        btnBrowse.Size = new Size(S(84), S(34));
        btnBrowse.Click += OnBrowseClick;
        this.Controls.Add(btnBrowse);

        // --- 2. СКРИПТ (BAT-ФАЙЛ) И АВТОПОДБОР ---
        lblBatCap = new Label();
        lblBatCap.Text = "СКРИПТ (BAT-ФАЙЛ)";
        lblBatCap.Font = new Font("Segoe UI", 7.8f, FontStyle.Bold);
        lblBatCap.Location = new Point(pad, S(151));
        lblBatCap.AutoSize = true;
        this.Controls.Add(lblBatCap);

        batMenu = new ContextMenuStrip();
        batMenu.ShowImageMargin = false;
        batMenu.Font = new Font("Segoe UI", 9.2f);

        btnSelectBat = new ThemeButton();
        btnSelectBat.Text = "Выберите файл...";
        btnSelectBat.IsDropdown = true;
        btnSelectBat.Location = new Point(pad, S(170));
        btnSelectBat.Size = new Size(S(296), S(34));
        btnSelectBat.Click += OnSelectBatClick;
        this.Controls.Add(btnSelectBat);

        btnPicker = new ThemeButton();
        btnPicker.Text = "Подбор";
        btnPicker.Location = new Point(pad + S(304), S(170));
        btnPicker.Size = new Size(S(84), S(34));
        btnPicker.Click += OnPickerClick;
        this.Controls.Add(btnPicker);

        // --- 3. КНОПКИ ЗАПУСТИТЬ / ОСТАНОВИТЬ ---
        int halfW = S(189);
        btnStart = new ThemeButton();
        btnStart.Text = "\u25B6  Запустить";
        btnStart.Font = new Font("Segoe UI", 9.5f, FontStyle.Bold);
        btnStart.Location = new Point(pad, S(218));
        btnStart.Size = new Size(halfW, S(40));
        btnStart.NormalBack = Color.FromArgb(22, 163, 74);
        btnStart.HoverBack = Color.FromArgb(21, 128, 61);
        btnStart.NormalFore = Color.White;
        btnStart.BorderCol = Color.Empty;
        btnStart.Click += delegate { StartZapret(false); };
        this.Controls.Add(btnStart);

        btnStop = new ThemeButton();
        btnStop.Text = "\u25A0  Остановить";
        btnStop.Font = new Font("Segoe UI", 9.5f, FontStyle.Bold);
        btnStop.Location = new Point(pad + fullW - halfW, S(218));
        btnStop.Size = new Size(halfW, S(40));
        btnStop.NormalBack = Color.FromArgb(220, 38, 38);
        btnStop.HoverBack = Color.FromArgb(185, 28, 28);
        btnStop.NormalFore = Color.White;
        btnStop.BorderCol = Color.Empty;
        btnStop.Click += delegate { StopZapret(true); };
        this.Controls.Add(btnStop);

        // --- 4. СИСТЕМНЫЙ ТРЕЙ ---
        trayMenu = new ContextMenuStrip();
        trayMenu.ShowImageMargin = false;
        trayMenu.Font = new Font("Segoe UI", 9f);

        trayStatusItem = new ToolStripMenuItem("Zapret: Остановлен");
        trayStatusItem.Enabled = false;
        trayMenu.Items.Add(trayStatusItem);
        trayMenu.Items.Add(new ToolStripSeparator());

        trayToggleItem = new ToolStripMenuItem("\u25B6  Запустить");
        trayToggleItem.Click += delegate {
            if (ZapretEngine.IsAnyRunning()) StopZapret(true);
            else StartZapret(false);
        };
        trayMenu.Items.Add(trayToggleItem);

        ToolStripMenuItem trayOpenItem = new ToolStripMenuItem("Открыть Zapret");
        trayOpenItem.Click += delegate { RestoreFromTray(); };
        trayMenu.Items.Add(trayOpenItem);

        trayMenu.Items.Add(new ToolStripSeparator());
        ToolStripMenuItem trayExitItem = new ToolStripMenuItem("Выход (остановить процесс)");
        trayExitItem.Click += delegate {
            this.Close();
        };
        trayMenu.Items.Add(trayExitItem);

        trayIcon = new NotifyIcon();
        trayIcon.Icon = iconStopped;
        trayIcon.Text = "Zapret \u2014 Остановлен";
        trayIcon.ContextMenuStrip = trayMenu;
        trayIcon.Visible = true;
        trayIcon.MouseClick += delegate(object s, MouseEventArgs e) {
            if (e.Button == MouseButtons.Left)
            {
                if (this.Visible && this.WindowState != FormWindowState.Minimized)
                    this.Hide();
                else
                    RestoreFromTray();
            }
        };

        this.Resize += delegate {
            if (this.WindowState == FormWindowState.Minimized)
                this.Hide();
        };

        SystemEvents.UserPreferenceChanged += OnUserPreferenceChanged;

        this.FormClosing += delegate {
            if (isShuttingDown) return;
            isShuttingDown = true;
            SystemEvents.UserPreferenceChanged -= OnUserPreferenceChanged;
            if (registeredWait != null) registeredWait.Unregister(null);
            if (statusTimer != null) statusTimer.Stop();
            ZapretEngine.StopAll(selectedFolder, true);
            if (trayIcon != null) trayIcon.Visible = false;
            if (iconRunning != null) iconRunning.Dispose();
            if (iconStopped != null) iconStopped.Dispose();
        };

        if (!this.IsHandleCreated) CreateHandle();

        if (restoreEvent != null)
        {
            registeredWait = ThreadPool.RegisterWaitForSingleObject(
                restoreEvent,
                delegate {
                    try
                    {
                        if (this.IsHandleCreated && !this.IsDisposed)
                        {
                            this.BeginInvoke((MethodInvoker)delegate { RestoreFromTray(); });
                        }
                    }
                    catch {}
                },
                null,
                -1,
                false
            );
        }

        LoadConfig();
        RefreshFolderMetadata();
        ApplySystemTheme();
        UpdatePathTooltip();

        if (autoStartBat)
        {
            StartZapret(true);
        }

        UpdateStatusUI(true);

        statusTimer = new System.Windows.Forms.Timer();
        statusTimer.Interval = 2000;
        statusTimer.Tick += delegate { UpdateStatusUI(false); };
        statusTimer.Start();
    }

    private void RefreshFolderMetadata()
    {
        detectedVersion = ZapretEngine.DetectVersion(selectedFolder);
        detectedEngine = ZapretEngine.DetectEngineInFolder(selectedFolder);
        lblTitle.Text = string.IsNullOrEmpty(detectedVersion) ? "Zapret" : ("Zapret " + detectedVersion);
    }

    private void OnUserPreferenceChanged(object sender, UserPreferenceChangedEventArgs e)
    {
        if (e.Category == UserPreferenceCategory.General || e.Category == UserPreferenceCategory.Color || e.Category == UserPreferenceCategory.VisualStyle)
        {
            ApplySystemTheme();
        }
    }

    private bool DetectWindowsDarkMode()
    {
        try
        {
            using (RegistryKey key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize"))
            {
                if (key != null)
                {
                    object val = key.GetValue("AppsUseLightTheme");
                    if (val != null)
                        return Convert.ToInt32(val) == 0;
                }
            }
        }
        catch {}
        return true;
    }

    private void ApplySystemTheme()
    {
        isDarkTheme = DetectWindowsDarkMode();
        NativeMethods.ApplyDarkTitleBar(this.Handle, isDarkTheme);

        if (isDarkTheme)
        {
            this.BackColor = Color.FromArgb(18, 18, 22);
            this.ForeColor = Color.FromArgb(240, 240, 245);
            headerCard.BackColor = Color.FromArgb(26, 26, 32);
            folderBox.BackColor = Color.FromArgb(26, 26, 32);
            borderColor = Color.FromArgb(46, 46, 58);
            folderTextColor = Color.FromArgb(220, 220, 230);

            lblTitle.ForeColor = Color.FromArgb(248, 248, 252);
            lblSubStatus.ForeColor = Color.FromArgb(145, 145, 160);
            lblFolderCap.ForeColor = Color.FromArgb(135, 135, 150);
            lblBatCap.ForeColor = Color.FromArgb(135, 135, 150);

            btnBrowse.NormalBack = Color.FromArgb(28, 28, 36);
            btnBrowse.HoverBack = Color.FromArgb(38, 38, 48);
            btnBrowse.NormalFore = Color.FromArgb(240, 240, 245);
            btnBrowse.BorderCol = Color.FromArgb(48, 48, 60);

            btnSelectBat.NormalBack = Color.FromArgb(28, 28, 36);
            btnSelectBat.HoverBack = Color.FromArgb(38, 38, 48);
            btnSelectBat.NormalFore = Color.FromArgb(240, 240, 245);
            btnSelectBat.BorderCol = Color.FromArgb(48, 48, 60);
            btnSelectBat.ArrowCol = Color.FromArgb(150, 150, 165);

            btnPicker.NormalBack = Color.FromArgb(28, 28, 36);
            btnPicker.HoverBack = Color.FromArgb(38, 38, 48);
            btnPicker.NormalFore = Color.FromArgb(240, 240, 245);
            btnPicker.BorderCol = Color.FromArgb(48, 48, 60);

            btnStart.DisabledBack = Color.FromArgb(24, 28, 26);
            btnStart.DisabledFore = Color.FromArgb(90, 100, 95);
            btnStop.DisabledBack = Color.FromArgb(28, 24, 26);
            btnStop.DisabledFore = Color.FromArgb(100, 90, 95);
        }
        else
        {
            this.BackColor = Color.FromArgb(243, 243, 246);
            this.ForeColor = Color.FromArgb(24, 24, 28);
            headerCard.BackColor = Color.FromArgb(255, 255, 255);
            folderBox.BackColor = Color.FromArgb(255, 255, 255);
            borderColor = Color.FromArgb(214, 214, 222);
            folderTextColor = Color.FromArgb(35, 35, 45);

            lblTitle.ForeColor = Color.FromArgb(20, 20, 26);
            lblSubStatus.ForeColor = Color.FromArgb(105, 105, 120);
            lblFolderCap.ForeColor = Color.FromArgb(100, 100, 115);
            lblBatCap.ForeColor = Color.FromArgb(100, 100, 115);

            btnBrowse.NormalBack = Color.FromArgb(255, 255, 255);
            btnBrowse.HoverBack = Color.FromArgb(236, 236, 242);
            btnBrowse.NormalFore = Color.FromArgb(24, 24, 28);
            btnBrowse.BorderCol = Color.FromArgb(205, 205, 215);

            btnSelectBat.NormalBack = Color.FromArgb(255, 255, 255);
            btnSelectBat.HoverBack = Color.FromArgb(236, 236, 242);
            btnSelectBat.NormalFore = Color.FromArgb(24, 24, 28);
            btnSelectBat.BorderCol = Color.FromArgb(205, 205, 215);
            btnSelectBat.ArrowCol = Color.FromArgb(100, 100, 115);

            btnPicker.NormalBack = Color.FromArgb(255, 255, 255);
            btnPicker.HoverBack = Color.FromArgb(236, 236, 242);
            btnPicker.NormalFore = Color.FromArgb(24, 24, 28);
            btnPicker.BorderCol = Color.FromArgb(205, 205, 215);

            btnStart.DisabledBack = Color.FromArgb(228, 232, 230);
            btnStart.DisabledFore = Color.FromArgb(145, 150, 148);
            btnStop.DisabledBack = Color.FromArgb(232, 228, 230);
            btnStop.DisabledFore = Color.FromArgb(150, 145, 148);
        }

        batMenu.Renderer = new SystemMenuRenderer(isDarkTheme);
        trayMenu.Renderer = new SystemMenuRenderer(isDarkTheme);

        UpdateStatusBadgeColors(lastRunningState == 1);
        headerCard.Invalidate();
        folderBox.Invalidate();
        btnBrowse.Invalidate();
        btnSelectBat.Invalidate();
        btnPicker.Invalidate();
        btnStart.Invalidate();
        btnStop.Invalidate();
    }

    private void UpdateStatusBadgeColors(bool running)
    {
        if (running)
        {
            lblStatusBadge.ForeColor = isDarkTheme ? Color.FromArgb(74, 222, 128) : Color.FromArgb(22, 163, 74);
        }
        else
        {
            lblStatusBadge.ForeColor = isDarkTheme ? Color.FromArgb(248, 113, 113) : Color.FromArgb(220, 38, 38);
        }
    }

    private void RestoreFromTray()
    {
        allowVisible = true;
        this.Show();
        if (this.WindowState == FormWindowState.Minimized)
            this.WindowState = FormWindowState.Normal;
        ApplySystemTheme();
        this.Activate();
        NativeMethods.SetForegroundWindow(this.Handle);
    }

    private Icon CreateModernIcon(Color accent)
    {
        using (Bitmap bmp = new Bitmap(32, 32))
        {
            using (Graphics g = Graphics.FromImage(bmp))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                using (SolidBrush bg = new SolidBrush(Color.FromArgb(24, 24, 30)))
                    g.FillEllipse(bg, 1, 1, 30, 30);
                using (Pen border = new Pen(Color.FromArgb(65, 65, 80), 2f))
                    g.DrawEllipse(border, 2, 2, 28, 28);
                using (SolidBrush core = new SolidBrush(accent))
                    g.FillEllipse(core, 8, 8, 16, 16);
            }
            IntPtr hIcon = bmp.GetHicon();
            Icon cloned = (Icon)Icon.FromHandle(hIcon).Clone();
            NativeMethods.DestroyIcon(hIcon);
            return cloned;
        }
    }

    private void UpdatePathTooltip()
    {
        pathToolTip.SetToolTip(folderBox, string.IsNullOrEmpty(selectedFolder) ? "" : selectedFolder);
        pathToolTip.SetToolTip(btnSelectBat, string.IsNullOrEmpty(selectedBat) ? "" : selectedBat);
        pathToolTip.SetToolTip(btnPicker, "Автоматический подбор лучшей стратегии (TLS 1.2 + HTTP)");
    }

    private void OnBrowseClick(object sender, EventArgs e)
    {
        using (FolderBrowserDialog fbd = new FolderBrowserDialog())
        {
            if (!string.IsNullOrEmpty(selectedFolder) && Directory.Exists(selectedFolder))
                fbd.SelectedPath = selectedFolder;

            if (fbd.ShowDialog() == DialogResult.OK)
            {
                if (ZapretEngine.IsAnyRunning())
                    StopZapret(true);

                selectedFolder = fbd.SelectedPath;
                List<string> list = ZapretEngine.GetStrategies(selectedFolder);
                selectedBat = list.Count > 0 ? list[0] : "";
                btnSelectBat.Text = string.IsNullOrEmpty(selectedBat) ? "Выберите файл..." : selectedBat;

                RefreshFolderMetadata();
                folderBox.Invalidate();
                UpdatePathTooltip();
                PopulateBatMenu();
                SaveConfig();
                UpdateStatusUI(true);
            }
        }
    }

    private void OnSelectBatClick(object sender, EventArgs e)
    {
        PopulateBatMenu();
        batMenu.MinimumSize = new Size(btnSelectBat.Width, 0);
        batMenu.Show(btnSelectBat, new Point(0, btnSelectBat.Height));
    }

    private void OnPickerClick(object sender, EventArgs e)
    {
        if (string.IsNullOrEmpty(selectedFolder) || !Directory.Exists(selectedFolder))
        {
            MessageBox.Show(this, "Сначала выберите папку со скриптами Zapret.", "Zapret", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }

        if (ZapretEngine.GetStrategies(selectedFolder).Count == 0)
        {
            MessageBox.Show(this, "В выбранной папке не найдено подходящих .bat-скриптов.", "Zapret", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }

        statusTimer.Stop();
        string chosen = "";
        bool startAfter = false;

        try
        {
            using (StrategyPickerForm picker = new StrategyPickerForm(selectedFolder, selectedBat, isDarkTheme, dpiScale, appMainIcon))
            {
                if (picker.ShowDialog(this) == DialogResult.OK && !string.IsNullOrEmpty(picker.SelectedBat))
                {
                    chosen = picker.SelectedBat;
                    startAfter = picker.StartAfterApply;
                }
            }
        }
        finally
        {
            statusTimer.Start();
        }

        if (!string.IsNullOrEmpty(chosen))
        {
            selectedBat = chosen;
            btnSelectBat.Text = selectedBat;
            UpdatePathTooltip();
            SaveConfig();
            if (startAfter)
            {
                StartZapret(false);
                return;
            }
        }

        UpdateStatusUI(true);
    }

    private void PopulateBatMenu()
    {
        batMenu.Items.Clear();
        if (string.IsNullOrEmpty(selectedFolder) || !Directory.Exists(selectedFolder))
        {
            ToolStripItem noFolder = batMenu.Items.Add("Сначала выберите папку");
            noFolder.Enabled = false;
            return;
        }

        List<string> files = ZapretEngine.GetStrategies(selectedFolder);
        foreach (string name in files)
        {
            ToolStripItem item = batMenu.Items.Add(name);
            item.Click += delegate(object s, EventArgs args) {
                ToolStripItem clicked = (ToolStripItem)s;
                bool changed = !string.Equals(selectedBat, clicked.Text, StringComparison.OrdinalIgnoreCase);
                selectedBat = clicked.Text;
                btnSelectBat.Text = selectedBat;
                UpdatePathTooltip();
                SaveConfig();

                if (changed && ZapretEngine.IsAnyRunning())
                {
                    StartZapret(false);
                }
                else
                {
                    UpdateStatusUI(true);
                }
            };
        }

        if (batMenu.Items.Count == 0)
        {
            ToolStripItem empty = batMenu.Items.Add("Нет .bat файлов в папке");
            empty.Enabled = false;
        }
    }

    private void StartZapret(bool silent)
    {
        if (string.IsNullOrEmpty(selectedFolder) || string.IsNullOrEmpty(selectedBat))
        {
            if (!silent)
                MessageBox.Show("Сначала выберите папку и BAT-файл!", "Zapret", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }

        string batPath = Path.Combine(selectedFolder, selectedBat);
        if (!File.Exists(batPath))
        {
            if (!silent)
                MessageBox.Show("BAT-файл не найден!", "Zapret", MessageBoxButtons.OK, MessageBoxIcon.Error);
            return;
        }

        if (ZapretEngine.IsZapretServiceRunning())
        {
            if (!silent)
                MessageBox.Show(
                    "Обнаружена запущенная служба Windows «zapret».\r\nУдалите её через service.bat (пункт Remove Services), иначе скрипт не сможет запуститься.",
                    "Zapret", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }

        Cursor prev = Cursor.Current;
        Cursor.Current = Cursors.WaitCursor;
        try
        {
            ZapretEngine.StopAll(selectedFolder, false);
            ZapretEngine.StartBat(selectedFolder, selectedBat);
        }
        finally
        {
            Cursor.Current = prev;
        }

        UpdateStatusUI(true);
    }

    private void StopZapret(bool unloadDriver)
    {
        Cursor prev = Cursor.Current;
        Cursor.Current = Cursors.WaitCursor;
        try
        {
            ZapretEngine.StopAll(selectedFolder, unloadDriver);
        }
        finally
        {
            Cursor.Current = prev;
        }

        UpdateStatusUI(true);
    }

    private void UpdateStatusUI(bool force)
    {
        bool running = ZapretEngine.IsAnyRunning();
        int stateInt = running ? 1 : 0;
        string runningEngine = ZapretEngine.GetRunningEngineName();
        string engineLabel = !string.IsNullOrEmpty(runningEngine) ? runningEngine : detectedEngine;
        string name = string.IsNullOrEmpty(selectedBat) ? (string.IsNullOrEmpty(engineLabel) ? "winws2.exe" : engineLabel) : selectedBat;
        string subKey = name + "|" + engineLabel;

        if (!force && stateInt == lastRunningState && subKey == lastSubKey)
            return;

        lastRunningState = stateInt;
        lastSubKey = subKey;

        UpdateStatusBadgeColors(running);

        if (running)
        {
            lblStatusBadge.Text = "\u25CF  Работает";
            lblSubStatus.Text = string.IsNullOrEmpty(engineLabel)
                ? ("Активен: " + name)
                : (name + " \u00B7 " + engineLabel);
            trayIcon.Icon = iconRunning;
            string tip = "Zapret \u2014 Работает (" + name + ")";
            trayIcon.Text = tip.Length > 63 ? tip.Substring(0, 63) : tip;
            trayStatusItem.Text = "\u25CF  Работает: " + name;
            trayToggleItem.Text = "\u25A0  Остановить";
            btnStart.Enabled = false;
            btnStop.Enabled = true;
        }
        else
        {
            lblStatusBadge.Text = "\u25CF  Остановлен";
            lblSubStatus.Text = string.IsNullOrEmpty(engineLabel)
                ? "Процесс не запущен"
                : ("Остановлен \u00B7 " + engineLabel);
            trayIcon.Icon = iconStopped;
            trayIcon.Text = "Zapret \u2014 Остановлен";
            trayStatusItem.Text = "Zapret: Остановлен";
            trayToggleItem.Text = "\u25B6  Запустить";
            btnStart.Enabled = true;
            btnStop.Enabled = false;
        }

        btnStart.Invalidate();
        btnStop.Invalidate();
    }

    private void SaveConfig()
    {
        try
        {
            File.WriteAllLines(configPath, new string[] { selectedFolder, selectedBat }, new UTF8Encoding(false));
        }
        catch {}
    }

    private void LoadConfig()
    {
        try
        {
            string pathToRead = File.Exists(configPath) ? configPath : (File.Exists(legacyConfigPath) ? legacyConfigPath : "");
            if (!string.IsNullOrEmpty(pathToRead))
            {
                string[] lines = File.ReadAllLines(pathToRead, Encoding.UTF8);
                if (lines.Length >= 1 && Directory.Exists(lines[0].Trim()))
                {
                    selectedFolder = lines[0].Trim();
                }
                if (lines.Length >= 2 && !string.IsNullOrEmpty(lines[1].Trim()) && !string.IsNullOrEmpty(selectedFolder))
                {
                    string cand = lines[1].Trim();
                    if (File.Exists(Path.Combine(selectedFolder, cand)))
                    {
                        selectedBat = cand;
                    }
                }
            }

            if (string.IsNullOrEmpty(selectedFolder) || !Directory.Exists(selectedFolder))
            {
                string autoDir = ZapretEngine.AutoDetectFolder(baseDir);
                if (!string.IsNullOrEmpty(autoDir))
                {
                    selectedFolder = autoDir;
                    List<string> list = ZapretEngine.GetStrategies(selectedFolder);
                    if (list.Count > 0) selectedBat = list[0];
                    SaveConfig();
                }
            }

            if (!string.IsNullOrEmpty(selectedFolder))
            {
                PopulateBatMenu();
            }

            btnSelectBat.Text = string.IsNullOrEmpty(selectedBat) ? "Выберите файл..." : selectedBat;
            UpdatePathTooltip();
        }
        catch {}
    }

    [STAThread]
    public static void Main(string[] args)
    {
        try { NativeMethods.SetProcessDPIAware(); } catch {}
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);

        bool startInTray = false;
        bool autoStartBat = false;
        if (args != null)
        {
            foreach (string arg in args)
            {
                if (string.IsNullOrEmpty(arg)) continue;
                string a = arg.Trim().ToLowerInvariant();
                if (a == "-tray" || a == "/tray" || a == "--tray")
                    startInTray = true;
                else if (a == "-autostart" || a == "/autostart" || a == "--autostart")
                    autoStartBat = true;
            }
        }

        bool isAdmin = new WindowsPrincipal(WindowsIdentity.GetCurrent()).IsInRole(WindowsBuiltInRole.Administrator);
        if (!isAdmin)
        {
            try
            {
                ProcessStartInfo psi = new ProcessStartInfo();
                psi.FileName = Application.ExecutablePath;
                if (args != null && args.Length > 0)
                    psi.Arguments = string.Join(" ", args);
                psi.Verb = "runas";
                psi.UseShellExecute = true;
                Process.Start(psi);
            }
            catch {}
            return;
        }

        bool createdNew;
        using (Mutex mutex = new Mutex(true, @"Local\ZapretAppSingleInstanceMutex_v2", out createdNew))
        {
            if (!createdNew)
            {
                try
                {
                    using (EventWaitHandle existingEvt = EventWaitHandle.OpenExisting(@"Local\ZapretAppRestoreEvent_v2"))
                    {
                        existingEvt.Set();
                        return;
                    }
                }
                catch
                {
                    MessageBox.Show(
                        "Приложение уже открыто!",
                        "Zapret",
                        MessageBoxButtons.OK,
                        MessageBoxIcon.Information
                    );
                    return;
                }
            }

            using (EventWaitHandle restoreEvt = new EventWaitHandle(false, EventResetMode.AutoReset, @"Local\ZapretAppRestoreEvent_v2"))
            {
                Application.Run(new ZapretApp(restoreEvt, startInTray, autoStartBat));
            }
        }
    }
}