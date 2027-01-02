using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Threading;

namespace RootSSHCarPlay
{
    public sealed class LvmOpResult
    {
        public bool Ok;
        public string Msg = "";
        public long BytesPerSector = 512;
        public long DiskLength;
        public int Win32;
    }

    // 300.12 车机的 LVM 触发链：整盘写 128 MiB 镜像（AMD / Atom 两套）
    // LBA 0..20 = AMD 的 B_66030 或 Atom 的 loader+LVM 元数据；LBA 131072 = 8192 字节 root 代理。
    public static class LvmUsb
    {
        public const long ImageSize = 128L * 1024 * 1024;
        public const int BlobBytes = 10752;
        public const int AgentLba = 131072;
        public const int AgentBytes = 8192;
        public const string BlobSha256 = "2c04da1726c033708702cd8fe850fc7c1171e9297fbb23ef117185b49777122c";
        public const string AtomBlobSha256 = "2e464007602a4e54a718af15bf70e0e01f6c3cd2ced640b1a1858cc4caaa8233";
        public const string AtomBaseGzSha256 = "1b5ebb87dbea952841149c8a1332fa67b2e70d9b358890da6ad4c8e50deaa3df";
        public const string MarkerBlobSha256 = "9712955f44fdc3654e8acbde9df0139411dcf7fa8977a795d0870487e56c18aa";
        public const long PlaidBoxLogLba = 262144;
        public const long PlaidBoxRcLba = 262272;

        const uint GENERIC_READ = 0x80000000;
        const uint GENERIC_WRITE = 0x40000000;
        const uint FILE_SHARE_READ = 0x00000001;
        const uint FILE_SHARE_WRITE = 0x00000002;
        const uint OPEN_EXISTING = 3;
        const uint FILE_FLAG_WRITE_THROUGH = 0x80000000;
        const uint IOCTL_DISK_GET_LENGTH_INFO = 0x0007405C;
        const uint IOCTL_DISK_GET_DRIVE_GEOMETRY_EX = 0x000700A0;
        const uint FILE_BEGIN = 0;
        const uint FSCTL_LOCK_VOLUME = 0x00090018;
        const uint FSCTL_UNLOCK_VOLUME = 0x0009001C;
        const uint FSCTL_DISMOUNT_VOLUME = 0x00090020;
        const uint IOCTL_VOLUME_GET_VOLUME_DISK_EXTENTS = 0x00560000;
        static readonly IntPtr INVALID_HANDLE_VALUE = new IntPtr(-1);

