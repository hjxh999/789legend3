using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Security.Cryptography;

namespace Client
{
    /// <summary>
    /// 启动期补丁落地：把上一轮下载到的 *.new 顶替正式文件。
    /// 必须在 Main 最前面调用——此时 Data\*.Zl 还没被 MirLibrary 打开，可以安全替换。
    /// Launcher.exe / Library.dll 自身正被系统占用，改由 Updater 在拉起本程序之前完成替换。
    /// </summary>
    public static class ClientBoot
    {
        private const string ManifestName = "clientupdate.txt";
        private const string LogName = "clientboot.txt";
        /// <summary>3.0.0.198-C141：下载时给 *.new 附带的 MD5 旁证（<key>.new.md5）。</summary>
        private const string HashSuffix = ".md5";
        private const string UpdaterResource = "Client.Updater.exe";
        private const string UpdaterName = "Updater.exe";

        /// <summary>玩家双击的入口壳，与 Updater.exe 是同一份程序（内嵌资源的第二份拷贝）</summary>
        private const string ShellName = "789传奇3.exe";

        /// <summary>
        /// 让目录里的 Updater.exe（以及入口壳）与内置版本保持一致。
        ///
        /// 这两个文件不在在线更新清单里，唯一的来源就是本程序的内嵌资源；
        /// 所以只要内容和内置版本不同，就一定是残留的旧版本，直接校正不会造成降级。
        /// 这一点很关键：旧版 Updater 不会正确地把下载到的 *.new 顶替成正式文件，
        /// 表现就是"每次启动都在更新、下完重启又提示版本不一致"——更新永远是假的。
        /// </summary>
        /// <returns>true 表示本次写过 Updater.exe，需要把控制权交给它</returns>
        public static bool EnsureUpdater()
        {
            try
            {
                string dir = AppDomain.CurrentDomain.BaseDirectory;

                byte[] buf = ReadEmbedded(UpdaterResource);
                if (buf == null || buf.Length == 0)
                {
                    TryLog("未找到内置更新器资源：" + UpdaterResource);
                    return false;
                }

                string hash = Md5Of(buf);

                bool updaterChanged = SyncOne(dir, UpdaterName, buf, hash);

                // 入口壳同步校正；它改不改都不影响本次启动流程，所以返回值不看它
                SyncOne(dir, ShellName, buf, hash);

                return updaterChanged;
            }
            catch (Exception ex)
            {
                TryLog("释放 " + UpdaterName + " 失败：" + ex.Message);
                return false;
            }
        }

        /// <summary>让 name 与给定内容一致。返回 true 表示确实写了文件。</summary>
        private static bool SyncOne(string dir, string name, byte[] buf, string hash)
        {
            string path = Path.Combine(dir, name);
            string tmp = path + ".part";

            try
            {
                if (File.Exists(path))
                {
                    if (string.Equals(Md5OfFile(path), hash, StringComparison.OrdinalIgnoreCase)) return false;

                    TryLog(name + " 与内置版本不一致（本地 " + new FileInfo(path).Length + " 字节），重新释放");
                }

                File.WriteAllBytes(tmp, buf);

                if (File.Exists(path))
                {
                    try
                    {
                        File.Replace(tmp, path, null);
                    }
                    catch
                    {
                        File.Delete(path);
                        File.Move(tmp, path);
                    }
                }
                else
                {
                    File.Move(tmp, path);
                }

                TryLog("已释放 " + name + "（" + buf.Length + " 字节）");
                return true;
            }
            catch (Exception ex)
            {
                TryLog("释放 " + name + " 失败：" + ex.Message);
                try { if (File.Exists(tmp)) File.Delete(tmp); } catch { }
                return false;
            }
        }

        private static byte[] ReadEmbedded(string resource)
        {
            using (Stream s = Assembly.GetExecutingAssembly().GetManifestResourceStream(resource))
            {
                if (s == null) return null;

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
        }

        private static string Md5Of(byte[] data)
        {
            using (MD5 md5 = MD5.Create())
            {
                byte[] h = md5.ComputeHash(data);
                System.Text.StringBuilder sb = new System.Text.StringBuilder(h.Length * 2);
                for (int i = 0; i < h.Length; i++) sb.Append(h[i].ToString("x2"));
                return sb.ToString();
            }
        }

        private static string Md5OfFile(string path)
        {
            using (FileStream fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite, 8192))
            using (MD5 md5 = MD5.Create())
            {
                byte[] h = md5.ComputeHash(fs);
                System.Text.StringBuilder sb = new System.Text.StringBuilder(h.Length * 2);
                for (int i = 0; i < h.Length; i++) sb.Append(h[i].ToString("x2"));
                return sb.ToString();
            }
        }

