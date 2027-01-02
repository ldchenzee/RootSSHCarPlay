using System;
using System.IO;
using System.Reflection;
using System.Security.Cryptography;
using System.Windows.Forms;

namespace RootSSHCarPlay
{
    public static class IntegrityGuard
    {
        // 内置资源原始 SHA-256，被替换/改动会直接拒绝启动
        const string PayloadSha256 = "A9DDF1A5E9D26B8A1C9ACE45B59849F967A2C34FB5ACACD1E31614F2AEC3FD09";
        const string CatalogSha256 = "EEB94B52AD42676A21C78C550D27B2977BE212A1ED67EBA3AFF2110E9A99BA46";
        const string CarPlaySha256 = "A1C5A0978639566FCF7DDAB82F5EE0507F2202D5392DDAEB90BB728F3B58F44D";

        // 末尾 32 字节保存"除这 32 字节外整个 EXE"的 SHA-256，任何字节被改动都会校验失败
        static bool VerifySelfFile(out string error)
        {
            error = "";
            FileStream fs = null;
            try
            {
                string path = Application.ExecutablePath;
                if (string.IsNullOrEmpty(path)) path = Assembly.GetExecutingAssembly().Location;
                if (string.IsNullOrEmpty(path) || !File.Exists(path))
                {
                    error = "找不到程序文件";
                    return false;
                }
                fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
                long len = fs.Length;
                if (len <= 32)
                {
                    error = "程序文件不完整";
                    return false;
                }
                byte[] stored = new byte[32];
                fs.Seek(len - 32, SeekOrigin.Begin);
                int readTail = 0;
                while (readTail < 32)
                {
                    int n = fs.Read(stored, readTail, 32 - readTail);
                    if (n <= 0) break;
                    readTail += n;
                }
                if (readTail != 32)
                {
                    error = "程序文件读取不完整";
                    return false;
                }
                fs.Seek(0, SeekOrigin.Begin);
                byte[] actual;
                using (SHA256 sha = SHA256.Create())
                {
                    byte[] buf = new byte[1024 * 1024];
                    long remaining = len - 32;
                    while (remaining > 0)
                    {
                        int want = (int)Math.Min((long)buf.Length, remaining);
                        int n = fs.Read(buf, 0, want);
                        if (n <= 0)
                        {
                            error = "程序文件读取失败";
                            return false;
                        }
                        sha.TransformBlock(buf, 0, n, null, 0);
                        remaining -= n;
                    }
                    sha.TransformFinalBlock(new byte[0], 0, 0);
                    actual = sha.Hash;
                }
                if (actual == null || actual.Length != 32)
                {
                    error = "程序校验失败";
                    return false;
                }
                int diff = 0;
                for (int i = 0; i < 32; i++) diff |= actual[i] ^ stored[i];
                if (diff != 0)
                {
                    error = "程序文件已被改动，校验不通过";
                    return false;
                }
                return true;
            }
            catch (Exception ex)
            {
                error = "程序自校验失败：" + ex.Message;
                return false;
            }
            finally
            {
                if (fs != null) { try { fs.Dispose(); } catch { } }
            }
        }

        static string FindHash(Assembly asm, string expectedSuffix, out string error)
        {
            error = "";
            Stream res = null;
            foreach (string n in asm.GetManifestResourceNames())
            {
                if (string.Equals(n, expectedSuffix, StringComparison.OrdinalIgnoreCase) ||
                    n.EndsWith(expectedSuffix, StringComparison.OrdinalIgnoreCase))
                {
                    res = asm.GetManifestResourceStream(n);
                    break;
                }
            }
            if (res == null)
            {
                error = "缺少内置文件：" + expectedSuffix;
                return "";
            }
            try
            {
                using (res)
                using (SHA256 sha = SHA256.Create())
                {
                    byte[] hash = sha.ComputeHash(res);
                    System.Text.StringBuilder sb = new System.Text.StringBuilder();
                    for (int i = 0; i < hash.Length; i++) sb.Append(hash[i].ToString("X2"));
                    return sb.ToString();
                }
            }
            catch
            {
                error = "内置文件读取失败：" + expectedSuffix;
                return "";
            }
        }

        public static bool Verify(out string error)
        {
            error = "";
            try
            {
                string selfErr;
                if (!VerifySelfFile(out selfErr))
                {
                    error = selfErr;
                    return false;
                }
                Assembly asm = Assembly.GetExecutingAssembly();
                string err1;
                string h1 = FindHash(asm, "runtime_payload.zip", out err1);
                if (!string.IsNullOrEmpty(err1)) { error = err1; return false; }
                if (!string.Equals(h1, PayloadSha256, StringComparison.OrdinalIgnoreCase))
                {
                    error = "内置运行环境校验不通过（文件被改动）";
                    return false;
                }
                string err2;
                string h2 = FindHash(asm, "config_catalog.tsv", out err2);
                if (!string.IsNullOrEmpty(err2)) { error = err2; return false; }
                if (!string.Equals(h2, CatalogSha256, StringComparison.OrdinalIgnoreCase))
                {
                    error = "内置配置表校验不通过（文件被改动）";
                    return false;
                }
                string err3;
                string h3 = FindHash(asm, "carplay_payload.tar.gz", out err3);
                if (!string.IsNullOrEmpty(err3)) { error = err3; return false; }
                if (!string.Equals(h3, CarPlaySha256, StringComparison.OrdinalIgnoreCase))
                {
                    error = "内置 CarPlay 安装包校验不通过（文件被改动）";
                    return false;
                }
                return true;
            }
            catch (Exception ex)
            {
                error = ex.Message;
                return false;
            }
        }
    }
}