        [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
        static extern IntPtr CreateFileW(string name, uint access, uint share, IntPtr sec, uint disp, uint flags, IntPtr tmpl);
        [DllImport("kernel32.dll", SetLastError = true)]
        static extern bool ReadFile(IntPtr h, byte[] buf, uint n, out uint read, IntPtr ov);
        [DllImport("kernel32.dll", SetLastError = true)]
        static extern bool WriteFile(IntPtr h, byte[] buf, uint n, out uint written, IntPtr ov);
        [DllImport("kernel32.dll", SetLastError = true)]
        static extern bool SetFilePointerEx(IntPtr h, long dist, out long newptr, uint method);
        [DllImport("kernel32.dll", SetLastError = true)]
        static extern bool DeviceIoControl(IntPtr h, uint code, IntPtr inb, uint inl, out long outb, uint outl, out uint ret, IntPtr ov);
        [DllImport("kernel32.dll", SetLastError = true, EntryPoint = "DeviceIoControl")]
        static extern bool DeviceIoControlRaw(IntPtr h, uint code, IntPtr inb, uint inl, IntPtr outb, uint outl, out uint ret, IntPtr ov);
        [DllImport("kernel32.dll", SetLastError = true, EntryPoint = "DeviceIoControl")]
        static extern bool DeviceIoControlBytes(IntPtr h, uint code, IntPtr inb, uint inl, byte[] outb, uint outl, out uint ret, IntPtr ov);
        [DllImport("kernel32.dll", SetLastError = true)]
        static extern bool FlushFileBuffers(IntPtr h);
        [DllImport("kernel32.dll", SetLastError = true)]
        static extern bool CloseHandle(IntPtr h);
        [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
        static extern IntPtr FindFirstVolumeW(StringBuilder name, uint len);
        [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
        static extern bool FindNextVolumeW(IntPtr h, StringBuilder name, uint len);
        [DllImport("kernel32.dll", SetLastError = true)]
        static extern bool FindVolumeClose(IntPtr h);

        static string Dev(int index)
        {
            return @"\\.\PhysicalDrive" + index;
        }

        static string Win32Text(int e)
        {
            switch (e)
            {
                case 5: return "拒绝访问（需要管理员权限，或卷未卸载/被占用）";
                case 19: return "U 盘写保护";
                case 21: return "设备未就绪（U 盘被拔出或未识别）";
                case 23: return "数据校验错误（U 盘可能有坏块）";
                case 32: return "设备被占用（关闭资源管理器/杀毒软件对该盘的占用后重试）";
                case 87: return "参数错误（扇区大小不匹配）";
                case 1117: return "设备 I/O 错误（U 盘可能损坏）";
                case 121: return "信号灯超时（设备无响应）";
                default: return "Win32 错误码 " + e;
            }
        }

        static string Sha256Hex(byte[] data, int offset, int count)
        {
            using (SHA256 sha = SHA256.Create())
            {
                byte[] h = sha.ComputeHash(data, offset, count);
                StringBuilder sb = new StringBuilder();
                for (int i = 0; i < h.Length; i++) sb.Append(h[i].ToString("x2"));
                return sb.ToString();
            }
        }

        static long DiskLength(IntPtr h)
        {
            long len;
            uint got;
            if (DeviceIoControl(h, IOCTL_DISK_GET_LENGTH_INFO, IntPtr.Zero, 0, out len, 8, out got, IntPtr.Zero))
                return len;
            return 0;
        }

        static long QueryBytesPerSector(IntPtr h)
        {
            IntPtr buf = Marshal.AllocHGlobal(1024);
            try
            {
                uint got;
                if (DeviceIoControlRaw(h, IOCTL_DISK_GET_DRIVE_GEOMETRY_EX, IntPtr.Zero, 0, buf, 1024, out got, IntPtr.Zero))
                {
                    uint bps = (uint)Marshal.ReadInt32(buf, 20);
                    if (bps >= 512 && bps <= 65536 && (bps & (bps - 1)) == 0) return bps;
                }
            }
            finally { Marshal.FreeHGlobal(buf); }
            return 512;
        }

        static bool ReadAt(IntPtr h, long off, int bytes, byte[] buf, out int err)
        {
            long newPtr;
            if (!SetFilePointerEx(h, off, out newPtr, FILE_BEGIN))
            {
                err = Marshal.GetLastWin32Error();
                return false;
            }
            uint rd;
            if (!ReadFile(h, buf, (uint)bytes, out rd, IntPtr.Zero) || rd != (uint)bytes)
            {
                err = Marshal.GetLastWin32Error();
                if (err == 0) err = -1;
                return false;
            }
            err = 0;
            return true;
        }

        static bool WriteAt(IntPtr h, long off, int bytes, byte[] buf, out int err)
        {
            long newPtr;
            if (!SetFilePointerEx(h, off, out newPtr, FILE_BEGIN))
            {
                err = Marshal.GetLastWin32Error();
                return false;
            }
            uint wr;
            if (!WriteFile(h, buf, (uint)bytes, out wr, IntPtr.Zero) || wr != (uint)bytes)
            {
                err = Marshal.GetLastWin32Error();
                if (err == 0) err = -1;
                return false;
            }
            if (!FlushFileBuffers(h))
            {
                err = Marshal.GetLastWin32Error();
                return false;
            }
            err = 0;
            return true;
        }

        sealed class VolLock
        {
            public readonly List<IntPtr> Handles = new List<IntPtr>();
            public readonly List<string> Names = new List<string>();
            public string Err = "";
            public int CountOnDisk = 0;
            public bool Failed
            {
                get { return Err.Length > 0 && Handles.Count < Math.Max(CountOnDisk, 1); }
            }
        }

        static bool VolumeOnDisk(IntPtr vol, int diskIndex)
        {
            byte[] buf = new byte[8 + 24 * 64];
            uint got;
            if (!DeviceIoControlBytes(vol, IOCTL_VOLUME_GET_VOLUME_DISK_EXTENTS, IntPtr.Zero, 0,
                                      buf, (uint)buf.Length, out got, IntPtr.Zero))
                return false;
            int n = BitConverter.ToInt32(buf, 0);
            if (n < 0 || n > 64) return false;
            for (int i = 0; i < n; i++)
            {
                if (BitConverter.ToInt32(buf, 8 + i * 24) == diskIndex) return true;
            }
            return false;
        }

        static VolLock LockVolumesOnDisk(int diskIndex)
        {
            VolLock res = new VolLock();
            StringBuilder sb = new StringBuilder(260);
            IntPtr find = FindFirstVolumeW(sb, (uint)sb.Capacity);
            if (find == INVALID_HANDLE_VALUE)
            {
                res.Err = "枚举卷失败：" + Win32Text(Marshal.GetLastWin32Error());
                return res;
            }
            try
            {
                do
                {
                    string vpath = sb.ToString().TrimEnd('\\');
                    IntPtr hv = CreateFileW(vpath, GENERIC_READ | GENERIC_WRITE,
                                            FILE_SHARE_READ | FILE_SHARE_WRITE, IntPtr.Zero, OPEN_EXISTING, 0, IntPtr.Zero);
                    if (hv == INVALID_HANDLE_VALUE) continue;
                    if (!VolumeOnDisk(hv, diskIndex)) { CloseHandle(hv); continue; }
                    res.CountOnDisk++;
                    bool locked = false;
                    uint got;
                    for (int t = 0; t < 15; t++)
                    {
                        if (DeviceIoControlRaw(hv, FSCTL_LOCK_VOLUME, IntPtr.Zero, 0, IntPtr.Zero, 0, out got, IntPtr.Zero))
                        {
                            locked = true;
                            break;
                        }
                        Thread.Sleep(200);
                    }
                    if (!locked)
                    {
                        res.Err = "卷 " + vpath + " 无法锁定（" + Win32Text(Marshal.GetLastWin32Error()) + "）";
                        CloseHandle(hv);
                        continue;
                    }
                    FlushFileBuffers(hv);
                    if (!DeviceIoControlRaw(hv, FSCTL_DISMOUNT_VOLUME, IntPtr.Zero, 0, IntPtr.Zero, 0, out got, IntPtr.Zero))
                    {
                        res.Err = "卷 " + vpath + " 卸载失败（" + Win32Text(Marshal.GetLastWin32Error()) + "）";
                        DeviceIoControlRaw(hv, FSCTL_UNLOCK_VOLUME, IntPtr.Zero, 0, IntPtr.Zero, 0, out got, IntPtr.Zero);
                        CloseHandle(hv);
                        continue;
                    }
                    res.Handles.Add(hv);
                    res.Names.Add(vpath);
                } while (FindNextVolumeW(find, sb, (uint)sb.Capacity));
            }
            finally { FindVolumeClose(find); }
            return res;
        }

        static void ReleaseVolumes(VolLock v)
        {
            if (v == null) return;
            for (int i = 0; i < v.Handles.Count; i++)
            {
                uint got;
                DeviceIoControlRaw(v.Handles[i], FSCTL_UNLOCK_VOLUME, IntPtr.Zero, 0, IntPtr.Zero, 0, out got, IntPtr.Zero);
                CloseHandle(v.Handles[i]);
            }
            v.Handles.Clear();
        }

        static string WriteFailText(int e)
        {
            switch (e)
            {
                case 5: return "写扇区被拒（ACCESS_DENIED）：卷未卸载或被其他程序占用，请关闭资源管理器/杀毒软件对该盘的占用后重试";
                case 32: return "设备被占用（残留句柄未释放），关掉占用该盘的程序后重试";
                default: return Win32Text(e);
            }
        }

        public static bool IsLvmBootDisk(int diskIndex, out string msg)
        {
            msg = "";
            IntPtr h = CreateFileW(Dev(diskIndex), GENERIC_READ, FILE_SHARE_READ | FILE_SHARE_WRITE,
                                   IntPtr.Zero, OPEN_EXISTING, 0, IntPtr.Zero);
            if (h == INVALID_HANDLE_VALUE) return false;
            try
            {
                byte[] blob = new byte[BlobBytes];
                int err;
                if (!ReadAt(h, 0, BlobBytes, blob, out err)) return false;
                string sha = Sha256Hex(blob, 0, BlobBytes);
                if (string.Equals(sha, BlobSha256, StringComparison.OrdinalIgnoreCase))
                {
                    msg = "300.12 AMD LVM 启动盘（B_66030 blob 校验通过）";
                    return true;
                }
                if (string.Equals(sha, AtomBlobSha256, StringComparison.OrdinalIgnoreCase))
                {
                    msg = "300.12 Atom LVM 启动盘（Atom 基础镜像校验通过）";
                    return true;
                }
                if (string.Equals(sha, MarkerBlobSha256, StringComparison.OrdinalIgnoreCase))
                {
                    msg = "300.12 官方 marker 盘（B_66030_v3 blob 校验通过）";
                    return true;
                }
                return false;
            }
            catch { return false; }
            finally { CloseHandle(h); }
        }

        public static LvmOpResult ValidateImageForWrite(byte[] image)
        {
            LvmOpResult r = new LvmOpResult();
            if (image == null || image.Length != ImageSize)
            {
                r.Msg = "镜像大小错误，应为 128 MiB";
                return r;
            }
            string lba0Sha = Sha256Hex(image, 0, BlobBytes);
            bool isAmd = string.Equals(lba0Sha, BlobSha256, StringComparison.OrdinalIgnoreCase);
            bool isAtom = string.Equals(lba0Sha, AtomBlobSha256, StringComparison.OrdinalIgnoreCase);
            if (!isAmd && !isAtom)
            {
                r.Msg = "镜像 LBA0 不是已知的 300.12 AMD/Atom 加载器";
                return r;
            }
            int abase = AgentLba * 512;
            string head = Encoding.ASCII.GetString(image, abase, 9);
            if (head != "#!/bin/sh")
            {
                r.Msg = "镜像 LBA 131072 没有 root 代理";
                return r;
            }
            string agent = Encoding.ASCII.GetString(image, abase, AgentBytes);
            int nul = agent.IndexOf('\0');
            if (nul >= 0) agent = agent.Substring(0, nul);
            if (agent.IndexOf("REV_HOSTS=\"", StringComparison.Ordinal) < 0 ||
                agent.IndexOf("REV_PORT=\"", StringComparison.Ordinal) < 0)
            {
                r.Msg = "镜像 root 代理缺少 REV_HOSTS/REV_PORT";
                return r;
            }
            if (isAtom)
            {
                if (agent.IndexOf("troot_reverse_known_hosts", StringComparison.Ordinal) < 0 ||
                    agent.IndexOf("StrictHostKeyChecking=yes", StringComparison.Ordinal) < 0)
                {
                    r.Msg = "Atom 镜像 root 代理缺少严格主机指纹配置";
                    return r;
                }
                if (agent.IndexOf("@@", StringComparison.Ordinal) >= 0)
                {
                    r.Msg = "Atom 镜像 root 代理仍含未替换的占位符";
                    return r;
                }
            }
            else
            {
                if (agent.IndexOf("__CAR_PUBKEY__", StringComparison.Ordinal) >= 0 ||
                    agent.IndexOf("__REV_PRIVKEY__", StringComparison.Ordinal) >= 0)
                {
                    r.Msg = "镜像 root 代理仍含未替换的密钥占位符";
                    return r;
                }
            }
            r.Ok = true;
            r.Msg = isAtom ? "Atom 镜像结构校验通过" : "AMD 镜像结构校验通过";
            return r;
        }

        static bool AllZero(byte[] buf, int offset, int count)
        {
            for (int i = 0; i < count; i++) if (buf[offset + i] != 0) return false;
            return true;
        }

        static string LastAsciiLogLine(byte[] buf, int length)
        {
            string text = Encoding.ASCII.GetString(buf, 0, Math.Min(length, buf.Length));
            string[] parts = text.Split(new char[] { '\n' }, StringSplitOptions.RemoveEmptyEntries);
            for (int i = parts.Length - 1; i >= 0; i--)
            {
                string s = parts[i].Replace("\r", "").Trim();
                if (s.Length == 0) continue;
                bool printable = true;
                for (int j = 0; j < s.Length; j++)
                {
                    char c = s[j];
                    if (c < 32 || c > 126) { printable = false; break; }
                }
                if (!printable) continue;
                if (s.Length > 96) s = s.Substring(0, 96);
                return s;
            }
            return "";
        }

        public static LvmOpResult Inspect(int index)
        {
            LvmOpResult r = new LvmOpResult();
            IntPtr h = CreateFileW(Dev(index), GENERIC_READ, FILE_SHARE_READ | FILE_SHARE_WRITE,
                                   IntPtr.Zero, OPEN_EXISTING, 0, IntPtr.Zero);
            if (h == INVALID_HANDLE_VALUE)
            {
                r.Win32 = Marshal.GetLastWin32Error();
                r.Msg = "打不开磁盘：" + Win32Text(r.Win32);
                return r;
            }
            try
            {
                long len = DiskLength(h);
                if (len <= 0) { r.Msg = "读不到磁盘大小"; return r; }
                r.DiskLength = len;
                r.BytesPerSector = QueryBytesPerSector(h);
                if (len < ImageSize)
                {
                    r.Ok = true;
                    r.Msg = "U 盘只有 " + (len / 1024 / 1024) + " MiB（< 128 MiB），不是 300.12 触发盘；\n300.12 要求 512 字节扇区、实际容量至少 128 MiB（建议 8GB 普通 U 盘）";
                    return r;
                }
                byte[] blob = new byte[BlobBytes];
                int e;
                if (!ReadAt(h, 0, BlobBytes, blob, out e))
                {
                    r.Win32 = e;
                    r.Msg = "读取 LBA0 失败：" + Win32Text(e);
                    return r;
                }
                byte[] agent = new byte[AgentBytes];
                if (!ReadAt(h, (long)AgentLba * 512, AgentBytes, agent, out e))
                {
                    r.Win32 = e;
                    r.Msg = "读取 LBA 131072 失败：" + Win32Text(e);
                    return r;
                }
                string blobSha = Sha256Hex(blob, 0, BlobBytes);
                bool isSshLoader = string.Equals(blobSha, BlobSha256, StringComparison.OrdinalIgnoreCase);
                bool isAtomLoader = string.Equals(blobSha, AtomBlobSha256, StringComparison.OrdinalIgnoreCase);
                bool isMarkerBlob = string.Equals(blobSha, MarkerBlobSha256, StringComparison.OrdinalIgnoreCase);
                string head = Encoding.ASCII.GetString(blob, 0, 16);
                string lbaHead = Encoding.ASCII.GetString(agent, 0, 9);
                string lbaText = Encoding.ASCII.GetString(agent, 0, AgentBytes);
                int nul = lbaText.IndexOf('\0');
                if (nul >= 0) lbaText = lbaText.Substring(0, nul);
                string agentInfo = "";
                if (lbaHead == "#!/bin/sh" && lbaText.IndexOf("REV_HOSTS=\"", StringComparison.Ordinal) >= 0)
                {
                    string hosts = ExtractQuoted(lbaText, "REV_HOSTS=\"");
                    string port = ExtractQuoted(lbaText, "REV_PORT=\"");
                    agentInfo = "LBA 131072 有 SSH root 代理" + (hosts.Length > 0 ? "（反连主机：" + hosts + (port.Length > 0 ? "，端口：" + port : "") + "）" : "");
                }
                else if (lbaText.IndexOf("plaidbox", StringComparison.OrdinalIgnoreCase) >= 0 ||
                         lbaText.IndexOf("/opt/games/usr/appstore", StringComparison.Ordinal) >= 0 ||
                         lbaText.IndexOf("pb-install", StringComparison.Ordinal) >= 0)
                {
                    agentInfo = "LBA 131072 是 PlaidBox 第二阶段安装脚本";
                }
                else if (lbaHead == "#!/bin/sh")
                {
                    agentInfo = "LBA 131072 有 shell 脚本（不是已知 SSH 代理 / PlaidBox 脚本）";
                }
                else if (AllZero(agent, 0, 512))
                {
                    agentInfo = "LBA 131072 为全 0（marker 尚未写入，root 未触发）";
                }
                else if (lbaText.IndexOf("MARKER-", StringComparison.Ordinal) >= 0 ||
                         lbaText.IndexOf("uid=0(root)", StringComparison.Ordinal) >= 0)
                {
                    agentInfo = "LBA 131072 已写入 root marker（uid=0(root)）";
                }
                else
                {
                    agentInfo = "LBA 131072 无 root 代理";
                }

                List<string> bits = new List<string>();
                if (isSshLoader) bits.Add("LBA0 是 300.12 AMD 加载器（B_66030 blob 校验通过）");
                else if (isAtomLoader) bits.Add("LBA0 是 300.12 Atom 加载器（Atom 基础镜像校验通过）");
                else if (isMarkerBlob) bits.Add("LBA0 是官方 B_66030_v3 marker 镜像（blob 校验通过）");
                else bits.Add("LBA0 不是已知的 300.12 加载器（" + (head.Length > 0 ? head.Replace("\n", " ").Replace("\r", "") : "空") + "）");
                bits.Add(agentInfo);

                if (isSshLoader || isAtomLoader)
                {
                    byte[] msec = new byte[512];
                    if (ReadAt(h, 131329L * 512, 512, msec, out e))
                        bits.Add(msec[0] == 0x4C ? "加载器已运行过（LBA 131329 标记=0x4C）" : "LBA 131329 标记=0x" + msec[0].ToString("X2"));
                }

                byte[] logBuf = new byte[128 * 512];
                if (ReadAt(h, PlaidBoxLogLba * 512, logBuf.Length, logBuf, out e) && !AllZero(logBuf, 0, logBuf.Length))
                {
                    string logLine = LastAsciiLogLine(logBuf, logBuf.Length);
                    byte[] rcBuf = new byte[512];
                    string rcText = "";
                    if (ReadAt(h, PlaidBoxRcLba * 512, rcBuf.Length, rcBuf, out e))
                    {
                        rcText = Encoding.ASCII.GetString(rcBuf, 0, rcBuf.Length);
                        int rn = rcText.IndexOf('\0');
                        if (rn >= 0) rcText = rcText.Substring(0, rn);
                        rcText = rcText.Replace("\r", "").Replace("\n", " ").Trim();
                    }
                    bits.Add("LBA 262144 有 PlaidBox 安装日志" + (rcText.Length > 0 ? "，退出码 " + rcText : "") + (logLine.Length > 0 ? "，末尾：" + logLine : ""));
                }

                r.Ok = true;
                r.Msg = string.Join("，", bits.ToArray());
                return r;
            }
            finally { CloseHandle(h); }
        }

        static string ExtractQuoted(string text, string prefix)
        {
            int p = text.IndexOf(prefix, StringComparison.Ordinal);
            if (p < 0) return "";
            p += prefix.Length;
            int q = text.IndexOf('"', p);
            if (q < 0) return "";
            return text.Substring(p, q - p);
        }

        public static LvmOpResult Write(int index, byte[] image)
        {
            LvmOpResult r = new LvmOpResult();
            if (index == 0)
            {
                r.Msg = "拒绝写磁盘 0（系统盘）。请插入 U 盘后重选。";
                return r;
            }
            LvmOpResult vr = ValidateImageForWrite(image);
            if (!vr.Ok) { r.Msg = vr.Msg; return r; }
            IntPtr h = CreateFileW(Dev(index), GENERIC_READ | GENERIC_WRITE, FILE_SHARE_READ | FILE_SHARE_WRITE,
                                   IntPtr.Zero, OPEN_EXISTING, FILE_FLAG_WRITE_THROUGH, IntPtr.Zero);
            if (h == INVALID_HANDLE_VALUE)
            {
                r.Win32 = Marshal.GetLastWin32Error();
                r.Msg = "打不开磁盘：" + Win32Text(r.Win32);
                return r;
            }
            VolLock vl = null;
            try
            {
                long len = DiskLength(h);
                if (len <= 0) { r.Msg = "读不到磁盘大小"; return r; }
                if (len < ImageSize)
                {
                    r.Msg = "U 盘只有 " + (len / 1024 / 1024) + " MiB（< 128 MiB），放不下 300.12 镜像";
                    return r;
                }
                long bps = QueryBytesPerSector(h);
                r.BytesPerSector = bps;
                r.DiskLength = len;
                if (bps != 512)
                {
                    r.Msg = "这块 U 盘逻辑扇区是 " + bps + " 字节，300.12 镜像需要 512 字节扇区的 U 盘";
                    return r;
                }
                vl = LockVolumesOnDisk(index);
                if (vl.Handles.Count < vl.CountOnDisk || vl.Failed)
                {
                    r.Win32 = 5;
                    r.Msg = "写盘前无法卸载该盘上的卷：" + (vl.Err.Length > 0 ? vl.Err : "未知错误")
                        + "。请先关掉资源管理器/杀毒软件对该盘的占用后重试。";
                    return r;
                }
                const int step = 4 * 1024 * 1024;
                int err;
                for (int off = 0; off < image.Length; off += step)
                {
                    int n = Math.Min(step, image.Length - off);
                    byte[] chunk = new byte[n];
                    Buffer.BlockCopy(image, off, chunk, 0, n);
                    if (!WriteAt(h, off, n, chunk, out err))
                    {
                        r.Win32 = err;
                        r.Msg = "写盘失败于偏移 " + off + "：" + WriteFailText(err);
                        return r;
                    }
                }
            }
            finally
            {
                ReleaseVolumes(vl);
                CloseHandle(h);
            }

            IntPtr hv = CreateFileW(Dev(index), GENERIC_READ, FILE_SHARE_READ | FILE_SHARE_WRITE,
                                    IntPtr.Zero, OPEN_EXISTING, 0, IntPtr.Zero);
            if (hv == INVALID_HANDLE_VALUE)
            {
                r.Win32 = Marshal.GetLastWin32Error();
                r.Msg = "写入已提交，但重新打开回读校验失败：" + Win32Text(r.Win32);
                return r;
            }
            try
            {
                const int verifyStep = 4 * 1024 * 1024;
                byte[] buf = new byte[verifyStep];
                for (int off = 0; off < image.Length; off += verifyStep)
                {
                    int n = Math.Min(verifyStep, image.Length - off);
                    int e;
                    if (!ReadAt(hv, off, n, buf, out e))
                    {
                        r.Win32 = e;
                        r.Msg = "写入已提交，但回读校验失败于偏移 " + off + "：" + Win32Text(e);
                        return r;
                    }
                    for (int i = 0; i < n; i++)
                    {
                        if (buf[i] != image[off + i])
                        {
                            int abs = off + i;
                            string where;
                            if (abs < BlobBytes) where = "LBA0 加载器 blob 第 " + abs + " 字节";
                            else if (abs >= AgentLba * 512 && abs < AgentLba * 512 + AgentBytes)
                                where = "LBA 131072 SSH 代理第 " + (abs - AgentLba * 512) + " 字节";
                            else where = "偏移 " + abs + " 处";
                            r.Msg = "回读校验失败：" + where + "不一致，换一个 U 盘重试";
                            return r;
                        }
                    }
                }
                r.Ok = true;
                r.Msg = "成功：整盘写入 128 MiB 并逐字节回读校验通过";
                return r;
            }
            finally { CloseHandle(hv); }
        }

        public static string BuildRestoreScript(int diskIndex)
        {
            if (diskIndex < 0) throw new ArgumentOutOfRangeException("diskIndex");
            return "select disk " + diskIndex + "\r\n" +
                "attributes disk clear readonly\r\n" +
                "clean\r\n" +
                "convert mbr\r\n" +
                "create partition primary\r\n" +
                "select partition 1\r\n" +
                "format fs=exfat quick label=ROOTUSB\r\n" +
                "assign\r\n" +
                "exit\r\n";
        }

        public static string RestoreSelfTest()
        {
            try
            {
                string s = BuildRestoreScript(7);
                bool ok = s.IndexOf("select disk 7\r\n", StringComparison.Ordinal) == 0
                    && s.IndexOf("clean\r\n", StringComparison.Ordinal) > 0
                    && s.IndexOf("format fs=exfat quick label=ROOTUSB\r\n", StringComparison.Ordinal) > 0
                    && s.IndexOf("assign\r\n", StringComparison.Ordinal) > 0;
                bool rejected = false;
                try { BuildRestoreScript(-1); } catch { rejected = true; }
                return "ok=" + (ok && rejected) + " exfat=1 clean=1 rejected=" + rejected;
            }
            catch (Exception ex) { return "ok=False " + ex.Message; }
        }

        // 把 300.12 整盘触发盘清空并还原成普通 exFAT U 盘。
        // 只允许当前系统识别到的 USB 移动磁盘，绝不碰系统盘或内置硬盘。
        public static LvmOpResult RestoreUsb(int diskIndex)
        {
            LvmOpResult r = new LvmOpResult();
            try
            {
                if (diskIndex < 0) { r.Msg = "磁盘编号无效"; return r; }
                int sys = DiskInfo.GetSystemDiskIndex();
                if (diskIndex == sys || (sys < 0 && diskIndex == 0))
                {
                    r.Msg = "为安全已取消：不能操作系统盘或内置磁盘";
                    return r;
                }
                bool skipped;
                List<DiskInfo> usbs = DiskInfo.GetUsbDisks(out skipped);
                DiskInfo target = null;
                foreach (DiskInfo d in usbs) if (d.Index == diskIndex) { target = d; break; }
                if (target == null)
                {
                    r.Msg = "选中的磁盘不在 USB 移动磁盘列表里，为安全已取消（请重新插拔 U 盘并刷新）";
                    return r;
                }
                string script = BuildRestoreScript(diskIndex);
                string tmp = Path.Combine(Path.GetTempPath(), "rootssh_restore_" + Guid.NewGuid().ToString("N") + ".txt");
                string output = "";
                int rc = -1;
                DateTime deadline = DateTime.Now.AddSeconds(120);
                try
                {
                    File.WriteAllText(tmp, script, Encoding.ASCII);
                    ProcessStartInfo psi = new ProcessStartInfo("diskpart.exe", "/s \"" + tmp + "\"");
                    psi.UseShellExecute = false;
                    psi.CreateNoWindow = true;
                    psi.RedirectStandardOutput = true;
                    psi.RedirectStandardError = true;
                    StringBuilder so = new StringBuilder();
                    StringBuilder se = new StringBuilder();
                    using (Process p = new Process())
                    {
                        p.StartInfo = psi;
                        p.OutputDataReceived += delegate(object s, DataReceivedEventArgs e) { if (e.Data != null) so.AppendLine(e.Data); };
                        p.ErrorDataReceived += delegate(object s, DataReceivedEventArgs e) { if (e.Data != null) se.AppendLine(e.Data); };
                        p.Start();
                        p.BeginOutputReadLine();
                        p.BeginErrorReadLine();
                        while (!p.WaitForExit(300))
                        {
                            if (DateTime.Now > deadline)
                            {
                                try { p.Kill(); } catch { }
                                r.Msg = "还原超时（磁盘可能被其他程序占用）；请关闭资源管理器窗口和杀毒软件后重试";
                                return r;
                            }
                        }
                        p.WaitForExit();
                        rc = p.ExitCode;
                    }
                    output = (so.ToString() + "\n" + se.ToString()).Trim();
                }
                finally
                {
                    try { if (File.Exists(tmp)) File.Delete(tmp); } catch { }
                }
                string low = output.ToLowerInvariant();
                bool badWord = low.IndexOf("virtual disk service error", StringComparison.Ordinal) >= 0
                    || low.IndexOf("diskpart has encountered an error", StringComparison.Ordinal) >= 0
                    || low.IndexOf("拒绝访问", StringComparison.Ordinal) >= 0
                    || low.IndexOf("错误", StringComparison.Ordinal) >= 0
                    || low.IndexOf("失败", StringComparison.Ordinal) >= 0
                    || low.IndexOf("system cannot find", StringComparison.Ordinal) >= 0
                    || low.IndexOf("access is denied", StringComparison.Ordinal) >= 0;
                if (rc != 0 || badWord)
                {
                    string tail = output.Replace("\r", "");
                    string[] lines = tail.Split('\n');
                    string last = "";
                    for (int i = lines.Length - 1; i >= 0; i--)
                    {
                        string line = lines[i].Trim();
                        if (line.Length > 0 && !line.StartsWith("Leaving DiskPart", StringComparison.OrdinalIgnoreCase)) { last = line; break; }
                    }
                    if (last.Length > 200) last = last.Substring(0, 200);
                    r.Msg = "还原失败（diskpart 退出码 " + rc + "）" + (last.Length > 0 ? "：" + last : "；请确认 U 盘没被占用后重试");
                    return r;
                }
                Thread.Sleep(600);
                string lvmMsg;
                bool stillLvm = IsLvmBootDisk(diskIndex, out lvmMsg);
                if (stillLvm)
                {
                    r.Msg = "U 盘格式化完成，但仍检测到 300.12 触发盘标记（" + lvmMsg + "），请拔出重插后再试一次";
                    return r;
                }
                r.Ok = true;
                r.Msg = "还原完成：已清空并格式化为 exFAT，可当普通 U 盘使用";
                return r;
            }
            catch (Exception ex)
            {
                r.Msg = "还原失败：" + ex.Message;
                return r;
            }
        }

        public static string SelfTest(string runtimeDir)
        {
            try
            {
                string blobPath = Path.Combine(runtimeDir, @"lvm\B_66030_blob.bin");
                string tplPath = Path.Combine(runtimeDir, @"lvm\ssh_agent.sh");
                string atomGzPath = Path.Combine(runtimeDir, @"lvm\atom_base.img.gz");
                string atomLoaderPath = Path.Combine(runtimeDir, @"lvm\atom_loader.sh");
                string atomTplPath = Path.Combine(runtimeDir, @"lvm\atom_agent.sh");
                string pyPath = Path.Combine(runtimeDir, "lvm_usb.py");
                if (!File.Exists(blobPath) || !File.Exists(tplPath) || !File.Exists(pyPath) ||
                    !File.Exists(atomGzPath) || !File.Exists(atomLoaderPath) || !File.Exists(atomTplPath))
                    return "ok=False missing_files";
                byte[] blob = File.ReadAllBytes(blobPath);
                if (blob.Length != BlobBytes) return "ok=False blob_size";
                if (!string.Equals(Sha256Hex(blob, 0, BlobBytes), BlobSha256, StringComparison.OrdinalIgnoreCase))
                    return "ok=False blob_sha";
                byte[] agz = File.ReadAllBytes(atomGzPath);
                if (!string.Equals(Sha256Hex(agz, 0, agz.Length), AtomBaseGzSha256, StringComparison.OrdinalIgnoreCase))
                    return "ok=False atom_base_sha";
                string atomTpl = File.ReadAllText(atomTplPath, Encoding.ASCII);
                foreach (string ph in new string[] { "@@HOSTS@@", "@@PORT@@", "@@TUNNEL_PORT@@", "@@OPERATOR_PUBLIC@@", "@@REVERSE_PRIVATE@@", "@@REVERSE_HOSTS@@" })
                    if (atomTpl.IndexOf(ph, StringComparison.Ordinal) < 0)
                        return "ok=False atom_template_placeholders";
                if (atomTpl.IndexOf("BEGIN OPENSSH PRIVATE KEY", StringComparison.Ordinal) >= 0)
                    return "ok=False atom_template_has_private_key";
                string tpl = File.ReadAllText(tplPath, Encoding.ASCII);
                if (tpl.IndexOf("__CAR_PUBKEY__", StringComparison.Ordinal) < 0 ||
                    tpl.IndexOf("__REV_PRIVKEY__", StringComparison.Ordinal) < 0)
                    return "ok=False template_placeholders";
                if (tpl.IndexOf("BEGIN OPENSSH PRIVATE KEY", StringComparison.Ordinal) >= 0)
                    return "ok=False template_has_private_key";
                string py = File.ReadAllText(pyPath, Encoding.UTF8);
                if (py.IndexOf("__CAR_PUBKEY__", StringComparison.Ordinal) < 0 ||
                    py.IndexOf("B_66030_blob.bin", StringComparison.Ordinal) < 0)
                    return "ok=False builder_script";
                if (py.IndexOf("atom_base.img.gz", StringComparison.Ordinal) < 0 ||
                    py.IndexOf("ATOM_IMAGE_SHA256", StringComparison.Ordinal) < 0 ||
                    py.IndexOf("--mode", StringComparison.Ordinal) < 0)
                    return "ok=False atom_builder_script";
                return "ok=True image_mib=128 blob_sha=" + BlobSha256.Substring(0, 12) + " atom_blob_sha=" + AtomBlobSha256.Substring(0, 12) + " template_placeholders=1 atom_template=1";
            }
            catch (Exception ex)
            {
                return "ok=False " + ex.Message;
            }
        }
    }
}
