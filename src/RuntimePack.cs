using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Reflection;
using System.Management;
using System.Security.Principal;
using System.Text;
using System.Threading;

namespace RootSSHCarPlay
{
    public static class RuntimePack
    {
        public const string PayloadResource = "runtime_payload.zip";
        public const string RuntimeVersion = "20261225_carplay_v2";
        static readonly object gate = new object();
        static readonly string[] requiredFiles = new string[] {
            @"pyruntime\pythonw.exe", "agent_server.py", "rev_ssh_server.py", "fixip.template.sh",
            @"ssh\id_car", @"ssh\id_rev.pub", @"ssh\host_rev_key"
        };

        public static string RuntimeDir
        {
            get
            {
                string root = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "OneClickRootSSH");
                return Path.Combine(root, "runtime");
            }
        }

        static string MarkerPath { get { return Path.Combine(RuntimeDir, "runtime_version.txt"); } }

        public static bool IsReady()
        {
            try
            {
                if (!File.Exists(MarkerPath)) return false;
                string ver = File.ReadAllText(MarkerPath, Encoding.UTF8).Trim();
                if (!string.Equals(ver, RuntimeVersion, StringComparison.Ordinal)) return false;
                foreach (string rel in requiredFiles)
                    if (!File.Exists(Path.Combine(RuntimeDir, rel))) return false;
                return true;
            }
            catch { return false; }
        }

        public static bool NeedsExtract() { return !IsReady(); }

        public static string EnsureExtracted()
        {
            lock (gate)
            {
                if (IsReady()) return RuntimeDir;
                ExtractPayload();
                return RuntimeDir;
            }
        }

        public static string EnsureExtractedWithProgress(Action<int> progress)
        {
            lock (gate)
            {
                if (IsReady()) return RuntimeDir;
                ExtractPayload(progress);
                return RuntimeDir;
            }
        }

        static void ExtractPayload(Action<int> progress = null)
        {
            Directory.CreateDirectory(RuntimeDir);
            Assembly asm = Assembly.GetExecutingAssembly();
            Stream res = asm.GetManifestResourceStream(PayloadResource);
            if (res == null)
            {
                foreach (string n in asm.GetManifestResourceNames())
                {
                    if (n.EndsWith(PayloadResource, StringComparison.OrdinalIgnoreCase))
                    {
                        res = asm.GetManifestResourceStream(n);
                        break;
                    }
                }
            }
            if (res == null) throw new Exception("EXE 缺少内置运行环境资源 " + PayloadResource);
            byte[] zip;
            using (res)
            using (MemoryStream ms = new MemoryStream())
            {
                res.CopyTo(ms);
                zip = ms.ToArray();
            }
            Exception lastEx = null;
            for (int attempt = 0; attempt < 5; attempt++)
            {
                try
                {
                    ExtractZip(zip, RuntimeDir, progress);
                    lastEx = null;
                    break;
                }
                catch (Exception ex)
                {
                    lastEx = ex;
                    StopRuntimePythonProcesses();
                    Thread.Sleep(450);
                }
            }
            if (lastEx != null) throw lastEx;
            HardenPrivateKeys();
            try { File.WriteAllText(MarkerPath, RuntimeVersion, new UTF8Encoding(false)); } catch { }
        }

        static void StopRuntimePythonProcesses()
        {
            try
            {
                string rt = RuntimeDir;
                using (ManagementObjectSearcher s = new ManagementObjectSearcher(
                    "SELECT ProcessId,CommandLine FROM Win32_Process WHERE Name='pythonw.exe' OR Name='python.exe'"))
                {
                    foreach (ManagementObject o in s.Get())
                    {
                        string cmd = Convert.ToString(o["CommandLine"]);
                        if (string.IsNullOrEmpty(cmd)) continue;
                        if (cmd.IndexOf(rt, StringComparison.OrdinalIgnoreCase) < 0 &&
                            cmd.IndexOf("agent_server.py", StringComparison.OrdinalIgnoreCase) < 0 &&
                            cmd.IndexOf("rev_ssh_server.py", StringComparison.OrdinalIgnoreCase) < 0) continue;
                        try { Process.GetProcessById(Convert.ToInt32(o["ProcessId"])).Kill(); } catch { }
                    }
                }
            }
            catch { }
        }

