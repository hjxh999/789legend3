using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;

namespace Client
{
    /// <summary>
    /// 自举前的运行库释放。
    /// Launcher.exe 内嵌了跑起来所必需的原生/托管依赖（Library.dll、SlimDX 等），
    /// 因此目标目录里**只有一个 Launcher.exe** 也能启动。
    ///
    /// 这个类刻意不引用 Library 命名空间的任何类型：
    /// CLR 在 JIT Program.Main 时会解析方法体里出现的所有类型（含局部变量类型），
    /// 只要 Main 里出现 Library 的类型，JIT 就会去加载 Library.dll，
    /// 文件不在就直接 FileNotFoundException，连第一行都跑不到。
    /// 所以依赖释放必须发生在"Main 只调用本类"的阶段。
    /// </summary>
    internal static class Bootstrap
    {
        private const string LogName = "bootstrap.txt";
        private const string ResPrefix = "Client.Runtime.";
        private const string LibName = "Library.dll";
        private const string ManifestName = "clientupdate.txt";

        /// <summary>本地文件名 → 内嵌资源名（资源名统一加前缀，避免与 .resources 冲突）</summary>
        private static readonly string[][] Runtime =
        {
            new[] { "Library.dll",                      ResPrefix + "Library.dll" },
            new[] { "SlimDX.dll",                       ResPrefix + "SlimDX.dll" },
            new[] { "Microsoft.DirectX.dll",            ResPrefix + "Microsoft.DirectX.dll" },
            new[] { "Microsoft.DirectX.Direct3D.dll",   ResPrefix + "Microsoft.DirectX.Direct3D.dll" },
            new[] { "Microsoft.DirectX.Direct3DX.dll",  ResPrefix + "Microsoft.DirectX.Direct3DX.dll" },
            new[] { "ManagedSquish.dll",                ResPrefix + "ManagedSquish.dll" },
            new[] { "NativeSquish_x86.dll",             ResPrefix + "NativeSquish_x86.dll" },
        };

        /// <summary>
        /// 3.0.0.253-C216：本程序内嵌的 Library.dll 与磁盘上的不一致（典型是 Launcher 更新了、
        /// Library 没跟上），已经把新版摆成 Library.dll.new 并写进 clientupdate.txt。
        /// Program.Main 看到这个标记就立刻转交 Updater：由它在拉起 Launcher 前完成替换。
        /// </summary>
        public static bool NeedsRestart;

        /// <summary>
        /// 3.0.0.258-C233：桌面没有「789传奇3」快捷方式时自动建一个。
        /// 只在启动器这一层做，且已存在就绝不覆盖；COM 创建失败只记日志，不拦截启动。
        /// </summary>
        public static void EnsureDesktopShortcut()
        {
            try
            {
                string exe = Assembly.GetExecutingAssembly().Location;
                if (string.IsNullOrEmpty(exe) || !File.Exists(exe)) return;

                string dir = Path.GetDirectoryName(exe);
                if (string.IsNullOrEmpty(dir)) return;

                string desktop = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
                if (string.IsNullOrEmpty(desktop) || !Directory.Exists(desktop)) return;

                string link = Path.Combine(desktop, "789传奇3.lnk");
                if (File.Exists(link)) return;

                Type shellType = Type.GetTypeFromProgID("WScript.Shell");
                if (shellType == null) return;

                object shell = Activator.CreateInstance(shellType);
                object shortcut = shellType.InvokeMember("CreateShortcut", BindingFlags.InvokeMethod, null, shell,
                    new object[] { link });

                Type shortcutType = shortcut.GetType();
                shortcutType.InvokeMember("TargetPath", BindingFlags.SetProperty, null, shortcut, new object[] { exe });
                shortcutType.InvokeMember("WorkingDirectory", BindingFlags.SetProperty, null, shortcut, new object[] { dir });
                shortcutType.InvokeMember("IconLocation", BindingFlags.SetProperty, null, shortcut, new object[] { exe + ",0" });
                shortcutType.InvokeMember("Description", BindingFlags.SetProperty, null, shortcut, new object[] { "789传奇3" });
                shortcutType.InvokeMember("Save", BindingFlags.InvokeMethod, null, shortcut, null);

                TryLog("已创建桌面快捷方式：" + link);
            }
            catch (Exception ex)
            {
                TryLog("创建桌面快捷方式失败：" + ex.Message);
            }
        }

