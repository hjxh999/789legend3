using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Threading;
using System.Threading.Tasks;

namespace Client.Envir
{
    /// <summary>
    /// C166：局域网优先连接。
    ///
    /// 背景：本机和服务器在同一局域网（同一 NAT 内）时，客户端仍然按 Legend.ini 里的 DDNS 域名去连，
    /// 数据包就要 本机 → 路由器 → 公网 → 再被路由器做 NAT 回环（hairpin）绕回内网服务器。
    /// 这条回环链上的会话表一被家用路由器回收，它会给两端各回一个 RST，表现就是「客户端和服务端同一秒掉线」。
    ///
    /// 做法：能确定服务器内网地址就直连内网，彻底绕开公网回环；远端玩家探测不到内网地址，行为不变。
    /// </summary>
    public static class LanDetect
    {
        private static string _candidate;   // 本次会话使用的内网地址
        private static bool _disabled;      // 本次会话已放弃内网（连续连不上）
        private static int _failed;
        private static bool _probing;
        private static DateTime _lastProbe = DateTime.MinValue;

        /// <summary>返回本次应该连接的地址。</summary>
        public static string Resolve(string configured, int port)
        {
            if (_disabled) return configured;
            if (!string.IsNullOrEmpty(_candidate)) return _candidate;

            // ini 里显式配了内网地址，直接用
            if (!string.IsNullOrEmpty(Config.LANAddress))
            {
                _candidate = Config.LANAddress.Trim();
                return _candidate;
            }

            if (!Config.AutoLan) return configured;

            // 配置本来就是内网地址，说明已经在直连，不用探测
            if (IPAddress.TryParse(configured, out IPAddress parsed) && IsPrivate(parsed))
                return configured;

            // 后台扫一次本机所在网段（限定同一 /24，32 并发、每个 350ms），只做一次，30 秒内不重复
            if (!_probing && DateTime.Now - _lastProbe > TimeSpan.FromSeconds(30))
            {
                _lastProbe = DateTime.Now;
                ProbeAsync(port);
            }

            return configured;
        }

        /// <summary>连接失败时上报。连续两次连不上内网地址就本会话回退到配置里的地址。</summary>
        public static void NotifyConnectFailed()
        {
            if (string.IsNullOrEmpty(_candidate)) return;

            if (++_failed < 2) return;

            CEnvir.SaveError($"[C166] 内网地址 {_candidate} 连续连接失败，本次会话回退到 {Config.IPAddress}");
            _candidate = null;
            _disabled = true;
            _failed = 0;
        }

        private static void ProbeAsync(int port)
        {
            _probing = true;

            Task.Run(() =>
            {
                try
                {
                    List<string> hosts = HostCandidates();

                    for (int i = 0; i < hosts.Count; i += 32)
                    {
                        string found = null;
                        List<string> batch = hosts.Skip(i).Take(32).ToList();

                        Parallel.ForEach(batch, new ParallelOptions { MaxDegreeOfParallelism = 32 }, ip =>
                        {
                            if (found != null) return;
                            if (TryPort(ip, port, 350)) found = ip;
                        });

                        if (found == null) continue;

                        _candidate = found;
                        Config.LANAddress = found;
                        CEnvir.SaveError($"[C166] 局域网探测到游戏服 {found}:{port}，本次走内网直连。");
                        return;
                    }
                }
                catch (Exception ex)
                {
                    CEnvir.SaveError($"[C166] 局域网探测异常：{ex.Message}");
                }
                finally
                {
                    _probing = false;
                }
            });
        }

        /// <summary>本机所有 IPv4 网卡所在 /24 内的其它地址。</summary>
        private static List<string> HostCandidates()
        {
            List<string> list = new List<string>();

            try
            {
                foreach (NetworkInterface ni in NetworkInterface.GetAllNetworkInterfaces())
                {
                    if (ni.OperationalStatus != OperationalStatus.Up) continue;
                    if (ni.NetworkInterfaceType == NetworkInterfaceType.Loopback) continue;

                    foreach (UnicastIPAddressInformation ip in ni.GetIPProperties().UnicastAddresses)
                    {
                        if (ip.Address.AddressFamily != AddressFamily.InterNetwork) continue;

                        byte[] b = ip.Address.GetAddressBytes();
                        if (b[3] == 0) continue;

                        string prefix = $"{b[0]}.{b[1]}.{b[2]}.";

                        for (int i = 1; i <= 254; i++)
                        {
                            if (i == b[3]) continue;
                            list.Add(prefix + i);
                        }
                    }
                }
            }
            catch { }

            return list.Distinct().ToList();
        }

        private static bool TryPort(string host, int port, int timeoutMs)
        {
            TcpClient client = null;

            try
            {
                client = new TcpClient(AddressFamily.InterNetwork);

                IAsyncResult ar = client.BeginConnect(host, port, null, null);

                // 连上了立刻返回，只有连不上/超时才等满 timeout
                if (!ar.AsyncWaitHandle.WaitOne(timeoutMs)) return false;

                client.EndConnect(ar);
                return client.Connected;
            }
            catch
            {
                return false;
            }
            finally
            {
                try { client?.Close(); } catch { }
            }
        }

        private static bool IsPrivate(IPAddress ip)
        {
            byte[] b = ip.GetAddressBytes();

            if (b[0] == 10) return true;
            if (b[0] == 172 && b[1] >= 16 && b[1] <= 31) return true;
            if (b[0] == 192 && b[1] == 168) return true;
            if (b[0] == 127) return true;

            return false;
        }
    }
}