        /// <summary>
        /// 本程序或 Library.dll 是否有待替换的新版本。
        /// 这两种文件本进程正在使用，只能交给 Updater 在拉起前处理。
        /// </summary>
        public static bool NeedsSelfReplace()
        {
            try
            {
                string dir = AppDomain.CurrentDomain.BaseDirectory;
                return File.Exists(Path.Combine(dir, "Launcher.exe.new"))
                    || File.Exists(Path.Combine(dir, "Library.dll.new"));
            }
            catch
            {
                return false;
            }
        }

        /// <summary>
        /// 把控制权交给 Updater.exe 并让本进程退出。
        /// Updater 会等本进程退出、落地补丁，然后重新拉起 Launcher。
        /// </summary>
        public static void StartUpdaterAndExit()
        {
            try
            {
                string dir = AppDomain.CurrentDomain.BaseDirectory;
                string updater = Path.Combine(dir, UpdaterName);

                if (!File.Exists(updater))
                {
                    TryLog("Updater.exe 不存在，无法转交，继续以当前版本运行");
                    return;
                }

                ProcessStartInfo psi = new ProcessStartInfo(updater)
                {
                    WorkingDirectory = dir,
                    UseShellExecute = false,
                    // 3.0.0.46-C02：必须等本进程退出再落地，否则 Updater 去替换正在运行的
                    // Launcher.exe 会失败，.new 残留 -> 每次启动都转交 -> 无限循环更新
                    Arguments = "-WaitPid:" + Process.GetCurrentProcess().Id,
                };

                Process.Start(psi);
                TryLog("已把控制权交给 " + UpdaterName);
            }
            catch (Exception ex)
            {
                TryLog("启动 " + UpdaterName + " 失败：" + ex.Message);
            }
        }

        /// <summary>
        /// 更新下载完成后的自动重启：拉起 Updater 并让本进程退出。
        /// Updater 用 -WaitPid 精确等我们退出 → 落地所有 *.new → 重新拉起 Launcher.exe。
        /// 返回 false 表示 Updater 不在或拉起失败，调用方应退回"请手动重开"的提示。
        /// </summary>
        public static bool RestartToApplyUpdate()
        {
            try
            {
                string dir = AppDomain.CurrentDomain.BaseDirectory;

                // 确保目录里的 Updater.exe 是内置的最新版本（旧版不会正确处理 WaitPid）
                EnsureUpdater();

                string updater = Path.Combine(dir, UpdaterName);
                if (!File.Exists(updater))
                {
                    TryLog("自动重启失败：Updater.exe 不存在");
                    return false;
                }

                int pid = Process.GetCurrentProcess().Id;

                ProcessStartInfo psi = new ProcessStartInfo(updater)
                {
                    WorkingDirectory = dir,
                    UseShellExecute = false,
                    Arguments = "-WaitPid:" + pid,
                };

                Process.Start(psi);
                TryLog("更新完成，已拉起 " + UpdaterName + " 自动重启（waitPid=" + pid + "）");
                return true;
            }
            catch (Exception ex)
            {
                TryLog("自动重启失败：" + ex.Message);
                return false;
            }
        }

        public static void ApplyPendingUpdates()
        {
            try
            {
                DoApply();
            }
            catch (Exception ex)
            {
                TryLog("应用更新失败：" + ex.Message);
            }
        }
        private static void DoApply()
        {
            string baseDir = AppDomain.CurrentDomain.BaseDirectory;
            string manifest = Path.Combine(baseDir, ManifestName);
            if (!File.Exists(manifest)) return;

            string[] lines = File.ReadAllLines(manifest);
            int failed = 0;

            // 3.0.0.118-C34：清单里同一个 key 只处理一次（旧版本纯追加，曾把同一条叠到 6 行）。
            HashSet<string> seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            for (int i = 0; i < lines.Length; i++)
            {
                string key = (lines[i] ?? "").Trim();
                if (key.Length == 0) continue;
                if (!seen.Add(key)) continue;

                // 3.0.0.118-C35：Launcher.exe / Library.dll / Updater.exe 这三样由 Updater 在拉起本程序之前落地，
                // 本进程正在使用它们，替换必然失败。以前每轮都记一次失败，清单永远清不掉，
                // 变成“每次启动都在更新”的观感。这里直接跳过，不计失败。
                // 3.0.0.198-C141：Updater.exe 已从服务端清单摘除（只由内嵌资源自管），
                // 历史残留的 Updater.exe.new 是永远没人落地的孤儿，顺手清掉。
                if (IsUpdaterHandled(key))
                {
                    string nk = NormalizeKey(key);
                    if (string.Equals(nk, UpdaterName, StringComparison.OrdinalIgnoreCase))
                    {
                        TryDelete(Path.Combine(baseDir, nk + ".new"));
                        TryDelete(Path.Combine(baseDir, nk + ".new" + HashSuffix));
                    }
                    continue;
                }

                if (!ApplyOne(baseDir, key)) failed++;
            }

            if (failed == 0)
            {
                try { File.Delete(manifest); } catch { }
                TryLog("全部补丁已落地，清单已清除");
            }
            else
            {
                TryLog("有 " + failed + " 个文件暂未能替换（可能仍被占用），清单保留待下次重试");
            }
        }