        // OpenSSH 要求私钥只允许当前用户/SYSTEM 访问，否则会报 "Permissions are too open"
        static void HardenPrivateKeys()
        {
            string[] keys = new string[] { @"ssh\id_car", @"ssh\id_rev", @"ssh\host_rev_key" };
            string sid = "";
            try { sid = WindowsIdentity.GetCurrent().User.Value; } catch { }
            if (string.IsNullOrEmpty(sid)) return;
            foreach (string rel in keys)
            {
                string path = Path.Combine(RuntimeDir, rel);
                if (!File.Exists(path)) continue;
                try
                {
                    ProcessStartInfo psi = new ProcessStartInfo("icacls.exe",
                        string.Format("\"{0}\" /inheritance:r /grant:r \"*{1}:F\" \"*S-1-5-18:F\" /Q", path, sid));
                    psi.UseShellExecute = false;
                    psi.CreateNoWindow = true;
                    using (Process p = Process.Start(psi))
                    {
                        p.WaitForExit(5000);
                    }
                }
                catch { }
            }
        }

        static int FindEocd(byte[] z)
        {
            int min = Math.Max(0, z.Length - 65557);
            for (int i = z.Length - 22; i >= min; i--)
            {
                if (ReadU32(z, i) == 0x06054b50u) return i;
            }
            return -1;
        }
        static ushort ReadU16(byte[] b, int o) { return (ushort)(b[o] | (b[o + 1] << 8)); }
        static uint ReadU32(byte[] b, int o)
        {
            return (uint)(b[o] | (b[o + 1] << 8) | (b[o + 2] << 16) | (b[o + 3] << 24));
        }

        static void ExtractZip(byte[] zip, string destRoot, Action<int> progress)
        {
            int eocd = FindEocd(zip);
            if (eocd < 0) throw new Exception("内置运行环境压缩包损坏（找不到 EOCD）");
            int entries = ReadU16(zip, eocd + 10);
            uint cdOffset = ReadU32(zip, eocd + 16);
            int p = (int)cdOffset;
            string rootFull = Path.GetFullPath(destRoot);
            if (!rootFull.EndsWith(Path.DirectorySeparatorChar.ToString())) rootFull += Path.DirectorySeparatorChar;
            for (int n = 0; n < entries; n++)
            {
                if (p + 46 > zip.Length || ReadU32(zip, p) != 0x02014b50u) break;
                ushort method = ReadU16(zip, p + 10);
                uint csize = ReadU32(zip, p + 20);
                ushort nameLen = ReadU16(zip, p + 28);
                ushort extraLen = ReadU16(zip, p + 30);
                ushort commentLen = ReadU16(zip, p + 32);
                uint localOff = ReadU32(zip, p + 42);
                string name = Encoding.UTF8.GetString(zip, p + 46, nameLen).Replace('\\', '/');
                p += 46 + nameLen + extraLen + commentLen;
                if (name.Length == 0) continue;
                if (name.EndsWith("/"))
                {
                    string dirRel = name.TrimEnd('/').Replace('/', Path.DirectorySeparatorChar);
                    string dirFull = Path.GetFullPath(Path.Combine(destRoot, dirRel));
                    if (dirFull.StartsWith(rootFull, StringComparison.OrdinalIgnoreCase)) Directory.CreateDirectory(dirFull);
                    continue;
                }
                string rel = name.Replace('/', Path.DirectorySeparatorChar);
                string full = Path.GetFullPath(Path.Combine(destRoot, rel));
                if (!full.StartsWith(rootFull, StringComparison.OrdinalIgnoreCase))
                    throw new Exception("内置压缩包包含非法路径：" + name);
                Directory.CreateDirectory(Path.GetDirectoryName(full));
                int lp = (int)localOff;
                if (lp + 30 > zip.Length || ReadU32(zip, lp) != 0x04034b50u)
                    throw new Exception("内置压缩包条目损坏：" + name);
                ushort lNameLen = ReadU16(zip, lp + 26);
                ushort lExtraLen = ReadU16(zip, lp + 28);
                int dataOff = lp + 30 + lNameLen + lExtraLen;
                if (dataOff + (long)csize > zip.Length)
                    throw new Exception("内置压缩包数据越界：" + name);
                using (FileStream fs = new FileStream(full, FileMode.Create, FileAccess.Write, FileShare.None))
                {
                    if (method == 0)
                    {
                        fs.Write(zip, dataOff, (int)csize);
                    }
                    else if (method == 8)
                    {
                        using (MemoryStream input = new MemoryStream(zip, dataOff, (int)csize, false))
                        using (DeflateStream ds = new DeflateStream(input, CompressionMode.Decompress))
                        {
                            byte[] buf = new byte[65536];
                            int r;
                            while ((r = ds.Read(buf, 0, buf.Length)) > 0) fs.Write(buf, 0, r);
                        }
                    }
                    else
                    {
                        throw new Exception("不支持的压缩方式 " + method + "：" + name);
                    }
                }
                if (progress != null && n > 0 && (n % 40) == 0)
                {
                    try { progress((int)(n * 100L / Math.Max(1, entries))); } catch { }
                }
            }
            if (progress != null) { try { progress(100); } catch { } }
        }
    }
}