        /// <summary>
        /// 把目录里缺失的运行库从自身资源释放出来。已存在的文件一律不动——
        /// 除了 Library.dll：它必须和本程序同版本，否则新版 Launcher 加载旧库，
        /// 一启动就 TypeLoadException 闪退，而且崩在联网之前，服务端也救不回来（C215 事故）。
        /// </summary>
        public static void Prepare()
        {
            string dir;
            try { dir = AppDomain.CurrentDomain.BaseDirectory; }
            catch { return; }

            Assembly asm = Assembly.GetExecutingAssembly();

            foreach (string[] pair in Runtime)
            {
                string name = pair[0];
                string target = Path.Combine(dir, name);

                try
                {
                    if (File.Exists(target))
                    {
                        if (string.Equals(name, LibName, StringComparison.OrdinalIgnoreCase))
                            StageLibrary(asm, dir, target);

                        continue;
                    }

                    using (Stream s = asm.GetManifestResourceStream(pair[1]))
                    {
                        if (s == null)
                        {
                            TryLog("缺少内置资源：" + pair[1]);
                            continue;
                        }

                        byte[] buf = ReadAll(s);

                        // 先写临时名再改名，避免半截文件被后续启动当成"已存在"
                        string tmp = target + ".part";
                        File.WriteAllBytes(tmp, buf);
                        if (File.Exists(target)) File.Delete(target);
                        File.Move(tmp, target);

                        TryLog("已释放 " + name + "（" + buf.Length + " 字节）");
                    }
                }
                catch (Exception ex)
                {
                    TryLog("释放 " + name + " 失败：" + ex.Message);
                }
            }
        }

        /// <summary>
        /// Library.dll 版本自检：与内嵌副本比对 MD5。
        /// 一致 → 顺手清掉残留的 .new 与清单行；不一致 → 摆好 Library.dll.new（带 .md5 旁证）并登记清单。
        /// 这里不直接覆盖磁盘文件：Library.dll 可能已被别的客户端实例占用，交给 Updater 落地最稳。
        /// </summary>
        private static void StageLibrary(Assembly asm, string dir, string target)
        {
            try
            {
                using (Stream s = asm.GetManifestResourceStream(ResPrefix + LibName))
                {
                    if (s == null)
                    {
                        TryLog("缺少内置资源：" + ResPrefix + LibName);
                        return;
                    }

                    byte[] buf = ReadAll(s);
                    string want = Md5Of(buf);

                    if (string.Equals(Md5OfFile(target), want, StringComparison.OrdinalIgnoreCase))
                    {
                        RemoveFromManifest(dir, LibName);
                        TryDelete(Path.Combine(dir, LibName + ".new"));
                        TryDelete(Path.Combine(dir, LibName + ".new.md5"));
                        return;
                    }

                    // 3.0.0.179-C292：只升不降。
                    // 旧入口程序（历史上叫 Launcher.exe 的那份老客户端）内嵌的是旧 Library，
                    // 以前只要"和磁盘不一致"就无条件把它摆成 Library.dll.new 覆盖回去，
                    // 于是服务端下发的新库和入口自带的旧库互相打回，玩家那边就表现为
                    // "每次发版都在反复更新同一个文件"。这里比程序集版本：内嵌版本不高于
                    // 磁盘版本时一律保留磁盘版本，只清掉过期补丁。
                    Version embedVer = TryGetEmbeddedVersion(buf, dir);
                    Version diskVer = TryGetFileVersion(target);

                    if (embedVer != null && diskVer != null && embedVer <= diskVer)
                    {
                        RemoveFromManifest(dir, LibName);
                        TryDelete(Path.Combine(dir, LibName + ".new"));
                        TryDelete(Path.Combine(dir, LibName + ".new.md5"));
                        TryLog("Library.dll 磁盘版本 " + diskVer + " 不低于内置版本 " + embedVer + "，保留磁盘版本（不做降级）");
                        return;
                    }

                    string pending = Path.Combine(dir, LibName + ".new");

                    if (!(File.Exists(pending) && string.Equals(Md5OfFile(pending), want, StringComparison.OrdinalIgnoreCase)))
                    {
                        string tmp = pending + ".part";
                        File.WriteAllBytes(tmp, buf);
                        if (File.Exists(pending)) File.Delete(pending);
                        File.Move(tmp, pending);
                    }

                    File.WriteAllText(pending + ".md5", want);
                    AppendToManifest(dir, LibName);

                    NeedsRestart = true;

                    TryLog("Library.dll 与内置版本不一致（本地 " + new FileInfo(target).Length + " 字节 / "
                        + Md5OfFile(target) + "），已摆好 Library.dll.new（" + buf.Length + " 字节 / " + want + "）交给 Updater");
                }
            }
            catch (Exception ex)
            {
                TryLog("校验 Library.dll 失败：" + ex.Message);
            }
        }