        /// <summary>3.0.0.118-C35：这些文件只能由 Updater 在拉起前替换，本进程不参与。</summary>
        private static bool IsUpdaterHandled(string key)
        {
            string k = NormalizeKey(key);

            return string.Equals(k, "Launcher.exe", StringComparison.OrdinalIgnoreCase)
                || string.Equals(k, "Library.dll", StringComparison.OrdinalIgnoreCase)
                || string.Equals(k, "Updater.exe", StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>把 "./Data/xx.Zl" 归一成 "Data/xx.Zl"（统一用正斜杠，去掉前导 ./）。</summary>
        private static string NormalizeKey(string key)
        {
            string k = (key ?? "").Trim().Replace('\\', '/');
            while (k.StartsWith("./")) k = k.Substring(2);
            return k;
        }

        private static void TryDelete(string path)
        {
            try { if (File.Exists(path)) File.Delete(path); } catch { }
        }

        /// <summary>
        /// 把 key.new 换成正式文件。返回 true 表示"已处理完毕"（含本来就没有 .new 的情况）。
        ///
        /// 3.0.0.198-C141 三处收紧：
        ///   ①落盘前先校验 <key>.new.md5 旁证，不一致就当"没有这个 .new"并删掉它，
        ///     避免同尺寸的坏文件被当成"已下载"短路（旧版无校验，坏了会静默覆盖成坏文件）；
        ///   ②替换成功后立刻删除 <dst>.old，不再让 .old 一路堆到几百 MB；
        ///   ③旁证文件随 .new 一起清掉，不留垃圾。
        /// </summary>
        private static bool ApplyOne(string baseDir, string key)
        {
            try
            {
                string src = Path.Combine(baseDir, key + ".new");
                string sig = src + HashSuffix;
                if (!File.Exists(src)) return true;

                if (File.Exists(sig))
                {
                    string expect = "";
                    try { expect = File.ReadAllText(sig).Trim(); } catch { }

                    if (expect.Length > 0)
                    {
                        string actual = Md5OfFile(src);
                        if (!string.Equals(expect, actual, StringComparison.OrdinalIgnoreCase))
                        {
                            TryLog("校验失败 " + key + "：旁证 " + expect + "，实际 " + actual + "，丢弃重下");
                            TryDelete(src);
                            TryDelete(sig);
                            return true;
                        }
                    }
                }

                string dst = Path.Combine(baseDir, key);
                string old = dst + ".old";

                if (File.Exists(dst))
                {
                    try
                    {
                        if (File.Exists(old)) File.Delete(old);
                        File.Move(dst, old);
                    }
                    catch (Exception ex)
                    {
                        TryLog("替换前改名失败 " + key + "：" + ex.Message);
                        return false;
                    }
                }

                try
                {
                    File.Copy(src, dst, true);
                }
                catch (Exception ex)
                {
                    TryLog("写入失败 " + key + "：" + ex.Message);
                    return false;
                }

                TryDelete(src);
                TryDelete(sig);
                // 3.0.0.198-C141：落地成功即回收旧件，避免 .old 越堆越多（曾有 217 MB 的 MagicEx5.Zl.old 双份）
                TryDelete(old);
                TryLog("已更新 " + key);
                return true;
            }
            catch (Exception ex)
            {
                TryLog("处理失败 " + key + "：" + ex.Message);
                return false;
            }
        }

        private static void TryLog(string msg)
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