        /// <summary>3.0.0.179-C292：读磁盘文件的程序集版本；读不到返回 null（当作"未知"）。</summary>
        private static Version TryGetFileVersion(string path)
        {
            try
            {
                if (!File.Exists(path)) return null;
                return AssemblyName.GetAssemblyName(path).Version;
            }
            catch
            {
                return null;
            }
        }

        /// <summary>3.0.0.179-C292：把内嵌字节落到临时文件后读程序集版本，读完即删。</summary>
        private static Version TryGetEmbeddedVersion(byte[] buf, string dir)
        {
            string tmp = Path.Combine(dir, LibName + ".ver.tmp");
            try
            {
                File.WriteAllBytes(tmp, buf);
                return AssemblyName.GetAssemblyName(tmp).Version;
            }
            catch
            {
                return null;
            }
            finally
            {
                try { if (File.Exists(tmp)) File.Delete(tmp); } catch { }
            }
        }

        private static void AppendToManifest(string dir, string key)
        {
            try
            {
                string path = Path.Combine(dir, ManifestName);
                List<string> lines = File.Exists(path)
                    ? new List<string>(File.ReadAllLines(path))
                    : new List<string>();

                foreach (string line in lines)
                    if (string.Equals((line ?? string.Empty).Trim(), key, StringComparison.OrdinalIgnoreCase)) return;

                lines.Add(key);
                File.WriteAllLines(path, lines.ToArray());
            }
            catch (Exception ex)
            {
                TryLog("写更新清单失败：" + ex.Message);
            }
        }

        private static void RemoveFromManifest(string dir, string key)
        {
            try
            {
                string path = Path.Combine(dir, ManifestName);
                if (!File.Exists(path)) return;

                List<string> lines = new List<string>(File.ReadAllLines(path));
                bool changed = false;

                for (int i = lines.Count - 1; i >= 0; i--)
                {
                    if (!string.Equals((lines[i] ?? string.Empty).Trim(), key, StringComparison.OrdinalIgnoreCase)) continue;

                    lines.RemoveAt(i);
                    changed = true;
                }

                if (!changed) return;

                if (lines.Count == 0) File.Delete(path);
                else File.WriteAllLines(path, lines.ToArray());
            }
            catch
            {
            }
        }

        private static byte[] ReadAll(Stream s)
        {
            byte[] buf = new byte[s.Length];
            int read = 0;

            while (read < buf.Length)
            {
                int n = s.Read(buf, read, buf.Length - read);
                if (n <= 0) break;
                read += n;
            }

            return buf;
        }

        private static string Md5Of(byte[] data)
        {
            using (MD5 md5 = MD5.Create())
            {
                byte[] hash = md5.ComputeHash(data);
                StringBuilder sb = new StringBuilder(hash.Length * 2);

                for (int i = 0; i < hash.Length; i++) sb.Append(hash[i].ToString("x2"));

                return sb.ToString();
            }
        }

        private static string Md5OfFile(string path)
        {
            using (MD5 md5 = MD5.Create())
            using (FileStream fs = File.OpenRead(path))
            {
                byte[] hash = md5.ComputeHash(fs);
                StringBuilder sb = new StringBuilder(hash.Length * 2);

                for (int i = 0; i < hash.Length; i++) sb.Append(hash[i].ToString("x2"));

                return sb.ToString();
            }
        }

        private static void TryDelete(string path)
        {
            try { if (File.Exists(path)) File.Delete(path); } catch { }
        }

        /// <summary>转成 64 位无关的探针：目录里到底有没有一个能玩的最小骨架</summary>
        public static bool HasRuntime(string dir)
        {
            try
            {
                for (int i = 0; i < Runtime.Length; i++)
                {
                    // SlimDX 与 Library 是必需的，其余缺失也会在运行时报错，先按全都要判断
                    if (!File.Exists(Path.Combine(dir, Runtime[i][0]))) return false;
                }
                return true;
            }
            catch
            {
                return false;
            }
        }

        public static void TryLog(string msg)
        {
            try
            {
                File.AppendAllText(
                    Path.Combine(AppDomain.CurrentDomain.BaseDirectory, LogName),
                    DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + "  " + msg + Environment.NewLine);
            }
            catch { }
        }
    }
}
