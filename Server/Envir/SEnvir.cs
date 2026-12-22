using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Mail;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Web;
using Library;
using Library.Network;
using Library.SystemModels;
using MirDB;
using Server.DBModels;
using Zircon.Server.Models;
using G = Library.Network.GeneralPackets;
using S = Library.Network.ServerPackets;
using C = Library.Network.ClientPackets;
using System.Security.Principal;
using System.Globalization;
using System.Reflection.PortableExecutable;
using Library.ContentSafe.SensitiveWord;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using Server.WebHook;

namespace Server.Envir
{
    public static class SEnvir
    {
        public const string SuperAdmin = "24505752@qq.com";

        // 默认转生标识与颜色（0转白名，1~9转逐级彩虹递进，末尾金色收尾）。
        // 必须与 PK 惩罚色区分：红名 Color.Red(255,0,0)、褐名 Color.Brown(165,42,42)、黄名 Color.Yellow(255,255,0)。
        // 实际线上以 Config.转生标识设置文件 指向的文本为准（datas/转生标识设置.txt），此处仅为读取失败时的兜底。
        public static TagRebirthInfo[] s_RebirthInfoList =
        [
            new ("", Color.White),
            new ("【一转】", Color.FromArgb(255, 0, 255, 255)),
            new ("【二转】", Color.FromArgb(255, 38, 230, 0)),
            new ("【三转】", Color.FromArgb(255, 30, 144, 255)),
            new ("【四转】", Color.FromArgb(255, 155, 77, 255)),
            new ("【五转】", Color.FromArgb(255, 255, 51, 204)),
            new ("【六转】", Color.FromArgb(255, 255, 170, 210)),
            new ("【七转】", Color.FromArgb(255, 255, 102, 0)),
            new ("【八转】", Color.FromArgb(255, 255, 165, 0)),
            new ("【九转】", Color.FromArgb(255, 255, 215, 0)),
        ];

        private static DateTime AutoClearUserDatasTime = DateTime.MinValue;

        public static int BigBossCriticalChance { get; set; } = 5;

        public struct TagRebirthInfo(string mark, Color color)
        {
            public string Mark = mark;
            public Color NameColor = color;
        }
        private struct TagBlockInfo()
        {
            public DateTime BlockTime = DateTime.MinValue;
            public string Season = "";
        }

        private static readonly Dictionary<string, TagBlockInfo> dictDeviceBlock = new Dictionary<string, TagBlockInfo>();
        #region Synchronization

        private static readonly SynchronizationContext Context = SynchronizationContext.Current;
        public static void Send(SendOrPostCallback method)
        {
            Context.Send(method, null);
        }
        public static void Post(SendOrPostCallback method)
        {
            Context.Post(method, null);
        }

        public static bool SupportClientUpgrade { get => ClientFileHash.Count > 0; }
        public static Dictionary<string, ClientUpgradeItem> ClientFileHash { get; private set; } = new Dictionary<string, ClientUpgradeItem>();
        // 清单 Key（客户端相对位置标签）→ 服务器上的实体文件全路径
        public static Dictionary<string, string> ClientFileSource { get; private set; } = new Dictionary<string, string>();

        // 3.0.0.51：未压缩干净全量客户端清单（“设置 → 客户端全量对比更新”专用）。
        // 与登录握手的 ClientFileHash 完全隔离：登录时依旧只下发 ClientFiles.txt 里那十几条，
        // 旧客户端行为一点不变；只有客户端显式发 C.ClientFullCheck 才下发这一份。
        public static Dictionary<string, ClientUpgradeItem> ClientFullHash { get; private set; } = new Dictionary<string, ClientUpgradeItem>();
        public static Dictionary<string, string> ClientFullSource { get; private set; } = new Dictionary<string, string>();
        public static string ClientFullTag { get; private set; } = "";
        private static DateTime _clientFullLoadedAt = DateTime.MinValue;
        #endregion


        #region Logging

        public static ConcurrentQueue<string> DisplayLogs { get; set; } = new ConcurrentQueue<string>();
        public static ConcurrentQueue<string> Logs { get; set; } = new ConcurrentQueue<string>();
        // 2.2：Log(Exception) 递归保护。异常发生在写日志链路里时，旧实现会再次进入 Log(ex) 形成无限递归刷爆日志并拖死主循环。
        // 这里用线程级忙标志拦截嵌套重入，异常链一次性扁平化展开；日志链路自身再出错时落盘兜底，不再回灌日志队列。
        [ThreadStatic] private static bool _logExceptionBusy;
        private static readonly object LogFileLock = new object();
        private static string? _lastExceptionKey;
        private static int _lastExceptionCount;

        public static void Log(string log, bool hardLog = true)
        {
            try
            {
                DateTime now = Time.Now.ToLocalTime();

                log = $"[{now.ToString("yyyy-MM-dd HH:mm:ss")}]: {log}";

                if (DisplayLogs.Count < 300)
                    DisplayLogs.Enqueue(log);

                if (hardLog && Logs.Count < 1000)
                    Logs.Enqueue(log);
            }
            catch (Exception fallbackEx)
            {
                FallbackLog("[Log-Queue] 写入日志队列失败: " + fallbackEx.Message + " | 原文: " + (log ?? ""));
            }
        }

        public static void Log(Exception ex)
        {
            if (ex == null) return;

            // 重入拦截：同一线程正在记录异常时，嵌套进来的异常直接落盘，不再走队列、不再递归展开
            if (_logExceptionBusy)
            {
                FallbackLog("[Log-RecursionGuard] 嵌套异常被拦截: " + ex.GetType().Name + ": " + ex.Message);
                return;
            }

            _logExceptionBusy = true;
            try
            {
                // 连续重复的同一异常折叠，避免假人循环报错刷爆日志
                string key = ex.GetType().Name + "|" + ex.Message;
                if (key == _lastExceptionKey)
                {
                    _lastExceptionCount++;
                    return;
                }
                if (_lastExceptionCount > 1)
                {
                    Log($"[Log] 上一异常连续重复 {_lastExceptionCount} 次，已折叠");
                }
                _lastExceptionKey = key;
                _lastExceptionCount = 1;

                var sb = new StringBuilder();
                var cur = ex;
                int depth = 0;
                while (cur != null && depth < 5)
                {
                    sb.AppendLine(cur.GetType().Name + ": " + cur.Message);
                    if (!string.IsNullOrEmpty(cur.StackTrace)) sb.AppendLine(cur.StackTrace);
                    cur = cur.InnerException;
                    depth++;
                }

                foreach (var line in sb.ToString().Split('\n'))
                {
                    var t = line.TrimEnd();
                    if (t.Length > 0) Log(t);
                }
            }
            catch (Exception inner)
            {
                FallbackLog("[Log-Error] 记录异常失败: " + inner.Message);
                FallbackLog("[Log-Error] 原始异常: " + ex.GetType().Name + ": " + ex.Message);
            }
            finally
            {
                _logExceptionBusy = false;
            }
        }

        /// <summary>日志链路自身出错时的落盘兜底（datas 同级 Errors 目录），绝不回灌内存队列。</summary>
        private static void FallbackLog(string text)
        {
            try
            {
                const string LogPath = @".\Errors\";
                lock (LogFileLock)
                {
                    if (!Directory.Exists(LogPath)) Directory.CreateDirectory(LogPath);
                    File.AppendAllText(Path.Combine(LogPath, $"{Now.Year}-{Now.Month}-{Now.Day}.txt"),
                        $"[{Time.Now.ToLocalTime():yyyy-MM-dd HH:mm:ss}] {text}{Environment.NewLine}");
                }
            }
            catch { }
        }

        public static int GetWeaponLimitLevel(Rarity r)
        {
            return Config.武器最高精炼等级 - (Rarity.Elite - r) * Config.武器品质每低一档降低精炼上限;
        }

        /// <summary>20261214 #3：超级开光武器固定 80 级上限，不再受品质/原服务器上限控制。</summary>
        public static int GetWeaponLimitLevel(Server.DBModels.UserItem weapon)
        {
            if (weapon == null || weapon.Info == null) return 0;
            return weapon.SuperAwakened ? 80 : GetWeaponLimitLevel(weapon.Info.Rarity);
        }
        
        public static ConcurrentQueue<string> DisplayChatLogs = new ConcurrentQueue<string>();
        public static ConcurrentQueue<string> ChatLogs = new ConcurrentQueue<string>();
        public static WordsLibrary? SensitiveWords = null;
        public static void LogChat(string log)
        {
            log = string.Format("[{0:F}]: {1}", Time.Now.ToLocalTime(), log);

            if (DisplayChatLogs.Count < 500)
                DisplayChatLogs.Enqueue(log);

            if (ChatLogs.Count < 1000)
                ChatLogs.Enqueue(log);
        }
        #endregion

        #region Network

        public static Dictionary<string, DateTime> IPBlocks { get; } = new Dictionary<string, DateTime>();
        public static Dictionary<string, int> IPCount = new Dictionary<string, int>();

        public static List<SConnection> Connections = new List<SConnection>();
        public static ConcurrentQueue<SConnection> NewConnections;

        private static TcpListener _listener, _userCountListener;

        private static void StartNetwork(bool log = true)
        {
            try
            {
                NewConnections = new ConcurrentQueue<SConnection>();

                _listener = new TcpListener(IPAddress.Parse(Config.IPAddress), Config.Port);

                // 3.0.0.129-修复：listen backlog 从默认 32 提到 128，避免重连风暴时内核直接丢 SYN。
                _listener.Start(128);

                // 3.0.0.129-修复：接收入口改成独立的持续 accept 循环。
                // 旧实现只挂一个 BeginAccept，回调里若发生任何阻塞（例如对端发来不带换行的字节、
                // ReadLine 一直等下去），整个服务器就再也 accept 不到新连接——表现为
                // 「服务端还活着、假人还在跑、玩家却怎么都连不上」。现在 accept 与单连接处理彻底解耦。
                Task.Run(AcceptLoop);

                _userCountListener = new TcpListener(IPAddress.Parse(Config.IPAddress), Config.UserCountPort);
                _userCountListener.Start();
                _userCountListener.BeginAcceptTcpClient(CountConnection, null);

                NetworkStarted = true;
                if (log) Log("网络已启动.");
            }
            catch (Exception ex)
            {
                Started = false;
                Log(ex);
            }
        }
        private static void StopNetwork(bool log = true)
        {
            TcpListener expiredListener = _listener;
            TcpListener expiredUserListener = _userCountListener;

            _listener = null;
            _userCountListener = null;

            Started = false;

            expiredListener?.Stop();
            expiredUserListener?.Stop();

            NewConnections = null;

            try
            {
                Packet p = new G.Disconnect { Reason = DisconnectReason.ServerClosing };
                for (int i = Connections.Count - 1; i >= 0; i--)
                    Connections[i].SendDisconnect(p);

                Thread.Sleep(2000);
            }
            catch (Exception ex)
            {
                Log(ex);
            }

            if (log) Log("网络已停止.");
        }

        // 3.0.0.129：持续 accept。单条连接的处理丢给线程池，accept 循环本身永不阻塞。
        private static async Task AcceptLoop()
        {
            while (true)
            {
                TcpListener? listener = _listener;
                if (listener == null || !listener.Server.IsBound) return;

                TcpClient client;
                try
                {
                    client = await listener.AcceptTcpClientAsync().ConfigureAwait(false);
                }
                catch (ObjectDisposedException)
                {
                    return;
                }
                catch (Exception ex)
                {
                    if (!Started) return;
                    Log(ex);
                    await Task.Delay(100).ConfigureAwait(false);
                    continue;
                }

                _ = Task.Run(() => HandleAccepted(client));
            }
        }

        // 3.0.0.129：单连接初始化。这里不再对网络流做任何没有超时的阻塞读。
        // 旧实现在 DataAvailable 时用 StreamReader.ReadLine 解析 PROXY 头：对端只要发来一段
        // 不带换行的字节（端口扫描器、TLS 探测、半包），ReadLine 就永远等下去，finally 里的
        // ContinueListen 也不会执行 —— 之后服务器仍照常跑假人和 AI，但再也 accept 不到任何人。
        // 现在只有配置 UseProxy=true 才读 PROXY 头，且限时 1.5 秒、限长 256 字节。
        private static void HandleAccepted(TcpClient client)
        {
            try
            {
                client.NoDelay = true;

                string ipAddress = client.Client.RemoteEndPoint?.ToString()?.Split(':')[0] ?? "0.0.0.0";

                if (Config.UseProxy)
                {
                    string? proxyIP = ReadProxyHeader(client);
                    if (!string.IsNullOrEmpty(proxyIP)) ipAddress = proxyIP;
                }

                DateTime banDate;
                if (IPBlocks.TryGetValue(ipAddress, out banDate) && banDate >= Now)
                {
                    Log($"IP黑名单尝试连接：IP={ipAddress} 到期={banDate.ToLocalTime()}");
                    try { client.Close(); } catch { }
                    return;
                }

                // 只做保护性上限，绝不反过来阻塞 accept（旧实现这里是 while 自旋等待，主循环一慢就死锁）。
                if (NewConnections == null || NewConnections.Count > 500)
                {
                    Log($"[连接] 待接入队列积压 {NewConnections?.Count ?? 0} 条，本次连接直接拒绝：IP={ipAddress}");
                    try { client.Close(); } catch { }
                    return;
                }

                SConnection connection = new SConnection(client, ipAddress);

                if (connection.Connected)
                    NewConnections.Enqueue(connection);
                else
                    try { client.Close(); } catch { }
            }
            catch (Exception ex)
            {
                Log(ex);
                try { client.Close(); } catch { }
            }
        }

        private static string? ReadProxyHeader(TcpClient client)
        {
            try
            {
                NetworkStream stream = client.GetStream();
                stream.ReadTimeout = 1500;

                List<byte> header = new List<byte>(64);
                DateTime deadline = DateTime.UtcNow.AddMilliseconds(1500);

                while (header.Count < 256 && DateTime.UtcNow < deadline)
                {
                    int b = stream.ReadByte();
                    if (b < 0 || b == '\n') break;
                    if (b != '\r') header.Add((byte)b);
                }

                string line = Encoding.ASCII.GetString(header.ToArray());

                if (!line.StartsWith("PROXY", StringComparison.Ordinal)) return null;

                string[] parts = line.Split(new char[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
                if (parts.Length >= 6 && parts[0] == "PROXY" && !string.IsNullOrEmpty(parts[2])) return parts[2];
            }
            catch
            {
                // 超时/半包都当「没有 PROXY 头」处理，绝不阻塞后续流程
            }

            return null;
        }

        private static void CountConnection(IAsyncResult result)
        {
            try
            {
                if (_userCountListener == null || !_userCountListener.Server.IsBound) return;

                TcpClient client = _userCountListener.EndAcceptTcpClient(result);

                byte[] data = Encoding.ASCII.GetBytes(string.Format("c;/Zircon/{0}/;", Connections.Count));

                client.Client.BeginSend(data, 0, data.Length, SocketFlags.None, CountConnectionEnd, client);
            }
            catch {}
            finally
            {
                if (_userCountListener != null && _userCountListener.Server.IsBound)
                    _userCountListener.BeginAcceptTcpClient(CountConnection, null);
            }
        }
        private static void CountConnectionEnd(IAsyncResult result)
        {
            try
            {
                TcpClient client = result.AsyncState as TcpClient;

                if (client == null) return;

                client.Client.EndSend(result);

                client.Client.Dispose();
            }
            catch {}
        }

        #endregion

        #region WebServer
        private static HttpListener WebListener { get; set; }
        private const string ActivationCommand = "Activation", ResetCommand = "Reset", DeleteCommand = "Delete";
        private const string ActivationKey = "ActivationKey", ResetKey = "ResetKey", DeleteKey = "DeleteKey";

        private const string Completed = "Completed";
        private const string Currency = "GBP";

        private static Dictionary<decimal, int> GoldTable = new Dictionary<decimal, int>
        {
            {5M, 500},
            {10M, 1030},
            {15M, 1590},
            {20M, 2180},
            {30M, 3360},
            {50M, 5750},
            {100M, 12000},
        };

        public const string VerifiedPath = @".\Database\Store\Verified\",
            InvalidPath = @".\Database\Store\Invalid\",
            CompletePath = @".\Database\Store\Complete\";

        private static HttpListener BuyListener, IPNListener;
        public static ConcurrentQueue<IPNMessage> Messages = new ConcurrentQueue<IPNMessage>();
        public static List<IPNMessage> PaymentList = new List<IPNMessage>(), HandledPayments = new List<IPNMessage>();

        public static void StartWebServer(bool log = true)
        {
            try
            {
                WebCommandQueue = new ConcurrentQueue<WebCommand>();

                WebListener = new HttpListener();
                WebListener.Prefixes.Add(Config.WebPrefix);

                WebListener.Start();
                WebListener.BeginGetContext(WebConnection, null);

                BuyListener = new HttpListener();
                BuyListener.Prefixes.Add(Config.BuyPrefix);

                IPNListener = new HttpListener();
                IPNListener.Prefixes.Add(Config.IPNPrefix);

                BuyListener.Start();
                BuyListener.BeginGetContext(BuyConnection, null);

                IPNListener.Start();
                IPNListener.BeginGetContext(IPNConnection, null);



                WebServerStarted = true;

                if (log) Log("Web 服务已启动.");
            }
            catch (Exception ex)
            {
                WebServerStarted = false;
                Log(ex);

                if (WebListener != null && WebListener.IsListening)
                    WebListener.Stop();
                WebListener = null;

                if (BuyListener != null && BuyListener.IsListening)
                    BuyListener.Stop();
                BuyListener = null;

                if (IPNListener != null && IPNListener.IsListening)
                    IPNListener.Stop();
                IPNListener = null;
            }
        }
        public static void StopWebServer(bool log = true)
        {
            HttpListener expiredWebListener = WebListener;
            WebListener?.Stop();
            WebListener = null;

            HttpListener expiredBuyListener = BuyListener;
            expiredBuyListener?.Stop();
            BuyListener = null;
            HttpListener expiredIPNListener = IPNListener;
            expiredIPNListener?.Stop();
            IPNListener = null;
            

            WebServerStarted = false;
            expiredWebListener.Stop();
            expiredBuyListener.Stop();
            expiredIPNListener.Stop();

            if (log) Log("Web 服务已停止.");            
        }

        private static void WebConnection(IAsyncResult result)
        {
            try
            {
                HttpListenerContext context = WebListener?.EndGetContext(result);

                string command = context?.Request?.QueryString["Type"];

                switch (command)
                {
                    case ActivationCommand:
                        Activation(context);
                        break;
                    case ResetCommand:
                        ResetPassword(context);
                        break;
                    case DeleteCommand:
                        DeleteAccount(context);
                        break;
                }
            }
            catch { }
            finally
            {
                if (WebListener != null && WebListener.IsListening)
                    WebListener.BeginGetContext(WebConnection, null);
            }
        }
        private static void Activation(HttpListenerContext context)
        {
            string key = context.Request.QueryString[ActivationKey];

            if (string.IsNullOrEmpty(key)) return;

            AccountInfo account = null;
            for (int i = 0; i < AccountInfoList.Count; i++)
            {
                AccountInfo temp = AccountInfoList[i]; //Different Threads, Caution must be taken to prevent errors
                if (string.Compare(temp.ActivationKey, key, StringComparison.Ordinal) != 0) continue;

                account = temp;
                break;
            }

            if (Config.AllowWebActivation && account != null)
            {
                WebCommandQueue.Enqueue(new WebCommand(CommandType.Activation, account));
                context.Response.Redirect(Config.ActivationSuccessLink);
            }
            else
                context.Response.Redirect(Config.ActivationFailLink);

            context.Response.Close();
        }
        private static void ResetPassword(HttpListenerContext context)
        {
            string key = context.Request.QueryString[ResetKey];

            if (string.IsNullOrEmpty(key)) return;

            AccountInfo account = null;
            for (int i = 0; i < AccountInfoList.Count; i++)
            {
                AccountInfo temp = AccountInfoList[i]; //Different Threads, Caution must be taken to prevent errors
                if (string.Compare(temp.ResetKey, key, StringComparison.Ordinal) != 0) continue;

                account = temp;
                break;
            }

            if (Config.AllowWebResetPassword && account != null && account.ResetTime.AddMinutes(25) > Now)
            {
                WebCommandQueue.Enqueue(new WebCommand(CommandType.PasswordReset, account));
                context.Response.Redirect(Config.ResetSuccessLink);
            }
            else
                context.Response.Redirect(Config.ResetFailLink);

            context.Response.Close();
        }
        private static void DeleteAccount(HttpListenerContext context)
        {
            string key = context.Request.QueryString[DeleteKey];

            AccountInfo account = null;
            for (int i = 0; i < AccountInfoList.Count; i++)
            {
                AccountInfo temp = AccountInfoList[i]; //Different Threads, Caution must be taken to prevent errors
                if (string.Compare(temp.ActivationKey, key, StringComparison.Ordinal) != 0) continue;

                account = temp;
                break;
            }

            if (Config.AllowDeleteAccount && account != null)
            {
                WebCommandQueue.Enqueue(new WebCommand(CommandType.AccountDelete, account));
                context.Response.Redirect(Config.DeleteSuccessLink);
            }
            else
                context.Response.Redirect(Config.DeleteFailLink);

            context.Response.Close();
        }

        private static void BuyConnection(IAsyncResult result)
        {
            try
            {
                //HttpListenerContext context = BuyListener?.EndGetContext(result);

                //string characterName = context?.Request?.QueryString["Character"];

                //CharacterInfo character = null;
                //for (int i = 0; i < CharacterInfoList.Count; i++)
                //{
                //    if (string.Compare(CharacterInfoList[i].CharacterName, characterName, StringComparison.OrdinalIgnoreCase) != 0) continue;

                //    character = CharacterInfoList[i];
                //    break;
                //}

                //if (character?.Account?.Key != context?.Request?.QueryString["Key"])
                //    character = null;

                //string response = character == null ? Properties.Resources.CharacterNotFound : Properties.Resources.BuyGameGold.Replace("$CHARACTERNAME$", character.CharacterName);

                //if (context != null && context.Response != null)
                //using (StreamWriter writer = new StreamWriter(context.Response.OutputStream, context.Request.ContentEncoding))
                //    writer.Write(response);
            }
            catch { }
            finally
            {
                if (BuyListener != null && BuyListener.IsListening) //IsBound ?
                    BuyListener.BeginGetContext(BuyConnection, null);
            }

        }
        private static void IPNConnection(IAsyncResult result)
        {
            const string LiveURL = @"https://ipnpb.paypal.com/cgi-bin/webscr";

            const string verified = "VERIFIED";

            try
            {
                if (IPNListener == null || !IPNListener.IsListening) return;

                HttpListenerContext context = IPNListener.EndGetContext(result);

                string rawMessage;
                using (StreamReader readStream = new StreamReader(context.Request.InputStream, Encoding.UTF8))
                    rawMessage = readStream.ReadToEnd();


                Task.Run(() =>
                {
                    string data = "cmd=_notify-validate&" + rawMessage;

                    HttpWebRequest wRequest = (HttpWebRequest)WebRequest.Create(LiveURL);

                    wRequest.Method = "POST";
                    wRequest.ContentType = "application/x-www-form-urlencoded";
                    wRequest.ContentLength = data.Length;

                    using (StreamWriter writer = new StreamWriter(wRequest.GetRequestStream(), Encoding.ASCII))
                        writer.Write(data);

                    using (StreamReader reader = new StreamReader(wRequest.GetResponse().GetResponseStream()))
                    {
                        IPNMessage message = new IPNMessage { Message = rawMessage, Verified = reader.ReadToEnd() == verified };


                        if (!Directory.Exists(VerifiedPath))
                            Directory.CreateDirectory(VerifiedPath);

                        if (!Directory.Exists(InvalidPath))
                            Directory.CreateDirectory(InvalidPath);

                        string path = (message.Verified ? VerifiedPath : InvalidPath) + Path.GetRandomFileName();

                        File.WriteAllText(path, message.Message);

                        message.FileName = path;


                        Messages.Enqueue(message);
                    }
                });

                context.Response.StatusCode = (int)HttpStatusCode.OK;
                context.Response.Close();
            }
            catch (Exception ex)
            {
                Log(ex);
            }
            finally
            {
                if (IPNListener != null && IPNListener.IsListening) //IsBound ?
                    IPNListener.BeginGetContext(IPNConnection, null);
            }
        }
        #endregion

        public static bool Started { get; set; }
        public static bool NetworkStarted { get; set; }
        public static bool WebServerStarted { get; set; }
        public static bool Saving { get; private set; }

        /// <summary>3.0.0.45：全局存档互斥锁。主线 tick 存档、SaveQueue 后台线程、后台网页“立即保存”、
        /// 关停兜底落库都走 Session.Save，而 MirDB 的临时文件名是固定的 .TMP，
        /// 并发写会互相截断，最终把 Users.db / System.db 写成半截文件。所有落库路径必须串行。</summary>
        private static readonly object SaveLock = new object();
        public static Thread EnvirThread { get; private set; }

        public static DateTime Now, StartTime, LastWarTime;

        /// <summary>GM 在线人数播报的下一次发送时间（60 秒一次）。</summary>
        private static DateTime NextGmStatusTime = DateTime.MinValue;

        public static int ProcessObjectCount, LoopCount;

        public static long DBytesSent, DBytesReceived;
        public static long TotalBytesSent, TotalBytesReceived;
        public static long DownloadSpeed, UploadSpeed;
        public static int EMailsSent;

        public static bool ServerBuffChanged;
        public static bool DataChanged;
        public static ConcurrentQueue<string> ErrorLogs = new ConcurrentQueue<string>();

        public static byte[]? DbSystemFile { get; private set; } = null;
        public static string DbSystemFileHash { get; private set; } = string.Empty;
        //客户端 System.db 缓存对应的文件最后写入时间，用于文件变更后刷新缓存
        private static DateTime DbSystemFileTime = DateTime.MinValue;

        public static DBCollection<AutoFightConfig> AutoFightConfList { get; set; }

        #region Database

        private static Session Session;

        public static DBCollection<MapInfo> MapInfoList;
        public static DBCollection<SafeZoneInfo> SafeZoneInfoList;
        public static DBCollection<ItemInfo> ItemInfoList;
        public static DBCollection<RespawnInfo> RespawnInfoList;
        public static DBCollection<MagicInfo> MagicInfoList;

        public static DBCollection<AccountInfo> AccountInfoList;
        public static DBCollection<CharacterInfo> CharacterInfoList;
        public static DBCollection<CharacterBeltLink> BeltLinkList;
        public static DBCollection<AutoPotionLink> AutoPotionLinkList;
        public static DBCollection<UserItem> UserItemList;
        public static DBCollection<RefineInfo> RefineInfoList;
        public static DBCollection<UserItemStat> UserItemStatsList;
        public static DBCollection<UserMagic> UserMagicList;
        public static DBCollection<BuffInfo> BuffInfoList;
        public static DBCollection<MonsterInfo> MonsterInfoList;    
        public static DBCollection<SetInfo> SetInfoList;
    public static DBCollection<SetInfoStat> SetInfoStatList;
    public static DBCollection<QuestInfo> QuestInfoList;
    public static DBCollection<QuestRequirement> QuestRequirementList;
    public static DBCollection<QuestReward> QuestRewardList;
    public static DBCollection<QuestTask> QuestTaskList;
    public static DBCollection<QuestTaskMonsterDetails> QuestTaskMonsterDetailsList;
        public static DBCollection<AuctionInfo> AuctionInfoList;
        public static DBCollection<MailInfo> MailInfoList;
        public static DBCollection<AuctionHistoryInfo> AuctionHistoryInfoList;
        public static DBCollection<UserDrop> UserDropList;
        public static DBCollection<StoreInfo> StoreInfoList;
        public static DBCollection<BaseStat> BaseStatList;
        public static DBCollection<MovementInfo> MovementInfoList;
        public static DBCollection<NPCInfo> NPCInfoList;
        // 后台管理（livse 后台移植）所需的 NPC 脚本与道具统计数据表
        public static DBCollection<NPCPage> NPCPageList;
        public static DBCollection<NPCCheck> NPCCheckList;
        public static DBCollection<NPCAction> NPCActionList;
        public static DBCollection<NPCButton> NPCButtonList;
        public static DBCollection<NPCGood> NPCGoodList;
        public static DBCollection<NPCType> NPCTypeList;
        public static DBCollection<MapRegion> MapRegionList;
        public static DBCollection<GuildInfo> GuildInfoList;
        public static DBCollection<GuildMemberInfo> GuildMemberInfoList;
        public static DBCollection<UserQuest> UserQuestList;
        public static DBCollection<UserQuestTask> UserQuestTaskList;
        public static DBCollection<CompanionInfo> CompanionInfoList;
        public static DBCollection<CompanionLevelInfo> CompanionLevelInfoList;
        public static DBCollection<UserCompanion> UserCompanionList;
        public static DBCollection<UserCompanionUnlock> UserCompanionUnlockList;
        public static DBCollection<CompanionSkillInfo> CompanionSkillInfoList;
        public static DBCollection<BlockInfo> BlockInfoList;
        public static DBCollection<CastleInfo> CastleInfoList;
        public static DBCollection<UserConquest> UserConquestList;
        public static DBCollection<GameGoldPayment> GameGoldPaymentList;
        public static DBCollection<GameStoreSale> GameStoreSaleList;
        public static DBCollection<GuildWarInfo> GuildWarInfoList;
        public static DBCollection<UserConquestStats> UserConquestStatsList;
        public static DBCollection<UserFortuneInfo> UserFortuneInfoList; 
        public static DBCollection<WeaponCraftStatInfo> WeaponCraftStatInfoList;
        public static DBCollection<MonsterInfoStat> MonsterStatList;
        public static DBCollection<ItemInfoStat> ItemInfoStatList;
        // 3.0.0.87：后台「掉落配置」（怪物↔物品 爆率）新增/删除需要写主集合
        public static DBCollection<DropInfo> DropInfoList;

        public static ItemInfo GoldInfo, RefinementStoneInfo, FragmentInfo, Fragment2Info, Fragment3Info, FortuneCheckerInfo, ItemPartInfo;

        public static GuildInfo StarterGuild;

        public static MapRegion? LairMapRegion { get; set; }
        public static MapRegion? MysteryShipMapRegion { get; set; }

        public static List<MonsterInfo> BossList = new List<MonsterInfo>();

        public static List<string> WelcomeList = new();

        private static ItemInfo? GoldBar = null;
        private static ItemInfo? GoldBrick = null;
        private static ItemInfo? GoldBox = null;

        public static ItemInfo? GetGoldBar()
        {
            if (GoldBar != null) return GoldBar;

            GoldBar = ItemInfoList.Binding.FirstOrDefault(x => x.ItemName == "金条");
            if (GoldBar == default(ItemInfo))
            {
                GoldBar = null;
                Log($"没有找到 [金条] 道具");
            }
            return GoldBar;
        }
        public static ItemInfo? GetGoldBrick()
        {
            if (GoldBrick != null) return GoldBrick;

            GoldBrick = ItemInfoList.Binding.FirstOrDefault(x => x.ItemName == "金砖");
            if (GoldBrick == default(ItemInfo))
            {
                GoldBrick = null;
                Log($"没有找到 [金砖] 道具");
            }
            return GoldBrick;
        }

        public static ItemInfo? GetGoldBox()
        {
            if (GoldBox != null) return GoldBox;

            GoldBox = ItemInfoList.Binding.FirstOrDefault(x => x.ItemName == "金盒");
            if (GoldBox == default(ItemInfo))
            {
                GoldBox = null;
                Log($"没有找到 [金盒] 道具");
            }
            return GoldBox;
        }
        #endregion

        #region Game Variables
        public static Random Random;

        public static ConcurrentQueue<WebCommand> WebCommandQueue;

        /// <summary>3.0.0.147：主循环所在线程的 ID，用于判断后台写操作是否已经在主线程上。</summary>
        public static int EnvirThreadId;

        public static Dictionary<MapInfo, Map> Maps = new Dictionary<MapInfo, Map>();
        
        private static long _ObjectID;
        public static uint ObjectID {get{return (uint)Interlocked.Increment(ref _ObjectID);}}

        public static LinkedList<MapObject> Objects = new LinkedList<MapObject>();
        public static List<MapObject> ActiveObjects { get; set; } = new List<MapObject>();

        public static List<PlayerObject> Players = new List<PlayerObject>();

        /// <summary>C289 师徒系统：待确认的拜师申请（徒弟名 → 师傅名）。</summary>
        public static Dictionary<string, string> MasterPendingPupil = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        /// <summary>C289 师徒系统：待确认的收徒意向（师傅名 → 徒弟名）。</summary>
        public static Dictionary<string, string> MasterPendingMaster = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        // C265：全服随从叛变。GM 命令延迟 10 秒；9 转/祈祷按钮立即执行。
        public static DateTime PetRebellionTime = DateTime.MinValue;

        private static WebHookScheduler _webHookScheduler;
        private static ThresholdMonitor _thresholdMonitor;
        public static List<ConquestWar> ConquestWars = new List<ConquestWar>();

        public static List<SpawnInfo> Spawns = new List<SpawnInfo>();

        private static float _DayTime;
        public static float DayTime
        {
            get { return _DayTime; }
            set
            {
                if (_DayTime == value) return;

                _DayTime = value;

                Broadcast(new S.DayChanged { DayTime = DayTime });
            }
        }

        public static bool MonsterSieging { get; set; } = false;

        public static LinkedList<CharacterInfo> Rankings { get; set; }
        public static HashSet<CharacterInfo> TopRankings { get; set; }

        public static long ConDelay, SaveDelay;
        #endregion

        public static void StartServer()
        {
            if (Started || EnvirThread != null) return;

            // 记录进程真实启动时刻（后台仪表盘“运行时长”依赖它；此前从未赋值，导致显示 739959 天）
            StartTime = DateTime.Now;

            // 2.2.2 E：启动后台保存队列（防抖合并、串行落库）
            SaveQueue.Instance.Start();

            // 2.2.2 L：恢复节日活动旁挂排程状态
            EventManager.Init();

            //EnvirThread = new Thread(EnvirLoop) { IsBackground = true };
            //EnvirThread.Start();

            if (Config.武器最高精炼等级 <= 0 || Config.武器最高精炼等级 >= 255)
                Config.武器最高精炼等级 = 80;

            // 表里第 0 项是占位，可达等级上限 = Count - 1
            if (Config.武器最高精炼等级 > Globals.WeaponExperienceList.Count - 1)
            {
                Log($"配置项中的“武器最高精炼等级”不应高于 Globals.WeaponExperienceList 中的列表数量，现重置为：{Globals.WeaponExperienceList.Count - 1}");
                Config.武器最高精炼等级 = Globals.WeaponExperienceList.Count - 1;
            }

            if (Config.武器品质每低一档降低精炼上限 < 0 || Config.武器品质每低一档降低精炼上限 >= 255)
            {
                Log($"配置项中的“武器品质每低一档降低精炼上限”无效，现重置为：3");
                Config.武器品质每低一档降低精炼上限 = 3;
            }

            EnvirLoop();
        }
        public static void LoadClientHash(bool forceFull = false)
        {
            // 3.0.0.55：改成“局部构建 + 引用原子替换”。后台线程重载时主循环仍在读旧字典，
            // 绝不出现 Clear 后短暂空表导致玩家被判“文件不存在”。
            var newFileHash = new Dictionary<string, ClientUpgradeItem>();
            var newFileSource = new Dictionary<string, string>();
            Config.ClientPath = Config.ClientPath.Trim();

            if (string.IsNullOrEmpty(Config.ClientPath) || !Directory.Exists(Config.ClientPath))
            {
                Log($"客户端更新路径无效，请确保该路径存在并有读取权限：{Config.ClientPath}");
                return;
            }

            Log($"生成客户端更新列表 ...");

            // 优先读取位置标签表 ClientFiles.txt（每行：服务器文件名|客户端相对位置，# 开头为注释）。
            // 只有登记过的文件才参与对比/下发：数据库目录里的账号库、备份、临时文件一律不进清单。
            string mapFile = Path.Combine(Config.ClientPath, "ClientFiles.txt");
            // 3.0.0.56：以前这里用 File.ReadAllBytes + CalcMD5，ClientFiles.txt 登记了 1.25 GB 的
            // ClientFull.zip.part2，每次启动/重载都把它整个读进大对象堆算 MD5，内存暴涨、IO 占满，
            // 主循环几十秒到几分钟不回包，玩家表现就是“卡二十多秒然后掉线”。
            // 现在改为流式 MD5（内存恒定 1 MB）+ per-file 磁盘缓存（文件名|大小|修改时间|MD5），
            // 文件没变就只 stat，重启秒过。
            string fileCachePath = Path.Combine(Config.ClientPath, "ClientFileHash.cache");
            Dictionary<string, string> fileCache = new Dictionary<string, string>();
            List<string> fileCacheOut = new List<string>();
            if (File.Exists(fileCachePath))
            {
                try
                {
                    foreach (string craw in File.ReadAllLines(fileCachePath))
                    {
                        if (string.IsNullOrWhiteSpace(craw)) continue;
                        int cbar = craw.LastIndexOf('|');
                        if (cbar <= 0) continue;
                        fileCache[craw.Substring(0, cbar)] = craw.Substring(cbar + 1);
                    }
                }
                catch { }
            }
            if (File.Exists(mapFile))
            {
                foreach (string raw in File.ReadAllLines(mapFile))
                {
                    string line = raw.Trim();
                    if (line.Length == 0 || line.StartsWith("#")) continue;

                    string[] parts = line.Split('|');
                    if (parts.Length < 2)
                    {
                        Log($"客户端清单格式错误（应为 文件名|客户端位置）：{line}");
                        continue;
                    }

                    string fileName = parts[0].Trim();
                    string clientKey = parts[1].Trim();
                    string full = Path.Combine(Config.ClientPath, fileName);

                    if (!File.Exists(full))
                    {
                        Log($"客户端清单里的文件不存在：{full}");
                        continue;
                    }

                    long len = new FileInfo(full).Length;
                    if (len > int.MaxValue)
                    {
                        Log($"客户端清单跳过超大文件（超过 2 GB，无法按 Size 下发）：{fileName}");
                        continue;
                    }
                    string fileHash = GetCachedClientFileHash(fileName, full, len, fileCache, fileCacheOut);
                    newFileHash[clientKey] = new ClientUpgradeItem()
                    {
                        Key = clientKey,
                        Size = (int)len,
                        Hash = fileHash,
                    };
                    newFileSource[clientKey] = full;
                    Log($"  + {fileName} => {clientKey}（{len} B）");
                }
            }
            else
            {
                DirectoryInfo di = new DirectoryInfo(Config.ClientPath);
                LoadDirHash(di, @"./", newFileHash, newFileSource);
            }
            try { File.WriteAllLines(fileCachePath, fileCacheOut.ToArray()); }
            catch (Exception ex) { Log($"写客户端文件哈希缓存失败（不影响功能）：{ex.Message}"); }
            //SaveHashFile(hash_file);
            Log($"客户端更新列表已成功生成，共 {newFileHash.Count} 个文件");

            ClientFileHash = newFileHash;
            ClientFileSource = newFileSource;

            // 3.0.0.51：同时准备全量清单（60 秒内重复调用直接复用上次结果）
            // 3.0.0.55：后台监视线程传 forceFull=true，绕过节流，换了文件立刻重建。
            if (forceFull || (DateTime.Now - _clientFullLoadedAt).TotalSeconds > 60)
                LoadClientRoot();
        }
        /// <summary>3.0.0.56：带磁盘缓存的单文件 MD5（流式，不整读内存）。</summary>
        private static string GetCachedClientFileHash(string name, string full, long len,
            Dictionary<string, string> cache, List<string> outCache)
        {
            string cacheKey = string.Format("{0}|{1}|{2}", name, len, File.GetLastWriteTimeUtc(full).Ticks);
            string h;
            if (cache.TryGetValue(cacheKey, out h))
            {
                outCache.Add(cacheKey + "|" + h);
                return h;
            }
            h = CalcFileMD5Stream(full);
            outCache.Add(cacheKey + "|" + h);
            return h;
        }
        private static void SaveHashFile(string filename)
        {
            using(StreamWriter sw = new StreamWriter(filename, false))
            {
                foreach(var item in ClientFileHash)
                {
                    sw.WriteLine($"{item.Key}={item.Value.Size},{item.Value.Hash}");
                }
            }
        }
        /// <summary>
        /// 3.0.0.52：取全量清单。60 秒节流重扫一次目录，
        /// 这样往 ClientRoot 里换新文件（比如新版 Launcher.exe）后不必重启服务端，
        /// 客户端也不会拿着过期清单去下载旧文件覆盖新文件。
        /// </summary>
        public static List<ClientUpgradeItem> GetClientFullItems()
        {
            // 3.0.0.53：这里绝对不能再做磁盘扫描。
            // 3.0.0.52 写的是“60 秒节流重扫 ClientRoot”，可它是在 ProcessPacket（服务端主循环）
            // 里同步跑的：2926 个文件 7.9 GB，只要有几个文件的 mtime 变了就要重算 MD5，
            // 整个服务器所有连接都被卡在这个调用上，客户端那边就永远停在“正在请求全量清单”。
            // 现在清单只在启动时扫一次（LoadClientRoot），请求时直接返回内存快照。
            // 3.0.0.55：先取一次引用，避免 Count 与 foreach 读到不同版本的字典。
            var snapshot = ClientFullHash;
            List<ClientUpgradeItem> items = new List<ClientUpgradeItem>(snapshot.Count);

            foreach (var pair in snapshot)
                items.Add(pair.Value);

            return items;
        }

        // ==================================================================================
        // 3.0.0.55：客户端清单后台热重载
        // ----------------------------------------------------------------------------------
        // 以前换 Launcher.exe 必须 docker compose restart：启动时才会重扫 ClientRoot。
        // 而重启后服务端要重新加载整个库，1~2 分钟内 17001 不回包，正在打怪的玩家会
        // “卡二十多秒然后掉线”。这个后台线程每 10 秒比对一次 ClientRoot 的文件指纹
        // （路径+大小+修改时间，2926 个文件约几十毫秒，不碰主循环），发现变化就在后台
        // 线程重建清单，然后整份引用替换。以后发版只丢文件，不用再重启。
        // ==================================================================================
        private static bool _clientRootWatcherStarted;

        public static void StartClientRootWatcher()
        {
            if (_clientRootWatcherStarted) return;
            _clientRootWatcherStarted = true;

            var th = new Thread(ClientRootWatchLoop) { IsBackground = true, Name = "ClientRootWatch" };
            th.Start();
            Log("[清单] 客户端清单后台监视已启动（10 秒轮询，替换文件免重启）");
        }

        private static void ClientRootWatchLoop()
        {
            const string root = "./datas/ClientRoot";

            // 3.0.0.137：启动时先取一次基准指纹。以前是“睡 10 秒再取基准”，
            // 启动瞬间正在换文件（部署期间 ClientRoot 刚被覆盖）时，这次变化会被当成基准，
            // 于是服务端内存里永远留着旧哈希，客户端下载后校验不过 → 每次启动都重下同一个文件。
            long last = 0;
            try { if (Directory.Exists(root)) last = ComputeRootFingerprint(root); } catch { }
            bool primed = true;

            while (true)
            {
                try
                {
                    Thread.Sleep(10000);

                    if (!Directory.Exists(root)) continue;

                    long fp = ComputeRootFingerprint(root);

                    if (!primed)
                    {
                        primed = true;
                        last = fp;
                        continue;
                    }

                    if (fp == last) continue;
                    last = fp;

                    Log("[清单] 检测到 ClientRoot 变化，后台重载客户端清单 ...");
                    LoadClientHash(true);
                    Log($"[清单] 后台重载完成：{ClientFullTag}");
                }
                catch (Exception ex)
                {
                    try { Log("[清单] 后台重载失败：" + ex.Message); } catch { }
                }
            }
        }

        /// <summary>ClientRoot 文件指纹：相对路径 + 大小 + 修改时间。跳过缓存/备份/日志/分卷。</summary>
        private static long ComputeRootFingerprint(string root)
        {
            long h = 17;

            foreach (string path in Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories))
            {
                string name = Path.GetFileName(path);

                if (name.Equals("ClientHash.cache", StringComparison.OrdinalIgnoreCase)) continue;
                if (name.IndexOf(".bak", StringComparison.OrdinalIgnoreCase) >= 0) continue;
                if (name.EndsWith(".log", StringComparison.OrdinalIgnoreCase)) continue;
                if (name.StartsWith("ClientFull.zip", StringComparison.OrdinalIgnoreCase)) continue;

                FileInfo fi = new FileInfo(path);

                h = h * 1000003L + fi.Length;
                h = h * 1000003L + fi.LastWriteTimeUtc.Ticks;
                h ^= path.Length;
            }

            return h;
        }

        /// <summary>
        /// 3.0.0.51：扫描未压缩干净全量客户端目录（./datas/ClientRoot），生成全量清单。
        /// 只给“客户端全量对比更新”用，不参与登录握手。
        ///
        /// 7.7 GB 逐文件算 MD5 很慢，所以带磁盘缓存 ClientHash.cache（key|大小|修改时间|MD5），
        /// 文件没变就直接复用，服务端重启后几秒内完成。
        /// </summary>
        public static void LoadClientRoot()
        {
            _clientFullLoadedAt = DateTime.Now;

            string root = "./datas/ClientRoot";

            try
            {
                if (!Directory.Exists(root))
                {
                    Log($"全量客户端目录不存在，跳过全量清单：{root}");
                    return;
                }

                string cacheFile = Path.Combine(root, "ClientHash.cache");
                Dictionary<string, string> cache = new Dictionary<string, string>();

                if (File.Exists(cacheFile))
                {
                    try
                    {
                        foreach (string raw in File.ReadAllLines(cacheFile))
                        {
                            if (string.IsNullOrWhiteSpace(raw)) continue;
                            int bar = raw.LastIndexOf('|');
                            if (bar <= 0) continue;
                            cache[raw.Substring(0, bar)] = raw.Substring(bar + 1);
                        }
                    }
                    catch { }
                }

                int total = 0, reused = 0;
                List<string> outCache = new List<string>();
                var newFullHash = new Dictionary<string, ClientUpgradeItem>();
                var newFullSource = new Dictionary<string, string>();

                ScanClientRoot(new DirectoryInfo(root), ".", cache, outCache, ref total, ref reused, newFullHash, newFullSource);

                // 全量包分卷单独登记：不进常规扫描（否则每次比对都以“本地缺失 2.5 GB”收场），
                // 但必须能被 C.UpgradeClient 请求到，2 GB 阈值触发时走它。
                string[] parts = { "./ClientFull.zip.part1", "./ClientFull.zip.part2" };
                foreach (string key in parts)
                {
                    string name = key.Replace("./", "");
                    string full = Path.Combine(root, name);
                    if (!File.Exists(full)) full = Path.Combine(Config.ClientPath, name);
                    if (!File.Exists(full)) continue;

                    long len = new FileInfo(full).Length;
                    if (len > int.MaxValue) continue;

                    newFullHash[key] = new ClientUpgradeItem { Key = key, Size = (int)len, Hash = "" };
                    newFullSource[key] = full;
                }

                try { File.WriteAllLines(cacheFile, outCache.ToArray()); }
                catch (Exception ex) { Log($"写全量清单缓存失败（不影响功能）：{ex.Message}"); }

                ClientFullHash = newFullHash;
                ClientFullSource = newFullSource;
                ClientFullTag = string.Format("{0} 项 / {1}", total, DateTime.Now.ToString("yyyy-MM-dd HH:mm"));
                Log($"全量客户端清单已生成：{total} 个文件（复用缓存 {reused} 个，另含全量包分卷 {newFullHash.Count - total} 个）");
            }
            catch (Exception ex)
            {
                Log($"生成全量客户端清单失败：{ex.Message}");
            }
        }

        private static void ScanClientRoot(DirectoryInfo di, string keyroot, Dictionary<string, string> cache,
            List<string> outCache, ref int total, ref int reused,
            Dictionary<string, ClientUpgradeItem> target, Dictionary<string, string> source)
        {
            foreach (FileInfo file in di.GetFiles())
            {
                string name = file.Name;

                // 服务端自用/备份/日志类文件绝不下发
                if (name.Equals("ClientHash.cache", StringComparison.OrdinalIgnoreCase)) continue;
                if (name.Equals("ClientFiles.txt", StringComparison.OrdinalIgnoreCase)) continue;
                if (name.IndexOf(".bak", StringComparison.OrdinalIgnoreCase) >= 0) continue;
                if (name.EndsWith(".old", StringComparison.OrdinalIgnoreCase)) continue;
                if (name.EndsWith(".pdb", StringComparison.OrdinalIgnoreCase)) continue;
                if (name.EndsWith(".log", StringComparison.OrdinalIgnoreCase)) continue;
                if (name.StartsWith("ClientFull.zip", StringComparison.OrdinalIgnoreCase)) continue;
                if (name.Equals("clientupdate.txt", StringComparison.OrdinalIgnoreCase)) continue;
                if (name.Equals("integrity.txt", StringComparison.OrdinalIgnoreCase)) continue;
                if (name.Equals("fullclient.txt", StringComparison.OrdinalIgnoreCase)) continue;
                if (name.Equals("fullclient.force", StringComparison.OrdinalIgnoreCase)) continue;
                if (name.Equals("updaterestart.txt", StringComparison.OrdinalIgnoreCase)) continue;

                // 3.0.0.198-C145：启动器自己管的两样东西 + 客户端本地运行痕迹，绝不能进全量清单。
                // 以前往 ClientRoot 里放过一次带日志的客户端目录，结果全服每人都被要求下载同一条
                // CheckSum.bin / clientboot.txt，客户端反复更新却永远对不上。
                if (name.Equals("Updater.exe", StringComparison.OrdinalIgnoreCase)) continue;      // 只由 Launcher 内嵌资源自管
                if (name.Equals("Library.dll", StringComparison.OrdinalIgnoreCase)) continue;      // 只走 ClientFiles.txt 白名单这一条通道
                if (name.Equals("CheckSum.bin", StringComparison.OrdinalIgnoreCase)) continue;
                if (name.Equals("clientboot.txt", StringComparison.OrdinalIgnoreCase)) continue;
                if (name.Equals("bootstrap.txt", StringComparison.OrdinalIgnoreCase)) continue;
                if (name.Equals("fullcheck.txt", StringComparison.OrdinalIgnoreCase)) continue;
                if (name.Equals("checkcache.txt", StringComparison.OrdinalIgnoreCase)) continue;
                if (name.EndsWith(".new", StringComparison.OrdinalIgnoreCase)) continue;           // 未落地的半成品
                if (name.EndsWith(".md5", StringComparison.OrdinalIgnoreCase)) continue;           // 3.0.0.198-C141 校验旁证

                if (file.Length > int.MaxValue) continue;

                string key = keyroot + "/" + name;
                string cacheKey = string.Format("{0}|{1}|{2}", key, file.Length, file.LastWriteTimeUtc.Ticks);

                string hash;
                if (cache.TryGetValue(cacheKey, out hash))
                {
                    reused++;
                }
                else
                {
                    try { hash = CalcFileMD5Stream(file.FullName); }
                    catch (Exception ex)
                    {
                        Log($"全量清单跳过无法读取的文件：{key} {ex.Message}");
                        continue;
                    }
                }

                outCache.Add(cacheKey + "|" + hash);

                target[key] = new ClientUpgradeItem { Key = key, Size = (int)file.Length, Hash = hash };
                source[key] = file.FullName;
                total++;
            }

            foreach (DirectoryInfo dir in di.GetDirectories())
            {
                if (dir.Name.StartsWith("backup", StringComparison.OrdinalIgnoreCase)) continue;
                if (dir.Name.StartsWith("ClientRoot", StringComparison.OrdinalIgnoreCase)) continue;

                ScanClientRoot(dir, keyroot + "/" + dir.Name, cache, outCache, ref total, ref reused, target, source);
            }
        }

        /// <summary>流式 MD5（小写 hex），与服务端 Functions.CalcMD5、客户端 CalcFileMD5 输出一致</summary>
        private static string CalcFileMD5Stream(string path)
        {
            using (FileStream fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite, 1 << 20))
            using (System.Security.Cryptography.MD5 md5 = System.Security.Cryptography.MD5.Create())
            {
                byte[] hash = md5.ComputeHash(fs);
                System.Text.StringBuilder sb = new System.Text.StringBuilder(hash.Length * 2);
                for (int i = 0; i < hash.Length; i++) sb.Append(hash[i].ToString("x2"));
                return sb.ToString();
            }
        }

        private static void LoadDirHash(DirectoryInfo di, string keyroot,
            Dictionary<string, ClientUpgradeItem> target, Dictionary<string, string> source)
        {
            FileInfo[] files = di.GetFiles();
            byte[] datas;
            string key;
            foreach(var file in files)
            {
                if (file.Name.Equals("ClientFileHash.cache", StringComparison.OrdinalIgnoreCase)) continue;
                key = Path.Combine(keyroot, file.Name);
                datas = File.ReadAllBytes(file.FullName);
                target[key] = new ClientUpgradeItem()
                {
                    Key = key,
                    Size = datas.Length,
                    Hash = Functions.CalcMD5(datas),
                };
            }

            DirectoryInfo[] directories = di.GetDirectories();
            foreach(var dir in directories)
            {
                // 2.2.6：跳过服务端自动生成的备份目录（Backup / backupSystem / backupUsers 等）。
                // 这些备份库在 ClientPath（datas/Database）内，每次存库都会新增 7.5MB 级别的 .db，
                // 递归扫描会把它们当客户端文件塞进更新清单（清单从 3 条涨到 7+ 条），
                // 还会在每次启动时把几十 MB 备份全部 ReadAllBytes + 算 MD5。
                if (dir.Name.StartsWith("backup", StringComparison.OrdinalIgnoreCase)) continue;
                LoadDirHash(dir, Path.Combine(keyroot, $"{dir.Name}/"), target, source);
            }
        }

        private static void LoadDatabase()
        {

            //@"./datas/Database/"
            DbSystemFile = File.ReadAllBytes(@"./datas/Database/System.db");
            DbSystemFileHash = Functions.CalcMD5(DbSystemFile);
            DbSystemFileTime = File.GetLastWriteTimeUtc(@"./datas/Database/System.db");

            // 3.0.0.199-C148：客户端有两条拿 System.db 的通道——
            // ①全量清单（datas/ClientRoot/Data/System.db）②登录时 CheckClientDb（datas/Database/System.db）。
            // 两份不是同一份文件时，客户端每次启动先按清单把旧库下下来，登录又被告知库是旧的、
            // 再推一遍新库，来回 8MB 死循环（2026-12-10 玩家端“反复更新”就是这么来的）。
            // 启动时强制对齐，改库后只管换 Database，清单通道自动跟着走。
            SyncClientRootSystemDb();

            Random = new Random();

            Session = new Session(SessionMode.Both)
            {
                BackUpDelay = 60,
            };

            MapInfoList = Session.GetCollection<MapInfo>();
            SafeZoneInfoList = Session.GetCollection<SafeZoneInfo>();
            ItemInfoList = Session.GetCollection<ItemInfo>();
            MonsterInfoList = Session.GetCollection<MonsterInfo>();
            DropInfoList = Session.GetCollection<DropInfo>();
            RespawnInfoList = Session.GetCollection<RespawnInfo>();
            MagicInfoList = Session.GetCollection<MagicInfo>();

            AccountInfoList = Session.GetCollection<AccountInfo>();
            CharacterInfoList = Session.GetCollection<CharacterInfo>();
            BeltLinkList = Session.GetCollection<CharacterBeltLink>();
            AutoPotionLinkList = Session.GetCollection<AutoPotionLink>();
            UserItemList = Session.GetCollection<UserItem>();
            UserItemStatsList = Session.GetCollection<UserItemStat>();
            RefineInfoList = Session.GetCollection<RefineInfo>();
            UserMagicList = Session.GetCollection<UserMagic>();
            BuffInfoList = Session.GetCollection<BuffInfo>();
            SetInfoList = Session.GetCollection<SetInfo>();
            SetInfoStatList = Session.GetCollection<SetInfoStat>();
            QuestInfoList = Session.GetCollection<QuestInfo>();
            QuestRequirementList = Session.GetCollection<QuestRequirement>();
            QuestRewardList = Session.GetCollection<QuestReward>();
            QuestTaskList = Session.GetCollection<QuestTask>();
            QuestTaskMonsterDetailsList = Session.GetCollection<QuestTaskMonsterDetails>();
            AuctionInfoList = Session.GetCollection<AuctionInfo>();
            MailInfoList = Session.GetCollection<MailInfo>();
            AuctionHistoryInfoList = Session.GetCollection<AuctionHistoryInfo>();
            UserDropList = Session.GetCollection<UserDrop>();
            StoreInfoList = Session.GetCollection<StoreInfo>();
            BaseStatList = Session.GetCollection<BaseStat>();
            MovementInfoList = Session.GetCollection<MovementInfo>();
            NPCInfoList = Session.GetCollection<NPCInfo>();
            NPCPageList = Session.GetCollection<NPCPage>();
            NPCCheckList = Session.GetCollection<NPCCheck>();
            NPCActionList = Session.GetCollection<NPCAction>();
            NPCButtonList = Session.GetCollection<NPCButton>();
            NPCGoodList = Session.GetCollection<NPCGood>();
            NPCTypeList = Session.GetCollection<NPCType>();
            MapRegionList = Session.GetCollection<MapRegion>();
            GuildInfoList = Session.GetCollection<GuildInfo>();
            GuildMemberInfoList = Session.GetCollection<GuildMemberInfo>();
            UserQuestList = Session.GetCollection<UserQuest>();
            UserQuestTaskList = Session.GetCollection<UserQuestTask>();
            CompanionSkillInfoList = Session.GetCollection<CompanionSkillInfo>();

            CompanionInfoList = Session.GetCollection<CompanionInfo>();
            CompanionLevelInfoList = Session.GetCollection<CompanionLevelInfo>();
            UserCompanionList = Session.GetCollection<UserCompanion>();
            UserCompanionUnlockList = Session.GetCollection<UserCompanionUnlock>();
            BlockInfoList = Session.GetCollection<BlockInfo>();
            CastleInfoList = Session.GetCollection<CastleInfo>();
            UserConquestList = Session.GetCollection<UserConquest>();
            GameGoldPaymentList = Session.GetCollection<GameGoldPayment>();
            GameStoreSaleList = Session.GetCollection<GameStoreSale>();
            GuildWarInfoList = Session.GetCollection<GuildWarInfo>();
            UserConquestStatsList = Session.GetCollection<UserConquestStats>();
            UserFortuneInfoList = Session.GetCollection<UserFortuneInfo>();
            WeaponCraftStatInfoList = Session.GetCollection<WeaponCraftStatInfo>();
            MonsterStatList = Session.GetCollection<MonsterInfoStat>();

             GoldInfo = ItemInfoList.Binding.First(x => x.Effect == ItemEffect.Gold);
            RefinementStoneInfo = ItemInfoList.Binding.First(x => x.Effect == ItemEffect.RefinementStone);
            FragmentInfo = ItemInfoList.Binding.First(x => x.Effect == ItemEffect.Fragment1);
            Fragment2Info = ItemInfoList.Binding.First(x => x.Effect == ItemEffect.Fragment2);
            Fragment3Info = ItemInfoList.Binding.First(x => x.Effect == ItemEffect.Fragment3);

            ItemPartInfo = ItemInfoList.Binding.First(x => x.Effect == ItemEffect.ItemPart);
            FortuneCheckerInfo = ItemInfoList.Binding.First(x => x.Effect == ItemEffect.FortuneChecker);


            MysteryShipMapRegion = MapRegionList?.Binding?.FirstOrDefault(x=> x.Map.Description == Config.异界之门关联地图名称);
            LairMapRegion = MapRegionList?.Binding?.FirstOrDefault(x => x.Map.Description == Config.地狱之门关联地图名称);
            StarterGuild = GuildInfoList.Binding.FirstOrDefault(x => x.StarterGuild);

            AutoFightConfList = Session.GetCollection<AutoFightConfig>();

            if (StarterGuild == null)
            {
                StarterGuild = GuildInfoList.CreateNewObject();
                StarterGuild.StarterGuild = true;
            }

            StarterGuild.GuildName = Config.StarterGuildName;

            #region Create Ranks
            Rankings = new LinkedList<CharacterInfo>();
            TopRankings = new HashSet<CharacterInfo>();
            foreach (CharacterInfo info in CharacterInfoList.Binding)
            {
                if (info.Deleted || !info.Account.Activated 
                    || info.Account.Banned 
                    || info.Account.EMailAddress == SuperAdmin) continue;

                info.RankingNode = Rankings.AddLast(info);
                RankingSort(info, false);
            }
            UpdateLead();
            #endregion

            for (int i = UserQuestList.Count - 1; i >= 0; i--)
                if (UserQuestList[i].QuestInfo == null)
                    UserQuestList[i].Delete();

            for (int i = UserQuestTaskList.Count - 1; i >= 0; i--)
                if (UserQuestTaskList[i].Task == null)
                    UserQuestTaskList[i].Delete();

            foreach (MonsterInfo monster in MonsterInfoList.Binding)
            {
                if (!monster.IsBoss) continue;
                if (monster.Drops.Count == 0) continue;

                BossList.Add(monster);

            }

            Messages = new ConcurrentQueue<IPNMessage>();

            PaymentList.Clear();

            if (Directory.Exists(VerifiedPath))
            {
                string[] files = Directory.GetFiles(VerifiedPath);

                foreach (string file in files)
                    Messages.Enqueue(new IPNMessage { FileName = file, Message = File.ReadAllText(file), Verified = true });
            }

            Session.BackUpSpace = Config.玩家数据备份间隔;
        }
        //Only works on Increasing EXP, still need to do Rebirth or loss of exp ranking update.
        public static void RankingSort(CharacterInfo character, bool updateLead = true)
        {
            if (character.Deleted
                || !character.Account.Activated 
                || character.Account.Banned 
                || character.Account.EMailAddress == SuperAdmin)
                return;

            bool changed = false;

            LinkedListNode<CharacterInfo>? node;
            while ((node = character.RankingNode?.Previous) != null)
            {
                if (node.Value.Rebirth > character.Rebirth) break;

                if (node.Value.Rebirth == character.Rebirth 
                    && node.Value.Level > character.Level) 
                    break;

                if (node.Value.Rebirth == character.Rebirth 
                    && node.Value.Level == character.Level 
                    && node.Value.Experience >= character.Experience) 
                    break;

                changed = true;

                Rankings.Remove(character.RankingNode);
                Rankings.AddBefore(node, character.RankingNode);
            }

            if (!updateLead || (TopRankings.Count >= 20 && !changed)) return; //5 * 4

            UpdateLead();
        }
        public static void QuitRanking(AccountInfo account)
        {
            foreach (var ch in account.Characters)
                QuitRanking(ch);
        }
        public static void QuitRanking(CharacterInfo character)
        {
            if (Rankings.Contains(character))
                Rankings.Remove(character);
        }
        public static void AddRanking(AccountInfo account)
        {
            if (!account.Activated) return;

            foreach(var ch in account.Characters)
                if (!ch.Deleted)
                    AddRanking(ch);
        }
        public static void AddRanking(CharacterInfo character)
        {
            if (Rankings.Contains(character)) return;

            Rankings.AddLast(character);
            RankingSort(character, true);
        }
        public static void UpdateLead()
        {
            HashSet<CharacterInfo> newTopRankings = new HashSet<CharacterInfo>();
            
            int war = 5, wiz = 5, tao = 5, ass = 5;

            foreach (CharacterInfo cInfo in Rankings)
            {
                if (cInfo.Deleted 
                    || !cInfo.Account.Activated 
                    || cInfo.Account.Banned 
                    || cInfo.Account.EMailAddress == SuperAdmin) 
                    continue;

                switch (cInfo.Class)
                {
                    case MirClass.Warrior:
                        if (war == 0) continue;
                        war--;
                        newTopRankings.Add(cInfo);
                        break;
                    case MirClass.Wizard:
                        if (wiz == 0) continue;
                        wiz--;
                        newTopRankings.Add(cInfo);
                        break;
                    case MirClass.Taoist:
                        if (tao == 0) continue;
                        tao--;
                        newTopRankings.Add(cInfo);
                        break;
                    case MirClass.Assassin:
                        if (ass == 0) continue;
                        ass--;
                        newTopRankings.Add(cInfo);
                        break;
                }

                if (war == 0 && wiz == 0 && tao == 0 && ass == 0) break;
            }

            foreach (CharacterInfo info in TopRankings)
            {
                if (newTopRankings.Contains(info)) continue;

                info.Player?.BuffRemove(BuffType.Ranking);
            }

            foreach (CharacterInfo info in newTopRankings)
            {
                if (TopRankings.Contains(info)) continue;

                info.Player?.BuffAdd(BuffType.Ranking, TimeSpan.MaxValue, null, true, false, TimeSpan.Zero);
            }

            TopRankings = newTopRankings;
        }

        public static void LoadSensitiveWords()
        {
            try
            {
                SensitiveWords = null;
                string file = "./datas/敏感词.txt";
                if (!File.Exists(file))
                {
                    Log($"敏感词库文件 {file} 不存在，关闭敏感词判断");
                    return;
                }

                using FileStream stream = File.OpenRead(file);
                using var reader = new StreamReader(stream);
                string? line;
                List<string> words = new();
                while ((line = reader.ReadLine()) != null)
                {
                    line = line.Trim().ToLower();
                    if (string.IsNullOrEmpty(line)) continue;

                    words.Add(line);
                }

                if (words.Count > 0)
                    SensitiveWords = new(words.ToArray());
                
                Log($"共加载 {words.Count} 条敏感词");
            }
            catch (Exception ex) 
            { 
                Log($"加载敏感词库发生异常：{ex.Message}");
                if(!string.IsNullOrEmpty(ex.StackTrace))
                    Log(ex.StackTrace);
            }
        }

        private static void StartEnvir()
        {
            LoadSensitiveWords();
            LoadDatabase();

            if (string.IsNullOrEmpty(Config.WelcomeWordsFile) || !File.Exists(Config.WelcomeWordsFile))
                Log($"欢迎语文件配置无效，取消欢迎语.");
            else
            {
                try
                {
                    using (FileStream stream = File.OpenRead(Config.WelcomeWordsFile))
                    {
                        var reader = new StreamReader(stream);
                        string? line;
                        string? tmp;
                        while((line = reader.ReadLine()) != null)
                        {
                            tmp = line.Trim();
                            if (string.IsNullOrEmpty(tmp)) continue;
                            
                            WelcomeList.Add(tmp);
                        }
                    }
                }
                catch(Exception ex) 
                { 
                    Log($"加载欢迎语文件出现异常 {Config.WelcomeWordsFile}"); 
                }
            }

            #region Load Files
            for (int i = 0; i < MapInfoList.Count; i++)
                Maps[MapInfoList[i]] = new Map(MapInfoList[i]);


            //Parallel.ForEach(Maps, x => x.Value.Load());
            foreach (KeyValuePair<MapInfo, Map> pair in Maps) { pair.Value.Load(); }

            #endregion

            foreach (Map map in Maps.Values)
                map.Setup();

            Parallel.ForEach(MapRegionList.Binding, x =>
            {
                Map map = GetMap(x.Map);

                if (map == null) return;

                x.CreatePoints(map.Width);
            });
            
            CreateSafeZones();

            CreateMovements();

            CreateNPCs();

            CreateSpawns();
        }

        // 3.0.0.0：就近螺旋搜索有效格。地图数据里存在空洞格（Cells[x,y] 为 null），单纯夹紧边界无效，
        // 必须在原坐标附近向外逐圈找第一个真实存在的格，找不到返回 (-1,-1)。
        private static Point FindNearbyPoint(Map map, Point origin, int maxRadius)
        {
            List<Cell> cells = map.GetCells(origin, 0, maxRadius);

            Point best = new Point(-1, -1);
            int bestDist = int.MaxValue;

            foreach (Cell cell in cells)
            {
                int dist = Math.Abs(cell.Location.X - origin.X) + Math.Abs(cell.Location.Y - origin.Y);

                if (dist < bestDist)
                {
                    bestDist = dist;
                    best = cell.Location;
                }
            }

            return best;
        }

        private static void CreateMovements()
        {
            int total = 0;
            int success = 0;
            int sourceNull = 0;
            int sourceNullFirst = -1;
            int sourceNullLast = -1;
            string sourceNullTarget = "无";
            int sourceMapBad = 0;
            int destinationNull = 0;
            int destinationMapBad = 0;
            int sourceOutMovements = 0;
            int sourceOutPoints = 0;
            int destinationOutMovements = 0;
            int destinationOutPoints = 0;

            // 3.0.0.0：奔马岛区域诊断已在第二轮完成（21 个区域，其中 14 个为「刷怪点1..14」，与断裂条目数一致）

            foreach (MovementInfo movement in MovementInfoList.Binding)
            {
                total++;

                if (movement.SourceRegion == null)
                {
                    sourceNull++;

                    // 3.0.0.0：源区域引用已不存在（历史残留），记录首尾序号便于追溯，但不逐条刷日志
                    if (sourceNull == 1)
                    {
                        sourceNullFirst = movement.Index;
                        sourceNullTarget = movement.DestinationRegion == null ? "无" : movement.DestinationRegion.ServerDescription;
                    }

                    sourceNullLast = movement.Index;
                    continue;
                }

                Map sourceMap = GetMap(movement.SourceRegion.Map);
                if (sourceMap == null)
                {
                    sourceMapBad++;
                    Log(string.Format("[地图连接点] 源映射错误, SourceRegion: {0}", movement.SourceRegion.ServerDescription));
                    continue;
                }

                if (movement.DestinationRegion == null)
                {
                    destinationNull++;
                    Log(string.Format("[地图连接点] 目标区域没有找到, DestinationRegion: 缺失, SourceRegion: {0}", movement.SourceRegion.ServerDescription));
                    continue;
                }

                Map destMap = GetMap(movement.DestinationRegion.Map);
                if (destMap == null)
                {
                    destinationMapBad++;
                    Log(string.Format("[地图连接点] 目标映射错误, DestinationRegion: {0}", movement.DestinationRegion.ServerDescription));
                    continue;
                }

                int outOfBounds = 0;
                Point firstOut = Point.Empty;
                Point firstFixed = Point.Empty;

                // 3.0.0.0：区域存在但点位为空的诊断（这类连接点使用时会直接失效）
                if (movement.SourceRegion.PointList == null || movement.SourceRegion.PointList.Count == 0)
                {
                    Log(string.Format("[地图连接点] 源区域无点位, SourceRegion: {0}, Size={1}, BitRegion={2}",
                        movement.SourceRegion.ServerDescription,
                        movement.SourceRegion.Size,
                        movement.SourceRegion.BitRegion == null ? "null" : movement.SourceRegion.BitRegion.Length.ToString()));
                }

                foreach (Point sPoint in movement.SourceRegion.PointList)
                {
                    Cell source = sourceMap.GetCell(sPoint);
                    Point target = sPoint;

                    if (source == null)
                    {
                        // 3.0.0.0：源点位落在空洞格时，就近螺旋找真实有效格（夹紧边界对空洞无效）
                        Point near = FindNearbyPoint(sourceMap, sPoint, 10);

                        if (near.X < 0) continue;

                        target = near;

                        if (outOfBounds == 0)
                        {
                            firstOut = sPoint;
                            firstFixed = target;
                        }

                        outOfBounds++;

                        source = sourceMap.GetCell(target);

                        if (source == null) continue;
                    }

                    if (source.Movements == null)
                        source.Movements = new List<MovementInfo>();

                    source.Movements.Add(movement);
                }

                if (outOfBounds > 0)
                {
                    sourceOutMovements++;
                    sourceOutPoints += outOfBounds;

                    Log(string.Format("[地图连接点] 源点位越界已修正, SourceRegion: {0}, 修正点 {1} 个（示例 X:{2},Y:{3} -> X:{4},Y:{5}）", movement.SourceRegion.ServerDescription, outOfBounds, firstOut.X, firstOut.Y, firstFixed.X, firstFixed.Y));
                }

                int destOutOfBounds = 0;
                Point firstDestOut = Point.Empty;
                Point firstDestFixed = Point.Empty;
                int destFixedPoints = 0;

                if (movement.DestinationRegion.PointList != null)
                {
                    // 3.0.0.0：目标点位落在空洞格时，就近螺旋找真实有效格并写回，传送落点不再悬空
                    List<Point> destPoints = movement.DestinationRegion.PointList;

                    for (int i = 0; i < destPoints.Count; i++)
                    {
                        Point dPoint = destPoints[i];

                        if (destMap.GetCell(dPoint) != null) continue;

                        Point fixedPoint = FindNearbyPoint(destMap, dPoint, 10);

                        if (destOutOfBounds == 0)
                        {
                            firstDestOut = dPoint;
                            firstDestFixed = fixedPoint;
                        }

                        destOutOfBounds++;

                        if (fixedPoint.X >= 0 && destMap.GetCell(fixedPoint) != null)
                        {
                            destPoints[i] = fixedPoint;
                            destFixedPoints++;
                        }
                    }
                }

                if (destOutOfBounds > 0)
                {
                    destinationOutMovements++;
                    destinationOutPoints += destOutOfBounds;

                    Log(string.Format("[地图连接点] 目标点位越界已修正, DestinationRegion: {0}, 越界点 {1} 个 / 已就近修正 {2} 个（示例 X:{3},Y:{4} -> X:{5},Y:{6}）", movement.DestinationRegion.ServerDescription, destOutOfBounds, destFixedPoints, firstDestOut.X, firstDestOut.Y, firstDestFixed.X, firstDestFixed.Y));
                }

                success++;
            }

            Log(string.Format("[MAP] 连接点：总计 {0} 条 / 成功 {1} 条 / 源区域缺失 {2} / 源映射错误 {3} / 目标区域缺失 {4} / 目标映射错误 {5} / 源点位越界已修正 {6} 条（点 {7} 个）/ 目标点位越界 {8} 条（点 {9} 个）",
                total, success, sourceNull, sourceMapBad, destinationNull, destinationMapBad, sourceOutMovements, sourceOutPoints, destinationOutMovements, destinationOutPoints));

            if (sourceNull > 0)
                Log(string.Format("[MAP] 源区域缺失明细：{0} 条（#{1}-#{2}），目标统一为「{3}」，源区域在数据中已不存在，按历史残留跳过",
                    sourceNull, sourceNullFirst, sourceNullLast, sourceNullTarget));

            // 3.0.0.0：地图可达性体检 —— 统计每张地图被连接点命中的次数，输出 datas/MapEntryReport.txt
            try
            {
                Dictionary<MapInfo, int> inAll = new Dictionary<MapInfo, int>();
                Dictionary<MapInfo, int> inOk = new Dictionary<MapInfo, int>();
                Dictionary<MapInfo, int> outAll = new Dictionary<MapInfo, int>();

                for (int i = 0; i < MapInfoList.Count; i++)
                {
                    MapInfo info = MapInfoList[i];

                    if (info == null) continue;

                    inAll[info] = 0;
                    inOk[info] = 0;
                    outAll[info] = 0;
                }

                foreach (MovementInfo movement in MovementInfoList.Binding)
                {
                    MapInfo sourceMap = movement.SourceRegion == null ? null : movement.SourceRegion.Map;
                    MapInfo destMap = movement.DestinationRegion == null ? null : movement.DestinationRegion.Map;

                    if (sourceMap != null && outAll.ContainsKey(sourceMap)) outAll[sourceMap]++;

                    if (destMap != null && inAll.ContainsKey(destMap))
                    {
                        inAll[destMap]++;

                        if (sourceMap != null) inOk[destMap]++;
                    }
                }

                StringBuilder sb = new StringBuilder();
                sb.AppendLine("地图\t有效入口\t全部入口\t出口\t文件名");

                List<MapInfo> order = new List<MapInfo>(inAll.Keys);
                order.Sort(delegate (MapInfo a, MapInfo b)
                {
                    int cmp = inOk[a].CompareTo(inOk[b]);
                    if (cmp != 0) return cmp;
                    return string.Compare(a.Description, b.Description, StringComparison.Ordinal);
                });

                foreach (MapInfo info in order)
                    sb.AppendLine(string.Format("{0}\t{1}\t{2}\t{3}\t{4}", info.Description, inOk[info], inAll[info], outAll[info], info.FileName));

                sb.AppendLine();
                sb.AppendLine("=== 有效入口为 0 的地图 ===");
                foreach (MapInfo info in order)
                {
                    if (inOk[info] != 0) continue;

                    sb.AppendLine(string.Format("{0}\t出口={1}\t文件名={2}", info.Description, outAll[info], info.FileName));
                }

                File.WriteAllText("./datas/MapEntryReport.txt", sb.ToString(), Encoding.UTF8);
                Log(string.Format("[MAP] 地图可达性报告已生成：共 {0} 张地图", order.Count));
            }
            catch (Exception ex)
            {
                Log(string.Format("[MAP] 地图可达性报告生成失败：{0}", ex.Message));
            }

            // 3.0.0.0：导出各图「入口 / 传送门」类区域的真实坐标，用于开放不可直达地图的传送点
            try
            {
                StringBuilder entry = new StringBuilder();
                entry.AppendLine("区域\t地图\tSize\t点数\t前5个坐标");

                foreach (MapRegion region in MapRegionList.Binding)
                {
                    if (region.Map == null || region.PointList == null || region.PointList.Count == 0) continue;

                    string desc = region.ServerDescription ?? "";

                    if (desc.IndexOf("入口", StringComparison.Ordinal) < 0 && desc.IndexOf("传送门", StringComparison.Ordinal) < 0) continue;

                    StringBuilder points = new StringBuilder();

                    for (int i = 0; i < region.PointList.Count && i < 5; i++)
                    {
                        if (i > 0) points.Append(" ");
                        points.Append(region.PointList[i].X).Append(",").Append(region.PointList[i].Y);
                    }

                    entry.AppendLine(string.Format("{0}\t{1}\t{2}\t{3}\t{4}", desc, region.Map.Description, region.Size, region.PointList.Count, points));
                }

                File.WriteAllText("./datas/EntryPoints.txt", entry.ToString(), Encoding.UTF8);
                Log("[MAP] 入口点位清单已生成：datas/EntryPoints.txt");
            }
            catch (Exception ex)
            {
                Log(string.Format("[MAP] 入口点位清单生成失败：{0}", ex.Message));
            }
        }

        private static void CreateNPCs()
        {
            foreach (NPCInfo info in NPCInfoList.Binding)
            {
                if (info.Region == null) continue;
                
                Map map = GetMap(info.Region.Map);

                if (map == null)
                {
                    Log(string.Format("[NPC] 映射错误, NPC: {0}, Map: {1}", info.NPCName, info.Region.ServerDescription));
                    continue;
                }

                NPCObject ob = new NPCObject
                {
                    NPCInfo = info,
                };

                if (!ob.Spawn(info.Region))
                    Log(string.Format("[NPC] 无法创建 NPC, Region: {0}, NPC: {1}", info.Region.ServerDescription, info.NPCName));
            }
        }

        private static void CreateSafeZones()
        {
            foreach (SafeZoneInfo info in SafeZoneInfoList.Binding)
            {
                if (info.Region == null) continue;

                Map map = GetMap(info.Region.Map);

                if (map == null)
                {
                    Log(string.Format("[安全区] 映射错误, Map: {0}", info.Region.ServerDescription));
                    continue;
                }
                
                HashSet<Point> edges = new HashSet<Point>();

                foreach (Point point in info.Region.PointList)
                {
                    Cell cell = map.GetCell(point);

                    if (cell == null)
                    {
                        Log(string.Format("[安全区] 位置错误, Region: {0}, X: {1}, Y: {2}.", info.Region.ServerDescription, point.X, point.Y));

                        continue;
                    }

                    cell.SafeZone = info;
                    
                    for (int i = 0; i < 8; i++)
                    {
                        Point test = Functions.Move(point, (MirDirection) i);

                        if (info.Region.PointList.Contains(test)) continue;

                        if (map.GetCell(test) == null) continue;

                        edges.Add(test);
                    }
                }

                map.HasSafeZone = true;

                foreach (Point point in edges)
                {
                    SpellObject ob = new SpellObject
                    {
                        Visible = true,
                        DisplayLocation = point,
                        TickCount = 10,
                        TickFrequency = TimeSpan.FromDays(365),
                        Effect = SpellEffect.SafeZone
                    };

                    ob.Spawn(map.Info, point);
                }

                if (info.BindRegion == null) continue;

                map = GetMap(info.BindRegion.Map);

                if (map == null)
                {
                    Log(string.Format("[安全区] 绑定映射失败, Map: {0}", info.Region.ServerDescription));
                    continue;
                }
                
                foreach (Point point in info.BindRegion.PointList)
                {
                    Cell cell = map.GetCell(point);

                    if (cell == null)
                    {
                        Log(string.Format("[安全区] 位置错误, Region: {0}, X: {1}, Y: {2}.", info.BindRegion.ServerDescription, point.X, point.Y));
                        continue;
                    }

                    info.ValidBindPoints.Add(point);
                }

            }
        }

        private static void CreateSpawns()
        {
            foreach (RespawnInfo info in RespawnInfoList.Binding)
            {
                if (info.Monster == null) continue;
                if (info.Region == null) continue;

                Map map = GetMap(info.Region.Map);

                if (map == null)
                {
                    Log(string.Format("[刷怪] 映射错误, Map: {0}", info.Region.ServerDescription));
                    continue;
                }
                
                Spawns.Add(new SpawnInfo(info));

            }
        }

        private static void StopEnvir()
        {
            Now = DateTime.MinValue;

            // 2.2.2 E：关停前先落盘队列积压，避免改动只停留在内存。
            SaveQueue.Instance.Flush();

            Session = null;


            MapInfoList = null;
            SafeZoneInfoList = null;
            AccountInfoList = null;
            CharacterInfoList = null;


            MapInfoList = null;
            SafeZoneInfoList = null;
            ItemInfoList = null;
            MonsterInfoList = null;
            DropInfoList = null;
            RespawnInfoList = null;
            MagicInfoList = null;

            AccountInfoList = null;
            CharacterInfoList = null;
            BeltLinkList = null;
            UserItemList = null;
            UserItemStatsList = null;
            UserMagicList = null;
            BuffInfoList = null;
            SetInfoList = null;
            SetInfoStatList = null;
            QuestInfoList = null;
            QuestRequirementList = null;
            QuestRewardList = null;
            QuestTaskList = null;
            QuestTaskMonsterDetailsList = null;
            ItemInfoStatList = null;
            NPCPageList = null;
            NPCCheckList = null;
            NPCActionList = null;
            NPCButtonList = null;
            NPCGoodList = null;
            NPCTypeList = null;

            Rankings = null;
            Random = null;


            Maps.Clear();
            Objects.Clear();
            ActiveObjects.Clear();
            Players.Clear();

            Spawns.Clear();

            _ObjectID = 0;


            EnvirThread = null;
        }

        public static void AutoClearUserDatas(bool force = false)
        {
            if (!force && (Config.数据清理间隔分钟 <= 0 || AutoClearUserDatasTime > Now))
                return;

            AutoClearUserDatasTime = Now.AddMinutes(Config.数据清理间隔分钟);
            var count = ClearUserDatas();

            //Log($"自动清理用户垃圾数据：共清理 {count} 条");
        }
        public static void EnvirLoop()
        {
            EnvirThreadId = Thread.CurrentThread.ManagedThreadId;
            Now = Time.Now;
            DateTime DBTime = Now + Config.DBSaveDelay;

            StartEnvir();
            StartNetwork();
            StartWebServer();

            Started = NetworkStarted;
            
            int count = 0, loopCount = 0;
            DateTime nextCount = Now.AddSeconds(1), UserCountTime = Now.AddMinutes(5), saveTime;
            _webHookScheduler = new WebHookScheduler();
            _thresholdMonitor = new ThresholdMonitor();
            long previousTotalSent = 0, previousTotalReceived = 0;
            int lastindex = 0;
            long conDelay = 0;
            Thread logThread = new Thread(WriteLogsLoop) { IsBackground = true };
            logThread.Start();

            LastWarTime = Now;

            bool ship = MysteryShipMapRegion != null && MysteryShipMapRegion.PointList.Count > 0;

            if (ship)
                Log($"幽灵船通向地图：{MysteryShipMapRegion?.Map?.Description}");
            else
                Log("幽灵船关闭");

            bool lair = LairMapRegion != null && LairMapRegion.PointList.Count > 0;

            if (lair)
                Log($"地狱之门通向地图：{LairMapRegion?.Map?.Description}");
            else
                Log("地狱之门关闭");

            Log(string.Format("加载耗时: {0}", Functions.ToString(Time.Now - Now, true)));

            // 极品词条规则（掉落装备随机属性）：启动时加载一次 datas/QualityRules.json，文件不存在就按默认数值生成
            try
            {
                var quality = ItemQuality.Current;
                Log($"[极品] 规则已加载：总概率 1/{quality.ChanceDenominator}，稀有倍数 {quality.RarityMultiplier}，词条 {quality.Rules.Count} 条（{ItemQuality.FilePath}）");
            }
            catch (Exception ex)
            {
                Log($"[极品] 规则加载失败，本轮将不出极品词条：{ex.Message}");
            }

            if (Config.数据清理间隔分钟 > 0)
                Log($"共清理 {ClearUserDatas(true)} 条数据");

            // 假人（虚拟玩家）：配置在 datas/BotConfig.json，启用后按数量自建账号/角色并上线
            try
            {
                BotManager.Start();
            }
            catch (Exception ex)
            {
                Log($"[假人] 启动失败：{ex.Message}");
            }

            while (Started)
            {
                Now = Time.Now;
                loopCount++;

                try
                {
                    SConnection connection;
                    while (!NewConnections.IsEmpty)
                    {
                        if (!NewConnections.TryDequeue(out connection)) break;
                        int ipCount;
                        IPCount.TryGetValue(connection.IPAddress, out ipCount);
                        IPCount[connection.IPAddress] = ipCount + 1;

                        Connections.Add(connection);
                    }

                    long bytesSent = 0;
                    long bytesReceived = 0;

                    for (int i = Connections.Count - 1; i >= 0; i--)
                    {
                        if (i >= Connections.Count) break;

                        connection = Connections[i];

                        try{ connection.Process(); }
                        catch(Exception ex) { Log(ex); }
                        bytesSent += connection.TotalBytesSent;
                        bytesReceived += connection.TotalBytesReceived;
                    }

                    long delay = (Time.Now - Now).Ticks / TimeSpan.TicksPerMillisecond;
                    if (delay > conDelay)
                        conDelay = delay;

                    for (int i = Players.Count - 1; i >= 0; i--)
                    {
                        try { Players[i].StartProcess(); }
                        catch(Exception ex) { Log(ex); }
                    }

                    // 假人（虚拟玩家）AI：真玩家处理完之后再让假人思考/走位/打怪
                    try { BotManager.Update(); }
                    catch(Exception ex) { Log(ex); }

                    // C265：GM 命令“叛变”的 10 秒倒计时到点统一执行
                    try { ProcessPetRebellion(); }
                    catch(Exception ex) { Log(ex); }

                    // C273：租赁随从到期/半小时提示由主循环统一驱动，不受怪物子类重写 Process/ProcessAI 影响
                    try { ProcessRentalPets(); }
                    catch(Exception ex) { Log(ex); }

                    // GM 在线人数播报：每 60 秒给在线的 GM 发一条系统消息（含真人/假人分项）
                    try
                    {
                        if (Now >= NextGmStatusTime)
                        {
                            NextGmStatusTime = Now.AddSeconds(60);

                            int humans = 0;
                            for (int i = Players.Count - 1; i >= 0; i--)
                            {
                                var pl = Players[i];
                                if (pl != null && !pl.IsBot && !pl.Dead) humans++;
                            }

                            int bots = 0;
                            // 只数真正在线的假人：CurrentBotTotal 是"在线 + 已持久化离线 + 绑定"的总数，会把没上线的也算进去
                            for (int i = Players.Count - 1; i >= 0; i--)
                            {
                                var pb = Players[i];
                                if (pb != null && pb.IsBot && pb.Connection != null) bots++;
                            }

                            string status = string.Format("【在线状态】真人 {0} 人，假人 {1} 个，合计 {2} 人在线", humans, bots, humans + bots);

                            for (int i = Players.Count - 1; i >= 0; i--)
                            {
                                var pl = Players[i];
                                if (pl == null || !pl.GameMaster || pl.Connection == null) continue;
                                try { pl.Connection.ReceiveChat(status, MessageType.System); }
                                catch { }
                            }
                        }
                    }
                    catch (Exception ex) { Log(ex); }

                    // 2.2.2 L：节日活动定时到点自动激活
                    try { EventManager.Tick(); }
                    catch(Exception ex) { Log(ex); }

                    TotalBytesSent = DBytesSent + bytesSent;
                    TotalBytesReceived = DBytesReceived + bytesReceived;

                    if (ServerBuffChanged)
                    {
                        for (int i = Players.Count - 1; i >= 0; i--)
                        {
                            try { Players[i].ApplyServerBuff(); }
                            catch (Exception ex) { Log(ex); }
                        }

                        ServerBuffChanged = false;
                    }

                   DateTime  loopTime = Time.Now.AddMilliseconds(1);

                    if (lastindex < 0) lastindex = ActiveObjects.Count;

                    while (Time.Now <= loopTime)
                    {
                        if (ActiveObjects.Count == 0) break;

                        lastindex--;

                        if (lastindex >= ActiveObjects.Count) continue;

                        if (lastindex < 0) break;

                        MapObject ob = ActiveObjects[lastindex];

                        if (ob.Race == ObjectType.Player) continue;

                        try
                        {
                            ob.StartProcess();
                            count++;
                        }
                        catch (Exception ex)
                        {
                            try { ob.Despawn(); }
                            catch
                            {
                                ActiveObjects.Remove(ob);
                                ob.Activated = false;
                            }
                           
                            Log($"处理地图元素时时发生异常：【{ob.Name}-{ob.Race}】");
                            Log(ex);
                            ErrorLogs.Enqueue(ex.StackTrace + Environment.NewLine);
                        }
                    }

                    if (Now >= nextCount)
                    {
                        if (Now >= DBTime && !Saving && (Players.Count > 0 || DataChanged || Session.SystemDataDirty))
                        {
                            DBTime = Time.Now + Config.DBSaveDelay;
                            saveTime = Time.Now;

                            Save();
                            DataChanged = false;

                            SaveDelay = (Time.Now - saveTime).Ticks / TimeSpan.TicksPerMillisecond;
                        }

                        ProcessObjectCount = count;
                        LoopCount = loopCount;
                        ConDelay = conDelay;

                        count = 0;
                        loopCount = 0;
                        conDelay = 0;

                        DownloadSpeed = TotalBytesReceived - previousTotalReceived;
                        UploadSpeed = TotalBytesSent - previousTotalSent;

                        previousTotalReceived = TotalBytesReceived;
                        previousTotalSent = TotalBytesSent;

                        if (Now >= UserCountTime)
                        {
                            UserCountTime = Now.AddMinutes(5);

                            Dictionary<string, int> a = new();
                            foreach (var player in SEnvir.Players)
                            {
                                if (player.Character?.Account == null) continue;
                                if (player.Character.Account.EMailAddress == SEnvir.SuperAdmin) continue;
                                // 假人账号没有设备指纹（LastSum 为 null），字典不接受 null 键，直接跳过
                                if (string.IsNullOrEmpty(player.Character.Account.LastSum)) continue;

                                if (!a.ContainsKey(player.Character.Account.LastSum))
                                    a.Add(player.Character.Account.LastSum, 0);
                            }

                            foreach (SConnection conn in Connections)
                            {
                                if (conn == null || !conn.Connected || conn.Disconnecting) continue;

                                if ((conn.Account?.Identify ?? AccountIdentity.Normal) != AccountIdentity.Normal)
                                    conn.ReceiveChat(string.Format(conn.Language.OnlineCount, Players.Count(x => x != null && x.Connection != null && x.Connection.Stage == GameStage.Game), Connections.Count(x => x.Stage == GameStage.Observer), a.Count), MessageType.Hint);

                                switch (conn.Stage)
                                {
                                    case GameStage.Game:
                                        // 3.0.0.45：Stage 与 Player 可能不同步（旁观流程的历史坑），原来这里直接 NRE。
                                        if (conn.Player?.Character?.Observable == true && conn.Observers.Count > 0)
                                            conn.ReceiveChat(string.Format(conn.Language.ObserverCount, conn.Observers.Count), MessageType.Hint);
                                        break;
                                    case GameStage.Observer:
                                        if (conn.Observed != null)
                                            conn.ReceiveChat(string.Format(conn.Language.ObserverCount, conn.Observed.Observers.Count), MessageType.Hint);
                                        break;
                                }
                            }
                        }

                        try { CalculateLights(); }
                        catch (Exception ex) { Log(ex); }

                        try { CheckGuildWars(); }
                        catch (Exception ex) { Log(ex); }

                        foreach (KeyValuePair<MapInfo, Map> pair in Maps)
                        {
                            try { pair.Value.Process(); }
                            catch (Exception ex) { Log(ex); }

                        }

                        foreach (SpawnInfo spawn in Spawns)
                        {
                            try { spawn.DoSpawn(false); }
                            catch (Exception ex) { Log(ex); }
                        }

                        for (int i = ConquestWars.Count - 1; i >= 0; i--)
                        {
                            try { ConquestWars[i].Process(); }
                            catch (Exception ex) { Log(ex); }
                        }

                        while (!WebCommandQueue.IsEmpty)
                        {
                            WebCommand? webCommand;
                            if (!WebCommandQueue.TryDequeue(out webCommand) || webCommand == null) continue;

                            switch (webCommand.Command)
                            {
                                case CommandType.None:
                                    break;
                                case CommandType.Activation:
                                    webCommand.Account.Activated = true;
                                    webCommand.Account.ActivationKey = string.Empty;
                                    break;
                                case CommandType.PasswordReset:
                                    string password = Functions.RandomString(Random, 10);

                                    webCommand.Account.Password = CreateHash(password);
                                    webCommand.Account.ResetKey = string.Empty;
                                    webCommand.Account.WrongPasswordCount = 0;
                                    SendResetPasswordEmail(webCommand.Account, password);
                                    break;
                                case CommandType.AccountDelete:
                                    if (webCommand.Account.Activated) continue;

                                    webCommand.Account.Delete();
                                    break;
                                case CommandType.SpawnMonster:
                                    webCommand.Success = WebSpawnMonster(webCommand);
                                    webCommand.Completed = true;
                                    break;
                                case CommandType.KillMapMonsters:
                                    webCommand.Success = WebKillMapMonsters(webCommand);
                                    webCommand.Completed = true;
                                    break;
                                case CommandType.RespawnSave:
                                    webCommand.Success = WebRespawnSave(webCommand);
                                    webCommand.Completed = true;
                                    break;
                                case CommandType.RespawnDelete:
                                    webCommand.Success = WebRespawnDelete(webCommand);
                                    webCommand.Completed = true;
                                    break;
                                case CommandType.LevelUpPlayer:
                                    webCommand.Success = WebLevelUpPlayer(webCommand);
                                    webCommand.Completed = true;
                                    break;
                                case CommandType.Invoke:
                                    try
                                    {
                                        webCommand.Invoke?.Invoke();
                                        webCommand.Success = true;
                                    }
                                    catch (Exception ex)
                                    {
                                        webCommand.Success = false;
                                        webCommand.Result = ex.Message;
                                        Log($"[Admin] 主线程写操作异常：{ex.Message}");
                                    }
                                    finally
                                    {
                                        webCommand.Completed = true;
                                    }
                                    break;
                            }

                            DataChanged = true;
                        }

                        if (Config.ProcessGameGold)
                        {
                            try { ProcessGameGold(); }
                            catch (Exception ex) { Log(ex); }

                            DataChanged = true;
                        }

                        if (_webHookScheduler.TryTick(Now))
                        {
                            // 只上报真正在游戏中的连接数，避免把残留对象算进对外在线人数
                            var whCount = Players.Count(x => x != null && x.Connection != null && x.Connection.Stage == GameStage.Game);
                            _ = WebHookSender.SendOnlineCountPeriodicAsync(whCount);
                            var whEvents = _thresholdMonitor.Sample(whCount);
                            foreach (var whEv in whEvents)
                                _ = WebHookSender.SendThresholdEventAsync(whEv.IsHigh, whEv.CurrentCount, whEv.Threshold, whEv.Direction);
                        }

                        nextCount = Now.AddSeconds(1);

                        if (nextCount.Day != Now.Day)
                        {
                            foreach (GuildInfo guild in GuildInfoList.Binding)
                            {
                                guild.DailyContribution = 0;
                                guild.DailyGrowth = 0;

                                foreach (GuildMemberInfo member in guild.Members)
                                {
                                    try
                                    {
                                        member.DailyContribution = 0;
                                        if (member.Account?.Connection?.Player == null) continue;

                                        member.Account.Connection.Enqueue(new S.GuildDayReset { ObserverPacket = false });
                                    }
                                    catch (Exception ex) { Log(ex); }

                                }
                            }

                            GC.Collect(2, GCCollectionMode.Optimized);
                            DataChanged = true;
                        }

                        try
                        {
                            foreach (CastleInfo info in CastleInfoList.Binding)
                            {
                                if (nextCount.TimeOfDay < info.StartTime) continue;
                                if (Now.TimeOfDay > info.StartTime) continue;

                                try { StartConquest(info, false); }
                                catch (Exception ex) { Log(ex); }
                            }
                        }
                        catch (Exception ex) { Log(ex); }
                    }

                    AutoClearUserDatas();

                    if (Time.Now < loopTime)
                        Thread.Sleep(1);
                }
                catch (Exception ex)
                {
                    // 3.0.0.45：单轮 tick 异常不再终止服务器。
                    // 原来这里 Session = null + Sleep(3000) + break，等于任何一个漏网空指针都把整台服停掉、
                    // 全员掉线并要人工重启（历史上 StopGame 的 NRE 就是这样把服打挂的）。
                    // 改成：记日志 + 2ms 退避（防异常风暴打满 CPU）+ 继续跑下一轮。
                    // Session 也不再置 null，否则后续所有落库路径会因 null 判断静默失效、整服不再存档。
                    Log(ex);
                    ErrorLogs.Enqueue(ex.StackTrace + Environment.NewLine);

                    Thread.Sleep(2);
                    continue;
                }
            }

            StopWebServer();
            StopNetwork();

            while (Saving) Thread.Sleep(1);
            if (Session != null)
                Session.BackUpDelay = 0;
            Save();
            while (Saving) Thread.Sleep(1);

            StopEnvir();
        }
        
        private static void Save()
        {
            if (Session == null) return;
            if (Saving) return;

            Saving = true;

            Thread saveThread = new Thread(() =>
            {
                try
                {
                    lock (SaveLock)
                    {
                        Session.Save(false);

                        HandledPayments.AddRange(PaymentList);

                        CommitChanges(Session);
                    }
                }
                catch (Exception ex)
                {
                    Log(ex);
                    Saving = false;
                }
            }) { IsBackground = true };
            saveThread.Start();
        }
        private static void CommitChanges(object data)
        {
            Session session = (Session)data;
            session.Commit();

            foreach (IPNMessage message in HandledPayments)
            {
                if (message.Duplicate)
                {
                    File.Delete(message.FileName);
                    continue;
                }

                if (!Directory.Exists(CompletePath))
                    Directory.CreateDirectory(CompletePath);

                File.Move(message.FileName, CompletePath + Path.GetFileName(message.FileName) + ".txt");
                PaymentList.Remove(message);
            }
            HandledPayments.Clear();


            Saving = false;
        }
        private static void WriteLogsLoop()
        {
            DateTime NextLogTime = Now.AddSeconds(10);

            while (Started)
            {
                if (Now < NextLogTime)
                {
                    Thread.Sleep(1);
                    continue;
                }

                WriteLogs();

                NextLogTime = Now.AddSeconds(10);
            }
        }
        // 2.2.7：数据库备份轮转，只保留最近 N 份，避免 ./datas/Backup 无限膨胀
        private static DateTime NextDbPruneTime = DateTime.MinValue;
        // 3.0.0.45：3 份只覆盖 30 分钟。若存档被写坏且发现得晚，三份备份全是坏档，抢救窗口过短。
        // 12 份 = 约 2 小时。
        private const int KeepDbBackups = 12;

        private static void PruneDbBackups()
        {
            if (Now < NextDbPruneTime) return;
            NextDbPruneTime = Now.AddMinutes(10);

            PruneBackupDir(Path.Combine(".", "datas", "Backup", "System"), KeepDbBackups);
            PruneBackupDir(Path.Combine(".", "datas", "Backup", "Users"), KeepDbBackups);
        }

        private static void PruneBackupDir(string dir, int keep)
        {
            try
            {
                DirectoryInfo di = new DirectoryInfo(dir);
                if (!di.Exists) return;

                FileInfo[] files = di.GetFiles("*.db");
                if (files.Length <= keep) return;

                Array.Sort(files, delegate (FileInfo a, FileInfo b) { return b.LastWriteTimeUtc.CompareTo(a.LastWriteTimeUtc); });

                for (int i = keep; i < files.Length; i++)
                {
                    try
                    {
                        files[i].Delete();
                        Log($"[备份轮转] 已清理旧备份 {files[i].Name}");
                    }
                    catch (Exception delEx)
                    {
                        Log($"[备份轮转] 删除失败 {files[i].Name} :: {delEx.GetType().Name} {delEx.Message}");
                    }
                }
            }
            catch (Exception ex)
            {
                Log($"[备份轮转] 目录处理异常 {dir} :: {ex.GetType().Name} {ex.Message}");
            }
        }

        private static void WriteLogs()
        {
            PruneDbBackups();

            string error;
            while (ErrorLogs.TryDequeue(out error))
                File.AppendAllText(@"./datas/Errors.txt", error);

            List<string> lines = new List<string>();
            while (!Logs.IsEmpty)
            {
                string line;
                if (!Logs.TryDequeue(out line)) continue;
                lines.Add(line);
            }

            File.AppendAllLines("./datas/Logs.txt", lines);

            lines.Clear();

            while (!ChatLogs.IsEmpty)
            {
                string line;
                if (!ChatLogs.TryDequeue(out line)) continue;
                lines.Add(line);
            }

            File.AppendAllLines("./datas/Chat Logs.txt", lines);

            lines.Clear();
            
            /*
            while (!GamePlayLogs.IsEmpty)
            {
                if (!GamePlayLogs.TryDequeue(out string line)) continue;
                lines.Add(line);
            }

            File.AppendAllLines(@".\Game Play.txt", lines);
            */

            lines.Clear();
        }
        private static void ProcessGameGold()
        {
            while (!Messages.IsEmpty)
            {
                IPNMessage message;

                if (!Messages.TryDequeue(out message) || message == null) return;

                PaymentList.Add(message);

                if (!message.Verified)
                {
                    Log("无效的 PAYPAL 交易 " + message.Message);
                    continue;
                }

                //Add message to another list for file moving

                string[] data = message.Message.Split('&');

                Dictionary<string, string> values = new Dictionary<string, string>();

                for (int i = 0; i < data.Length; i++)
                {
                    string[] keypair = data[i].Split('=');

                    values[keypair[0]] = keypair.Length > 1 ? keypair[1] : null;
                }

                bool error = false;
                string tempString, paymentStatus, transactionID;
                decimal tempDecimal;
                int tempInt;

                if (!values.TryGetValue("payment_status", out paymentStatus))
                    error = true;

                if (!values.TryGetValue("txn_id", out transactionID))
                    error = true;


                //Check that Txn_id has not been used
                for (int i = 0; i < GameGoldPaymentList.Count; i++)
                {
                    if (GameGoldPaymentList[i].TransactionID != transactionID) continue;
                    if (GameGoldPaymentList[i].Status != paymentStatus) continue;


                    Log(string.Format("[重复交易] ID:{0} Status:{1}.", transactionID, paymentStatus));
                    message.Duplicate = true;
                    return;
                }

                GameGoldPayment payment = GameGoldPaymentList.CreateNewObject();
                payment.RawMessage = message.Message;
                payment.Error = error;

                if (values.TryGetValue("payment_date", out tempString))
                    payment.PaymentDate = HttpUtility.UrlDecode(tempString);

                if (values.TryGetValue("receiver_email", out tempString))
                    payment.Receiver_EMail = HttpUtility.UrlDecode(tempString);
                else
                    payment.Error = true;

                if (values.TryGetValue("mc_fee", out tempString) && decimal.TryParse(tempString, out tempDecimal))
                    payment.Fee = tempDecimal;
                else
                    payment.Error = true;

                if (values.TryGetValue("mc_gross", out tempString) && decimal.TryParse(tempString, out tempDecimal))
                    payment.Price = tempDecimal;
                else
                    payment.Error = true;

                if (values.TryGetValue("custom", out tempString))
                    payment.CharacterName = tempString;
                else
                    payment.Error = true;

                if (values.TryGetValue("mc_currency", out tempString))
                    payment.Currency = tempString;
                else
                    payment.Error = true;

                if (values.TryGetValue("txn_type", out tempString))
                    payment.TransactionType = tempString;
                else
                    payment.Error = true;

                if (values.TryGetValue("payer_email", out tempString))
                    payment.Payer_EMail = HttpUtility.UrlDecode(tempString);

                if (values.TryGetValue("payer_id", out tempString))
                    payment.Payer_ID = tempString;

                payment.Status = paymentStatus;
                payment.TransactionID = transactionID;
                //Check if Paymentstats == completed
                switch (payment.Status)
                {
                    case "Completed":
                        break;
                }
                if (payment.Status != Completed) continue;

                //check that receiver_email is my primary paypal email
                if (string.Compare(payment.Receiver_EMail, Config.ReceiverEMail, StringComparison.OrdinalIgnoreCase) != 0)
                    payment.Error = true;

                //check that paymentamount/current are correct
                if (payment.Currency != Currency)
                    payment.Error = true;

                if (GoldTable.TryGetValue(payment.Price, out tempInt))
                    payment.GameGoldAmount = tempInt;
                else
                    payment.Error = true;

                CharacterInfo character = GetCharacter(payment.CharacterName);

                if (character == null || payment.Error)
                {
                    Log(string.Format("[交易错误] ID:{0} Status:{1}, Amount{2}.", transactionID, paymentStatus, payment.Price));
                    continue;
                }

                payment.Account = character.Account;
                payment.Account.GameGold += payment.GameGoldAmount;
                character.Account.Connection.ReceiveChat(string.Format(character.Account.Connection.Language.PaymentComplete, payment.GameGoldAmount), MessageType.System);
                character.Player.Enqueue(new S.GameGoldChanged { GameGold = payment.Account.GameGold });

                AccountInfo referral = payment.Account.Referral;

                if (referral != null)
                {
                    referral.HuntGold += payment.GameGoldAmount / 10;

                    if (referral.Connection != null)
                    {
                        referral.Connection.ReceiveChat(string.Format(referral.Connection.Language.ReferralPaymentComplete, payment.GameGoldAmount / 10), MessageType.System);

                        if (referral.Connection.Stage == GameStage.Game)
                            referral.Connection.Player.Enqueue(new S.HuntGoldChanged { HuntGold = referral.GameGold });
                    }
                }

                Log(string.Format("[游戏币购买] Character: {0}, Amount: {1}.", character.CharacterName, payment.GameGoldAmount));
            }
        }

        public static void CheckGuildWars()
        {
            TimeSpan change = Now - LastWarTime;
            LastWarTime = Now;

            for (int i = GuildWarInfoList.Count - 1; i >= 0; i--)
            {
                GuildWarInfo warInfo = GuildWarInfoList[i];

                warInfo.Duration -= change;

                if (warInfo.Duration > TimeSpan.Zero) continue;

                // 3.0.0.45：成员离线时 Account.Connection 为 null，停在选人界面时 Player 为 null。
                // 原来三重全不判空，公会战结束那一刻只要公会里有一个不在线的人就空指针。
                string guildName1 = warInfo.Guild1?.GuildName;
                string guildName2 = warInfo.Guild2?.GuildName;

                if (warInfo.Guild1 != null)
                    foreach (GuildMemberInfo member in warInfo.Guild1.Members)
                        member?.Account?.Connection?.Player?.Enqueue(new S.GuildWarFinished { GuildName = guildName2 });

                if (warInfo.Guild2 != null)
                    foreach (GuildMemberInfo member in warInfo.Guild2.Members)
                        member?.Account?.Connection?.Player?.Enqueue(new S.GuildWarFinished { GuildName = guildName1 });

                warInfo.Guild1 = null;
                warInfo.Guild2 = null;

                warInfo.Delete();
            }

        }
        public static void CalculateLights()
        {
            DayTime = Math.Max(0.05F, Math.Abs((float)Math.Round(((Now.TimeOfDay.TotalMinutes * Config.DayCycleCount) % 1440) / 1440F * 2 - 1, 2))); //12 hour rotation
        }
        public static void StartConquest(CastleInfo info, bool forced)
        {
            List<GuildInfo> participants = new List<GuildInfo>();

            if (!forced)
            {
                foreach (UserConquest conquest in UserConquestList.Binding)
                {
                    if (conquest.Castle != info) continue;
                    if (conquest.WarDate > Now.Date) continue;

                    participants.Add(conquest.Guild);
                }
                
                if (participants.Count == 0) return;

                foreach (GuildInfo guild in GuildInfoList.Binding)
                {
                    if (guild.Castle != info) continue;

                    participants.Add(guild);
                }

            }

            ConquestWar War = new ConquestWar
            {
                Castle = info,
                Participants = participants,
                EndTime = Now + info.Duration,
                StartTime = Now.Date + info.StartTime,
            };

            War.StartWar();
        }
        public static void StartConquest(CastleInfo info, List<GuildInfo> participants)
        {

            ConquestWar War = new ConquestWar
            {
                Castle = info,
                Participants = participants,
                EndTime = Now + TimeSpan.FromMinutes(15),
                StartTime = Now.Date + info.StartTime,
            };

            War.StartWar();
        }


        public static UserItem CreateFreshItem(UserItem item)
        {
            UserItem freshItem = UserItemList.CreateNewObject();

            freshItem.Colour = item.Colour;

            freshItem.Info = item.Info;
            freshItem.CurrentDurability = item.CurrentDurability;
            freshItem.MaxDurability = item.MaxDurability;

            freshItem.Flags = item.Flags;

            freshItem.ExpireTime = item.ExpireTime;

            foreach (UserItemStat stat in item.AddedStats)
                freshItem.AddStat(stat.Stat, stat.Amount, stat.StatSource);
            freshItem.StatsChanged();

            return freshItem;
        }
        public static UserItem CreateOldItem(UserItem item, decimal rate)
        {
            UserItem freshItem = UserItemList.CreateNewObject();

            freshItem.Colour = item.Colour;
            freshItem.Info = item.Info;


            int max_dura = (int)(rate * item.CurrentDurability);


            if (Random.Next(100) <= 70)
                freshItem.CurrentDurability = max_dura / 2 + Random.Next(max_dura / 2);
            else
                freshItem.CurrentDurability = Random.Next(max_dura);

            if (freshItem.CurrentDurability <= 0) freshItem.CurrentDurability = 1;


            freshItem.MaxDurability = item.MaxDurability;

            freshItem.Flags = item.Flags;

            freshItem.ExpireTime = item.ExpireTime;

            foreach (UserItemStat stat in item.AddedStats)
                freshItem.AddStat(stat.Stat, stat.Amount, stat.StatSource);
            freshItem.StatsChanged();

            return freshItem;
        }
        public static UserItem CreateOldItem(ItemInfo info, decimal rate)
        {
            UserItem item = UserItemList.CreateNewObject();

            item.Colour = Color.FromArgb(Random.Next(256), Random.Next(256), Random.Next(256));

            item.Info = info;
            int max_dura = (int)(rate * info.Durability);

            if (Random.Next(100) <= 70)
                item.CurrentDurability = max_dura / 2 + Random.Next(max_dura / 2);
            else
                item.CurrentDurability = Random.Next(max_dura);

            if (item.CurrentDurability <= 0) item.CurrentDurability = 1;

            item.MaxDurability = info.Durability;

            return item;
        }
        public static UserItem CreateOldItem(ItemCheck check, decimal rate)
        {
            UserItem item = check.Item != null ? CreateOldItem(check.Item, rate) : CreateOldItem(check.Info, rate);

            item.Flags = check.Flags;
            item.ExpireTime = check.ExpireTime;

            if (item.Info.Effect == ItemEffect.Gold || item.Info.Effect == ItemEffect.Experience)
                item.Count = check.Count;
            else
                item.Count = Math.Min(check.Info.StackSize, check.Count);

            check.Count -= item.Count;

            return item;
        }
        public static UserItem CreateFreshItem(ItemCheck check)
        {
            UserItem item = check.Item != null ? CreateFreshItem(check.Item) : CreateFreshItem(check.Info);
            
            item.Flags = check.Flags;
            item.ExpireTime = check.ExpireTime;

            if (item.Info.Effect == ItemEffect.Gold || item.Info.Effect == ItemEffect.Experience)
                item.Count = check.Count;
            else
                item.Count = Math.Min(check.Info.StackSize, check.Count);
            
            check.Count -= item.Count;

            return item;
        }
        public static UserItem CreateFreshItem(ItemInfo info)
        {
            UserItem item = UserItemList.CreateNewObject();

            item.Colour = Color.FromArgb(Random.Next(256), Random.Next(256), Random.Next(256));

            item.Info = info;
            item.CurrentDurability = info.Durability;
            item.MaxDurability = info.Durability;
            
            return item;
        }
        public static UserItem CreateDropItem(ItemCheck check, int chance = -1)
        {
            UserItem item = CreateDropItem(check.Info, chance);

            item.Flags = check.Flags;
            item.ExpireTime = check.ExpireTime;

            if (item.Info.Effect == ItemEffect.Gold || item.Info.Effect == ItemEffect.Experience)
                item.Count = check.Count;
            else
                item.Count = Math.Min(check.Info.StackSize, check.Count);

            check.Count -= item.Count;

            return item;
        }
        /// <param name="chance">-1=使用后台“极品属性”里配置的总概率；0=这件装备不出极品；大于0=强制用这个分母</param>
        public static UserItem CreateDropItem(ItemInfo info, int chance = -1)
        {
            UserItem item = UserItemList.CreateNewObject();

            item.Info = info;
            item.MaxDurability = info.Durability;

            item.Colour = Color.FromArgb(Random.Next(256), Random.Next(256), Random.Next(256));

            // 极品词条：概率与词条内容全部来自后台“极品属性”页（datas/QualityRules.json），改动即时生效
            if (ItemQuality.ShouldUpgrade(info, chance, out _))
            {
                ItemQuality.Apply(item);

                item.StatsChanged();
            }

            switch (info.ItemType)
            {
                case ItemType.Weapon:
                case ItemType.Shield:
                case ItemType.Armour:
                case ItemType.Helmet:
                case ItemType.Necklace:
                case ItemType.Bracelet:
                case ItemType.Ring:
                case ItemType.Shoes:
                    item.CurrentDurability = Math.Min(Random.Next(info.Durability) + 1000, item.MaxDurability);
                    break;
                case ItemType.Meat:
                    item.CurrentDurability = Random.Next(info.Durability * 2) + 2000;
                    break;
                case ItemType.Ore:
                    item.CurrentDurability = Random.Next(info.Durability) + 3000;
                    break;
                case ItemType.Book:
                    // 技能书不做"页面残缺"：掉落一律满耐久，避免 5~100 随机耐久导致
                    // 使用时按耐久掷骰失败（提示"没有包含你缺少的页面"，玩家根本无法学书）
                    item.CurrentDurability = info.Durability;
                    break;
                default:
                    item.CurrentDurability = info.Durability;
                    break;
            }


            return item;
        }
        public static ItemInfo GetItemInfo(string name)
        {
            for (int i = 0; i < ItemInfoList.Count; i++)
                if (string.Compare(ItemInfoList[i].ItemName.Replace(" ", ""), name, StringComparison.OrdinalIgnoreCase) == 0)
                    return ItemInfoList[i];

            return null;
        }


        public static MonsterInfo GetMonsterInfo(Dictionary<MonsterInfo, int> list)
        {
            int total = 0;

            foreach (KeyValuePair<MonsterInfo, int> pair in list)
                total += pair.Value;
            
            int value = Random.Next(total);

            foreach (KeyValuePair<MonsterInfo, int> pair in list)
            {
                value -= pair.Value;

                if (value >= 0) continue;

                return pair.Key;
            }


            return null;
        }


        public static void UpgradeWeapon(UserItem item)
        {
            if (Random.Next(5) == 0)
            {
                int value = 1;

                if (Random.Next(50) == 0)
                    value += 1;

                if (Random.Next(250) == 0)
                    value += 1;

                item.AddStat(Stat.MaxDC, value, StatSource.Added);
            }

            if (Random.Next(5) == 0)
            {
                int value = 1;

                if (Random.Next(50) == 0)
                    value += 1;

                if (Random.Next(250) == 0)
                    value += 1;

                //No perticular Magic Power
                if (item.Info.Stats[Stat.MinMC] == 0 && item.Info.Stats[Stat.MaxMC] == 0 && item.Info.Stats[Stat.MinSC] == 0 && item.Info.Stats[Stat.MaxSC] == 0)
                {
                    item.AddStat(Stat.MaxMC, value, StatSource.Added);
                    item.AddStat(Stat.MaxSC, value, StatSource.Added);
                }


                if (item.Info.Stats[Stat.MinMC] > 0 || item.Info.Stats[Stat.MaxMC] > 0)
                    item.AddStat(Stat.MaxMC, value, StatSource.Added);

                if (item.Info.Stats[Stat.MinSC] > 0 || item.Info.Stats[Stat.MaxSC] > 0)
                    item.AddStat(Stat.MaxSC, value, StatSource.Added);

            }

            if (Random.Next(5) == 0)
            {
                int value = 1;

                if (Random.Next(250) == 0)
                    value += 1;

                if (Random.Next(1250) == 0)
                    value += 1;

                item.AddStat(Stat.Accuracy, value, StatSource.Added);
            }

            List<Stat> Elements = new List<Stat>
            {
                Stat.FireAttack, Stat.IceAttack, Stat.LightningAttack, Stat.WindAttack,
                Stat.HolyAttack, Stat.DarkAttack,
                Stat.PhantomAttack,
            };


            if (Random.Next(3) == 0)
            {
                int value = 1;

                if (Random.Next(5) == 0)
                    value += 1;

                if (Random.Next(25) == 0)
                    value += 1;

                item.AddStat(Elements[Random.Next(Elements.Count)], value, StatSource.Added);
            }
        }
        public static void UpgradeShield(UserItem item)
        {
            if (Random.Next(10) == 0)
            {
                int value = 1;

                if (Random.Next(50) == 0)
                    value += 1;

                if (Random.Next(250) == 0)
                    value += 1;

                item.AddStat(Stat.DCPercent, value, StatSource.Added);
            }

            if (Random.Next(10) == 0)
            {
                int value = 1;

                if (Random.Next(50) == 0)
                    value += 1;

                if (Random.Next(250) == 0)
                    value += 1;

                item.AddStat(Stat.MCPercent, value, StatSource.Added);
                item.AddStat(Stat.SCPercent, value, StatSource.Added);

            }

            if (Random.Next(10) == 0)
            {
                int value = 1;

                if (Random.Next(50) == 0)
                    value += 1;

                if (Random.Next(250) == 0)
                    value += 1;

                item.AddStat(Stat.BlockChance, value, StatSource.Added);
            }

            if (Random.Next(10) == 0)
            {
                int value = 1;

                if (Random.Next(50) == 0)
                    value += 1;

                if (Random.Next(250) == 0)
                    value += 1;
                
                item.AddStat(Stat.EvasionChance, value, StatSource.Added);
            }

            if (Random.Next(10) == 0)
            {
                int value = 1;

                if (Random.Next(50) == 0)
                    value += 1;

                if (Random.Next(250) == 0)
                    value += 1;
                
                item.AddStat(Stat.PoisonResistance, value, StatSource.Added);
            }

            List<Stat> Elements = new List<Stat>
            {
                Stat.FireResistance, Stat.IceResistance, Stat.LightningResistance, Stat.WindResistance,
                Stat.HolyResistance, Stat.DarkResistance,
                Stat.PhantomResistance, Stat.PhysicalResistance,
            };

            if (Random.Next(10) == 0)
            {
                Stat element = Elements[Random.Next(Elements.Count)];

                Elements.Remove(element);

                item.AddStat(element, 2, StatSource.Added);

                if (Random.Next(2) == 0)
                {
                    element = Elements[Random.Next(Elements.Count)];

                    Elements.Remove(element);

                    item.AddStat(element, -2, StatSource.Added);
                }

                if (Random.Next(45) == 0)
                {
                    element = Elements[Random.Next(Elements.Count)];

                    Elements.Remove(element);

                    item.AddStat(element, 2, StatSource.Added);

                    if (Random.Next(2) == 0)
                    {
                        element = Elements[Random.Next(Elements.Count)];

                        Elements.Remove(element);

                        item.AddStat(element, -2, StatSource.Added);
                    }

                    if (Random.Next(60) == 0)
                    {
                        element = Elements[Random.Next(Elements.Count)];

                        Elements.Remove(element);

                        item.AddStat(element, 2, StatSource.Added);

                        if (Random.Next(2) == 0)
                        {
                            element = Elements[Random.Next(Elements.Count)];

                            Elements.Remove(element);

                            item.AddStat(element, -2, StatSource.Added);
                        }

                    }
                    else if (Random.Next(60) == 0)
                    {
                        element = Elements[Random.Next(Elements.Count)];

                        Elements.Remove(element);

                        item.AddStat(element, -2, StatSource.Added);
                    }
                }
                else if (Random.Next(45) == 0)
                {
                    element = Elements[Random.Next(Elements.Count)];

                    Elements.Remove(element);

                    item.AddStat(element, -2, StatSource.Added);
                }
            }
            else if (Random.Next(10) == 0)
            {
                Stat element = Elements[Random.Next(Elements.Count)];

                Elements.Remove(element);

                item.AddStat(element, -2, StatSource.Added);
            }
        }
        public static void UpgradeArmour(UserItem item)
        {
            if (Random.Next(2) == 0)
            {
                int value = 1;

                if (Random.Next(15) == 0)
                    value += 1;

                if (Random.Next(150) == 0)
                    value += 1;

                item.AddStat(Stat.MaxAC, value, StatSource.Added);
            }

            if (Random.Next(2) == 0)
            {
                int value = 1;

                if (Random.Next(15) == 0)
                    value += 1;

                if (Random.Next(150) == 0)
                    value += 1;

                item.AddStat(Stat.MaxMR, value, StatSource.Added);
            }

            List<Stat> Elements = new List<Stat>
            {
                Stat.FireResistance, Stat.IceResistance, Stat.LightningResistance, Stat.WindResistance,
                Stat.HolyResistance, Stat.DarkResistance,
                Stat.PhantomResistance, Stat.PhysicalResistance,
            };
            
            if (Random.Next(10) == 0)
            {
                Stat element = Elements[Random.Next(Elements.Count)];

                Elements.Remove(element);

                item.AddStat(element, 2, StatSource.Added);

                if (Random.Next(2) == 0)
                {
                    element = Elements[Random.Next(Elements.Count)];

                    Elements.Remove(element);

                    item.AddStat(element, -2, StatSource.Added);
                }

                if (Random.Next(45) == 0)
                {
                    element = Elements[Random.Next(Elements.Count)];

                    Elements.Remove(element);

                    item.AddStat(element, 2, StatSource.Added);

                    if (Random.Next(2) == 0)
                    {
                        element = Elements[Random.Next(Elements.Count)];

                        Elements.Remove(element);

                        item.AddStat(element, -2, StatSource.Added);
                    }

                    if (Random.Next(60) == 0)
                    {
                        element = Elements[Random.Next(Elements.Count)];

                        Elements.Remove(element);

                        item.AddStat(element, 2, StatSource.Added);

                        if (Random.Next(2) == 0)
                        {
                            element = Elements[Random.Next(Elements.Count)];

                            Elements.Remove(element);

                            item.AddStat(element, -2, StatSource.Added);
                        }

                    }
                    else if (Random.Next(60) == 0)
                    {
                        element = Elements[Random.Next(Elements.Count)];

                        Elements.Remove(element);

                        item.AddStat(element, -2, StatSource.Added);
                    }
                }
                else if (Random.Next(45) == 0)
                {
                    element = Elements[Random.Next(Elements.Count)];

                    Elements.Remove(element);

                    item.AddStat(element, -2, StatSource.Added);
                }
            }
            else if (Random.Next(10) == 0)
            {
                Stat element = Elements[Random.Next(Elements.Count)];

                Elements.Remove(element);

                item.AddStat(element, -2, StatSource.Added);
            }
        }
        public static void UpgradeHelmet(UserItem item)
        {
            if (Random.Next(5) == 0)
            {
                int value = 1;

                if (Random.Next(25) == 0)
                    value += 1;

                if (Random.Next(250) == 0)
                    value += 1;

                item.AddStat(Stat.MaxAC, value, StatSource.Added);
            }

            if (Random.Next(5) == 0)
            {
                int value = 1;

                if (Random.Next(25) == 0)
                    value += 1;

                if (Random.Next(250) == 0)
                    value += 1;

                item.AddStat(Stat.MaxMR, value, StatSource.Added);
            }


            List<Stat> Elements = new List<Stat>
            {
                Stat.FireResistance, Stat.IceResistance, Stat.LightningResistance, Stat.WindResistance,
                Stat.HolyResistance, Stat.DarkResistance,
                Stat.PhantomResistance, Stat.PhysicalResistance,
            };
            if (Random.Next(10) == 0)
            {
                Stat element = Elements[Random.Next(Elements.Count)];

                Elements.Remove(element);

                item.AddStat(element, 1, StatSource.Added);

                if (Random.Next(2) == 0)
                {
                    element = Elements[Random.Next(Elements.Count)];

                    Elements.Remove(element);

                    item.AddStat(element, -1, StatSource.Added);
                }

                if (Random.Next(45) == 0)
                {
                    element = Elements[Random.Next(Elements.Count)];

                    Elements.Remove(element);

                    item.AddStat(element, 1, StatSource.Added);

                    if (Random.Next(2) == 0)
                    {
                        element = Elements[Random.Next(Elements.Count)];

                        Elements.Remove(element);

                        item.AddStat(element, -1, StatSource.Added);
                    }

                    if (Random.Next(60) == 0)
                    {
                        element = Elements[Random.Next(Elements.Count)];

                        Elements.Remove(element);

                        item.AddStat(element, 1, StatSource.Added);

                        if (Random.Next(2) == 0)
                        {
                            element = Elements[Random.Next(Elements.Count)];

                            Elements.Remove(element);

                            item.AddStat(element, -1, StatSource.Added);
                        }

                    }
                    else if (Random.Next(60) == 0)
                    {
                        element = Elements[Random.Next(Elements.Count)];

                        Elements.Remove(element);

                        item.AddStat(element, -1, StatSource.Added);
                    }
                }
                else if (Random.Next(45) == 0)
                {
                    element = Elements[Random.Next(Elements.Count)];

                    Elements.Remove(element);

                    item.AddStat(element, -1, StatSource.Added);
                }
            }
            else if (Random.Next(10) == 0)
            {
                Stat element = Elements[Random.Next(Elements.Count)];

                Elements.Remove(element);

                item.AddStat(element, -1, StatSource.Added);
            }
        }
        public static void UpgradeNecklace(UserItem item)
        {
            if (Random.Next(5) == 0)
            {
                int value = 1;

                if (Random.Next(25) == 0)
                    value += 1;

                if (Random.Next(250) == 0)
                    value += 1;

                item.AddStat(Stat.MaxDC, value, StatSource.Added);
            }


            if (Random.Next(5) == 0)
            {
                int value = 1;

                if (Random.Next(25) == 0)
                    value += 1;

                if (Random.Next(250) == 0)
                    value += 1;

                //No perticular Magic Power
                if (item.Info.Stats[Stat.MinMC] == 0 && item.Info.Stats[Stat.MaxMC] == 0 && item.Info.Stats[Stat.MinSC] == 0 && item.Info.Stats[Stat.MaxSC] == 0)
                {
                    item.AddStat(Stat.MaxMC, value, StatSource.Added);
                    item.AddStat(Stat.MaxSC, value, StatSource.Added);
                }


                if (item.Info.Stats[Stat.MinMC] > 0 || item.Info.Stats[Stat.MaxMC] > 0)
                    item.AddStat(Stat.MaxMC, value, StatSource.Added);

                if (item.Info.Stats[Stat.MinSC] > 0 || item.Info.Stats[Stat.MaxSC] > 0)
                    item.AddStat(Stat.MaxSC, value, StatSource.Added);
            }
            

            if (Random.Next(5) == 0)
            {
                int value = 1;

                if (Random.Next(25) == 0)
                    value += 1;

                if (Random.Next(250) == 0)
                    value += 1;


                item.AddStat(Stat.Accuracy, value, StatSource.Added);
            }


            if (Random.Next(5) == 0)
            {
                int value = 1;

                if (Random.Next(25) == 0)
                    value += 1;

                if (Random.Next(250) == 0)
                    value += 1;

                item.AddStat(Stat.Agility, value, StatSource.Added);
            }

            List<Stat> Elements = new List<Stat>
            {
                Stat.FireAttack, Stat.IceAttack, Stat.LightningAttack, Stat.WindAttack,
                Stat.HolyAttack, Stat.DarkAttack,
                Stat.PhantomAttack,
            };


            if (Random.Next(3) == 0)
            {
                item.AddStat(Elements[Random.Next(Elements.Count)], 1, StatSource.Added);

                if (Random.Next(5) == 0)
                    item.AddStat(Elements[Random.Next(Elements.Count)], 1, StatSource.Added);

                if (Random.Next(25) == 0)
                    item.AddStat(Elements[Random.Next(Elements.Count)], 1, StatSource.Added);
            }
        }
        public static void UpgradeBracelet(UserItem item)
        {
            if (Random.Next(5) == 0)
            {
                int value = 1;

                if (Random.Next(15) == 0)
                    value += 1;

                if (Random.Next(150) == 0)
                    value += 1;

                item.AddStat(Stat.MaxAC, value, StatSource.Added);
            }

            if (Random.Next(5) == 0)
            {
                int value = 1;

                if (Random.Next(15) == 0)
                    value += 1;

                if (Random.Next(150) == 0)
                    value += 1;

                item.AddStat(Stat.MaxMR, value, StatSource.Added);
            }


            if (Random.Next(5) == 0)
            {
                int value = 1;

                if (Random.Next(25) == 0)
                    value += 1;

                if (Random.Next(250) == 0)
                    value += 1;

                item.AddStat(Stat.MaxDC, value, StatSource.Added);
            }

            if (Random.Next(5) == 0)
            {
                int value = 1;

                if (Random.Next(25) == 0)
                    value += 1;

                if (Random.Next(250) == 0)
                    value += 1;

                //No perticular Magic Power
                if (item.Info.Stats[Stat.MinMC] == 0 && item.Info.Stats[Stat.MaxMC] == 0 && item.Info.Stats[Stat.MinSC] == 0 && item.Info.Stats[Stat.MaxSC] == 0)
                {
                    item.AddStat(Stat.MaxMC, value, StatSource.Added);
                    item.AddStat(Stat.MaxSC, value, StatSource.Added);
                }


                if (item.Info.Stats[Stat.MinMC] > 0 || item.Info.Stats[Stat.MaxMC] > 0)
                    item.AddStat(Stat.MaxMC, value, StatSource.Added);

                if (item.Info.Stats[Stat.MinSC] > 0 || item.Info.Stats[Stat.MaxSC] > 0)
                    item.AddStat(Stat.MaxSC, value, StatSource.Added);
            }

            if (Random.Next(5) == 0)
            {
                int value = 1;

                if (Random.Next(25) == 0)
                    value += 1;

                if (Random.Next(250) == 0)
                    value += 1;

                item.AddStat(Stat.Accuracy, value, StatSource.Added);
            }

            if (Random.Next(5) == 0)
            {
                int value = 1;

                if (Random.Next(25) == 0)
                    value += 1;

                if (Random.Next(250) == 0)
                    value += 1;

                item.AddStat(Stat.Agility, value, StatSource.Added);
            }


            List<Stat> Elements = new List<Stat>
            {
                Stat.FireResistance, Stat.IceResistance, Stat.LightningResistance, Stat.WindResistance,
                Stat.HolyResistance, Stat.DarkResistance,
                Stat.PhantomResistance, Stat.PhysicalResistance,
            };

            if (Random.Next(10) == 0)
            {
                Stat element = Elements[Random.Next(Elements.Count)];

                Elements.Remove(element);

                item.AddStat(element, 1, StatSource.Added);

                if (Random.Next(2) == 0)
                {
                    element = Elements[Random.Next(Elements.Count)];

                    Elements.Remove(element);

                    item.AddStat(element, -1, StatSource.Added);
                }

                if (Random.Next(30) == 0)
                {
                    element = Elements[Random.Next(Elements.Count)];

                    Elements.Remove(element);

                    item.AddStat(element, 1, StatSource.Added);

                    if (Random.Next(2) == 0)
                    {
                        element = Elements[Random.Next(Elements.Count)];

                        Elements.Remove(element);

                        item.AddStat(element, -1, StatSource.Added);
                    }

                    if (Random.Next(40) == 0)
                    {
                        element = Elements[Random.Next(Elements.Count)];

                        Elements.Remove(element);

                        item.AddStat(element, 1, StatSource.Added);

                        if (Random.Next(2) == 0)
                        {
                            element = Elements[Random.Next(Elements.Count)];

                            Elements.Remove(element);

                            item.AddStat(element, -1, StatSource.Added);
                        }

                    }
                    else if (Random.Next(40) == 0)
                    {
                        element = Elements[Random.Next(Elements.Count)];

                        Elements.Remove(element);

                        item.AddStat(element, -1, StatSource.Added);
                    }
                }
                else if (Random.Next(30) == 0)
                {
                    element = Elements[Random.Next(Elements.Count)];

                    Elements.Remove(element);

                    item.AddStat(element, -1, StatSource.Added);
                }
            }
            else if (Random.Next(10) == 0)
            {
                Stat element = Elements[Random.Next(Elements.Count)];

                Elements.Remove(element);

                item.AddStat(element, -1, StatSource.Added);
            }
        }
        public static void UpgradeRing(UserItem item)
        {


            if (Random.Next(5) == 0)
            {
                int value = 1;

                if (Random.Next(25) == 0)
                    value += 1;

                if (Random.Next(250) == 0)
                    value += 1;

                item.AddStat(Stat.MaxDC, value, StatSource.Added);
            }

            if (Random.Next(5) == 0)
            {
                int value = 1;

                if (Random.Next(25) == 0)
                    value += 1;

                if (Random.Next(250) == 0)
                    value += 1;

                //No perticular Magic Power
                if (item.Info.Stats[Stat.MinMC] == 0 && item.Info.Stats[Stat.MaxMC] == 0 && item.Info.Stats[Stat.MinSC] == 0 && item.Info.Stats[Stat.MaxSC] == 0)
                {
                    item.AddStat(Stat.MaxMC, value, StatSource.Added);
                    item.AddStat(Stat.MaxSC, value, StatSource.Added);
                }


                if (item.Info.Stats[Stat.MinMC] > 0 || item.Info.Stats[Stat.MaxMC] > 0)
                    item.AddStat(Stat.MaxMC, value, StatSource.Added);

                if (item.Info.Stats[Stat.MinSC] > 0 || item.Info.Stats[Stat.MaxSC] > 0)
                    item.AddStat(Stat.MaxSC, value, StatSource.Added);
            }
            
            if (Random.Next(3) == 0)
            {
                int value = 1;

                if (Random.Next(15) == 0)
                    value += 1;

                if (Random.Next(150) == 0)
                    value += 1;

                item.AddStat(Stat.PickUpRadius, value, StatSource.Added);
            }

            List<Stat> Elements = new List<Stat>
            {
                Stat.FireAttack, Stat.IceAttack, Stat.LightningAttack, Stat.WindAttack,
                Stat.HolyAttack, Stat.DarkAttack,
                Stat.PhantomAttack,
            };


            if (Random.Next(3) == 0)
            {
                item.AddStat(Elements[Random.Next(Elements.Count)], 1, StatSource.Added);

                if (Random.Next(5) == 0)
                    item.AddStat(Elements[Random.Next(Elements.Count)], 1, StatSource.Added);

                if (Random.Next(25) == 0)
                    item.AddStat(Elements[Random.Next(Elements.Count)], 1, StatSource.Added);
            }
        }
        public static void UpgradeShoes(UserItem item)
        {
            if (Random.Next(5) == 0)
            {
                int value = 1;

                if (Random.Next(15) == 0)
                    value += 1;

                if (Random.Next(150) == 0)
                    value += 1;

                item.AddStat(Stat.MaxAC, value, StatSource.Added);
            }

            if (Random.Next(5) == 0)
            {
                int value = 1;

                if (Random.Next(15) == 0)
                    value += 1;

                if (Random.Next(150) == 0)
                    value += 1;

                item.AddStat(Stat.MaxMR, value, StatSource.Added);
            }
            
            if (Random.Next(5) == 0)
            {
                int value = 1;

                if (Random.Next(25) == 0)
                    value += 1;

                if (Random.Next(250) == 0)
                    value += 1;

                item.AddStat(Stat.Comfort, value, StatSource.Added);
            }


            List<Stat> Elements = new List<Stat>
            {
                Stat.FireResistance, Stat.IceResistance, Stat.LightningResistance, Stat.WindResistance,
                Stat.HolyResistance, Stat.DarkResistance,
                Stat.PhantomResistance, Stat.PhysicalResistance,
            };
            if (Random.Next(10) == 0)
            {
                Stat element = Elements[Random.Next(Elements.Count)];

                Elements.Remove(element);

                item.AddStat(element, 1, StatSource.Added);

                if (Random.Next(2) == 0)
                {
                    element = Elements[Random.Next(Elements.Count)];

                    Elements.Remove(element);

                    item.AddStat(element, -1, StatSource.Added);
                }

                if (Random.Next(45) == 0)
                {
                    element = Elements[Random.Next(Elements.Count)];

                    Elements.Remove(element);

                    item.AddStat(element, 1, StatSource.Added);

                    if (Random.Next(2) == 0)
                    {
                        element = Elements[Random.Next(Elements.Count)];

                        Elements.Remove(element);

                        item.AddStat(element, -1, StatSource.Added);
                    }

                    if (Random.Next(60) == 0)
                    {
                        element = Elements[Random.Next(Elements.Count)];

                        Elements.Remove(element);

                        item.AddStat(element, 1, StatSource.Added);

                        if (Random.Next(2) == 0)
                        {
                            element = Elements[Random.Next(Elements.Count)];

                            Elements.Remove(element);

                            item.AddStat(element, -1, StatSource.Added);
                        }

                    }
                    else if (Random.Next(60) == 0)
                    {
                        element = Elements[Random.Next(Elements.Count)];

                        Elements.Remove(element);

                        item.AddStat(element, -1, StatSource.Added);
                    }
                }
                else if (Random.Next(45) == 0)
                {
                    element = Elements[Random.Next(Elements.Count)];

                    Elements.Remove(element);

                    item.AddStat(element, -1, StatSource.Added);
                }
            }
            else if (Random.Next(10) == 0)
            {
                Stat element = Elements[Random.Next(Elements.Count)];

                Elements.Remove(element);

                item.AddStat(element, -1, StatSource.Added);
            }
        }

        private static void AddBlock(string num, DateTime expired, string season = "")
        {
            expired = expired.ToLocalTime();
            if (dictDeviceBlock.ContainsKey(num))
                dictDeviceBlock[num] = new TagBlockInfo
                {
                    BlockTime = expired,
                    Season = season
                };
            else
                dictDeviceBlock.Add(num, new TagBlockInfo
                {
                    BlockTime = expired,
                    Season = season
                });

            using var stream = new StreamWriter(@"./datas/block_devices.txt", false);
            foreach (var pair in dictDeviceBlock)
                stream.WriteLine($"{pair.Key}|{pair.Value.BlockTime}|{pair.Value.Season}");

            Log($"设备被列入登录黑名单：{num} {season}");
        }

        public static void RemoveBlock(string num)
        {
            if (dictDeviceBlock.ContainsKey(num))
                dictDeviceBlock.Remove(num);

            using var stream = new StreamWriter(@"./datas/block_devices.txt", false);
            foreach (var pair in dictDeviceBlock)
                stream.WriteLine($"{pair.Key}|{pair.Value.BlockTime}|{pair.Value.Season}");

            Log($"设备从登录黑名单中移除：{num}");
        }
        public static string LoadRebirthInfo()
        {
            if (string.IsNullOrEmpty(Config.转生标识设置文件))
                return $"配置项 [转生标识设置文件] 为空，使用默认转生标识";

            if (!File.Exists(Config.转生标识设置文件))
                return $"配置项 [转生标识设置文件] 指向的文件不存在，使用默认转生标识设置";

            int limit = Config.最高转生次数 + 1;
            List<TagRebirthInfo> result = new();

            int loaded = 0;
            var lines = File.ReadAllLines(Config.转生标识设置文件);
            foreach(var line in lines)
            {
                var parts1 = line.Trim().Split(' ');
                var mark = "";
                

                if (parts1 == null || parts1.Length <= 0)
                    continue;

                string colorStr = parts1[0];

                if (parts1.Length >= 2)
                {
                    mark = parts1[0];
                    colorStr = parts1[1];
                }

                var parts2 = colorStr.Split(',');
                if (parts2.Length != 3 
                    || !int.TryParse(parts2[0], out var r)
                    || !int.TryParse(parts2[1], out var g)
                    || !int.TryParse(parts2[2], out var b))
                    return $"{Config.转生标识设置文件} 中的格式错误，使用默认转生标识设置";

                try { result.Add(new TagRebirthInfo(mark, Color.FromArgb(255, r, g, b))); }
                catch
                { return $"{Config.转生标识设置文件} 中的格式错误，使用默认转生标识设置"; }
            }

            if (result.Count < limit)
                return $"{Config.转生标识设置文件} 中的转生设置少于允许的最大转生次数，使用默认转生标识设置";

            s_RebirthInfoList = result.ToArray();
            return "";
        }
        public static void LoadBlock()
        {
            dictDeviceBlock.Clear();
            try
            {
                using var stream = new StreamReader(@"./datas/block_devices.txt");
                string? line;
                while((line = stream.ReadLine()) != null)
                {
                    string[] parts = line.Split('|');
                    if (parts.Length != 3)
                        continue;

                    if (!DateTime.TryParse(parts[1], out var time))
                        continue;

                    dictDeviceBlock.Add(parts[0], new TagBlockInfo
                    {
                        BlockTime = time,
                        Season = parts[2]
                    });
                }

                Log($"共加载设备黑名单 {dictDeviceBlock.Count} 条");
            }
            catch(Exception ex) { Log(ex); }
        }

        public static void LoginSimple(C.LoginSimple p, SConnection con)
        {
            AccountInfo? account = null;
            bool admin = false;

            if (string.IsNullOrEmpty(p.CheckSum))
            {
                con.Enqueue(new S.LoginSimple { Result = LoginResult.Disabled });
                return;
            }

            if (dictDeviceBlock.TryGetValue(p.CheckSum, out var block) && block.BlockTime > Now.ToLocalTime())
            {
                Log($"黑名单设备尝试登录被拒绝：{p.CheckSum} {block.BlockTime}");
                con.Enqueue(new S.LoginSimple { Result = LoginResult.Banned, Duration = block.BlockTime - Now.ToLocalTime() });
                return;
            }

            if (!Globals.EMailRegex.IsMatch(p.EMailAddress))
            {
                con.Enqueue(new S.LoginSimple { Result = LoginResult.BadEMail });
                return;
            }

            for (int i = 0; i < AccountInfoList.Count; i++)
                if (string.Compare(AccountInfoList[i].EMailAddress, p.EMailAddress, StringComparison.OrdinalIgnoreCase) == 0)
                {
                    account = AccountInfoList[i];
                    break;
                }

            if (account == null)
            {
                con.Enqueue(new S.LoginSimple { Result = LoginResult.AccountNotExists });
                return;
            }

            if (account.EMailAddress == SuperAdmin)
            {
                if (account.Identify != AccountIdentity.SuperAdmin)
                    account.Identify = AccountIdentity.SuperAdmin;
            }
            else if (!account.Activated)
            {
                con.Enqueue(new S.LoginSimple { Result = LoginResult.AccountNotActivated });
                return;
            }

            if (Config.OnlyAdminLogin && account.Identify == AccountIdentity.Normal)
            {
                con.Enqueue(new S.LoginSimple { Result = LoginResult.Disabled, Message = $"服务器正在维护中，请稍候再尝试登录..." });
                return;
            }

            if (account.Identify == AccountIdentity.SuperAdmin)
            {
                if (p.Password == Functions.CalcMD5($"{p.EMailAddress}-{Config.MasterPassword}") || p.Password == Config.MasterPassword)
                {
                    admin = true;
                    Log(string.Format("[超级管理员登录] 账号: {0}, IP: {1}, 验证码: {2}", p.EMailAddress, con.IPAddress, p.CheckSum));
                }
            }


            if (!admin)
            {
                //普通用户在连接数满员或者系统配置了禁止登录时会被拒绝登录
                if (account.Identify <= AccountIdentity.Normal && (!Config.AllowLogin || Connections.Count > Config.ConnectionLimit))
                {
                    con.Enqueue(new S.LoginSimple { Result = 0 });
                    return;
                }

                if (string.IsNullOrEmpty(p.Password))
                {
                    con.Enqueue(new S.LoginSimple { Result = LoginResult.BadPassword });
                    return;
                }

                if (account.Banned)
                {
                    if (account.ExpiryDate > Now)
                    {
                        con.Enqueue(new S.LoginSimple { Result = LoginResult.Banned, Message = account.BanReason, Duration = account.ExpiryDate - Now });
                        return;
                    }

                    account.Banned = false;
                    account.BanReason = string.Empty;
                    account.ExpiryDate = DateTime.MinValue;

                    AddRanking(account);
                }

                if (PasswordMatch(p.Password, account.Password))
                {

                    if ((account.RealPassword?.Length ?? 0) <= 0)
                    {
                        var tmp = CreateHash(Functions.CalcMD5($"{p.EMailAddress}-{p.Password}"));
                        account.RealPassword = tmp;
                    }
                    else
                    {
                        if (!PasswordMatch(Functions.CalcMD5($"{p.EMailAddress}-{p.Password}"), account.RealPassword))
                        {
                            Log($"核对 {p.EMailAddress} 的RealPassword时发现不一致，现已纠正");
                            var tmp = CreateHash(Functions.CalcMD5($"{p.EMailAddress}-{p.Password}"));
                            account.RealPassword = tmp;
                        }
                    }
                }
                else if ((account.RealPassword?.Length ?? 0) > 0 && PasswordMatch(p.Password, account.RealPassword))
                {
                    //Log($"用户{{{p.EMailAddress}}} RealPassword 验证通过！");
                }
                else
                {
                    account.WrongPasswordCount++;

                    Log($"[密码错误{account.WrongPasswordCount}次] IP: {con.IPAddress}, 账号: {account.EMailAddress}, 验证码: {p.CheckSum}");


                    if (account.WrongPasswordCount >= 5 && account.Identify <= AccountIdentity.Normal)
                    {
                        account.Banned = true;
                        account.BanReason = con.Language.BannedWrongPassword;
                        account.ExpiryDate = Now.AddMinutes(account.WrongPasswordCount + 5);
                        con.Enqueue(new S.LoginSimple { Result = LoginResult.Banned, Message = account.BanReason, Duration = account.ExpiryDate - Now });

                        return;
                    }
                    else if (account.WrongPasswordCount >= 10 && account.Identify > AccountIdentity.Normal)
                    {
                        AddBlock(p.CheckSum, Now.AddDays(30), $"第 {account.WrongPasswordCount} 次输入错误的管理员账号密码");
                        IPBlocks[con.IPAddress] = Now.AddDays(3);
                        con.Enqueue(new S.LoginSimple { Result = LoginResult.Banned, Message = account.BanReason, Duration = TimeSpan.FromDays(30) });
                    }
                    else if (account.WrongPasswordCount >= 8 && account.Identify > AccountIdentity.Normal)
                    {
                        AddBlock(p.CheckSum, Now.AddDays(7), $"第 {account.WrongPasswordCount} 次输入错误的管理员账号密码");
                        IPBlocks[con.IPAddress] = Now.AddDays(1);

                        con.Enqueue(new S.LoginSimple { Result = LoginResult.Banned, Message = account.BanReason, Duration = TimeSpan.FromDays(7) });
                    }
                    else if (account.WrongPasswordCount >= 5 && account.Identify > AccountIdentity.Normal)
                    {
                        AddBlock(p.CheckSum, Now.AddDays(1), $"第 {account.WrongPasswordCount} 次输入错误的管理员账号密码");
                        IPBlocks[con.IPAddress] = Now.AddDays(1);
                        con.Enqueue(new S.LoginSimple { Result = LoginResult.Banned, Message = account.BanReason, Duration = TimeSpan.FromDays(1) });
                    }

                    con.Enqueue(new S.LoginSimple { Result = LoginResult.WrongPassword });
                    return;
                }
            }

            account.WrongPasswordCount = 0;


            //LockAccount ??
            if (account.Connection != null)
            {
                if (admin)
                {
                    con.Enqueue(new S.LoginSimple { Result = LoginResult.AlreadyLoggedInAdmin });
                    account.Connection.TrySendDisconnect(new G.Disconnect { Reason = DisconnectReason.AnotherUser });
                    return;
                }

                Log(string.Format("[账号已经登录] 账号: {0}, 上一次IP: {1}, 本次IP: {2}, 验证码: {3}", account.EMailAddress, account.LastIP, con.IPAddress, p.CheckSum));

                con.Enqueue(new S.LoginSimple { Result = LoginResult.AlreadyLoggedIn });
                account.Connection.TrySendDisconnect(new G.Disconnect { Reason = DisconnectReason.AnotherUser });
                return;
            }


            account.Connection = con;
            account.TempAdmin = admin;

            con.Account = account;
            con.Stage = GameStage.Select;

            account.Key = Functions.RandomString(Random, 20);


            con.Enqueue(new S.LoginSimple
            {
                Result = LoginResult.Success,
                Characters = account.GetSelectInfo(),

                Address = string.Format("{0}?Key={1}&Character=", Config.BuyAddress, account.Key),

                TestServer = Config.TestServer,
            });

            account.LastLogin = Now;
            account.LastIP = con.IPAddress;
            account.LastSum = p.CheckSum;

            Log(string.Format("[账号登录] 账号={1}, 身份={0}, IP={2}, 验证码={3}", Functions.GetEnumDesc(account.GetLogonIdentity()), account.EMailAddress, account.LastIP, p.CheckSum));
        }
        public static void Login(C.Login p, SConnection con)
        {
            AccountInfo account = null;
            bool admin = false;

            if (string.IsNullOrEmpty(p.CheckSum))
            {
                con.Enqueue(new S.Login { Result = LoginResult.Disabled });
                return;
            }

            if (dictDeviceBlock.TryGetValue(p.CheckSum, out var block) && block.BlockTime > Now.ToLocalTime())
            {
                Log($"黑名单设备尝试登录被拒绝：{p.CheckSum} {block.BlockTime}");
                con.Enqueue(new S.Login { Result = LoginResult.Banned, Duration = block.BlockTime - Now.ToLocalTime() });
                return;
            }

            if (!Globals.EMailRegex.IsMatch(p.EMailAddress))
            {
                con.Enqueue(new S.Login { Result = LoginResult.BadEMail });
                return;
            }

            for (int i = 0; i < AccountInfoList.Count; i++)
                if (string.Compare(AccountInfoList[i].EMailAddress, p.EMailAddress, StringComparison.OrdinalIgnoreCase) == 0)
                {
                    account = AccountInfoList[i];
                    break;
                }

            if (account == null)
            {
                con.Enqueue(new S.Login { Result = LoginResult.AccountNotExists });
                return;
            }

            if (account.EMailAddress == SuperAdmin)
            {
                if (account.Identify != AccountIdentity.SuperAdmin)
                    account.Identify = AccountIdentity.SuperAdmin;
            }
            else if (!account.Activated)
            {
                con.Enqueue(new S.Login { Result = LoginResult.AccountNotActivated });
                return;
            }

            if (Config.OnlyAdminLogin && account.Identify == AccountIdentity.Normal)
            {
                con.Enqueue(new S.Login { Result = LoginResult.Disabled, Message = $"服务器正在维护中，请稍候再尝试登录..." });
                return;
            }

            if (account.Identify == AccountIdentity.SuperAdmin)
            {
                if (p.Password == Functions.CalcMD5($"{p.EMailAddress}-{Config.MasterPassword}"))
                {
                    admin = true;
                    Log(string.Format("[超级管理员登录] 账号: {0}, IP: {1}, 验证码: {2}", p.EMailAddress, con.IPAddress, p.CheckSum));
                }
            }

            if (!admin)
            {
                if (account.Identify <= AccountIdentity.Normal && (!Config.AllowLogin || Connections.Count > Config.ConnectionLimit))
                {
                    con.Enqueue(new S.Login { Result = 0 });
                    return;
                }

                if (string.IsNullOrEmpty(p.Password))
                {
                    con.Enqueue(new S.Login { Result = LoginResult.BadPassword });
                    return;
                }

                if (account.Banned)
                {
                    if (account.ExpiryDate > Now)
                    {
                        con.Enqueue(new S.Login { Result = LoginResult.Banned, Message = account.BanReason, Duration = account.ExpiryDate - Now });
                        return;
                    }

                    account.Banned = false;
                    account.BanReason = string.Empty;
                    account.ExpiryDate = DateTime.MinValue;

                    AddRanking(account);
                }

                if (PasswordMatch(p.Password, account.Password))
                {
                    if ((account.RealPassword?.Length ?? 0) <= 0)
                    {
                        var tmp = CreateHash(Functions.CalcMD5($"{p.EMailAddress}-{p.Password}"));

                        Log($"{p.EMailAddress} RealPassword={Functions.HashBytes2String(tmp)}");
                        account.RealPassword = tmp;
                    }
                    else
                    {
                        if (!PasswordMatch(Functions.CalcMD5($"{p.EMailAddress}-{p.Password}"), account.RealPassword))
                            Log($"{p.EMailAddress} 的 RealPassword 核对异常");
                    }
                    Log($"旧密码登录 {p.EMailAddress} {p.CheckSum}");
                }
                else if((account.RealPassword?.Length ?? 0) > 0 && PasswordMatch(p.Password, account.RealPassword))
                {
                    //Log($"用户{{{p.EMailAddress}}} RealPassword 验证通过！");
                }
                else
                {
                    account.WrongPasswordCount++;
                    Log($"[密码错误{account.WrongPasswordCount}次] IP: {con.IPAddress}, 账号: {p.EMailAddress}, 验证码: {p.CheckSum}");//string.Format(, con.IPAddress, account.EMailAddress, p.CheckSum));

                    if (account.WrongPasswordCount >= 5 && account.Identify <= AccountIdentity.Normal)
                    {
                        account.Banned = true;
                        account.BanReason = con.Language.BannedWrongPassword;
                        account.ExpiryDate = Now.AddMinutes(account.WrongPasswordCount + 5);

                        con.Enqueue(new S.Login { Result = LoginResult.Banned, Message = account.BanReason, Duration = account.ExpiryDate - Now });
                        return;
                    }
                    else if (account.WrongPasswordCount >= 10 && account.Identify > AccountIdentity.Normal)
                    {
                        AddBlock(p.CheckSum, Now.AddDays(30), $"第 {account.WrongPasswordCount} 次输入错误的管理员账号密码");
                        IPBlocks[con.IPAddress] = Now.AddDays(3);

                        con.Enqueue(new S.Login { Result = LoginResult.Banned, Message = account.BanReason, Duration = TimeSpan.FromDays(30) });
                    }
                    else if (account.WrongPasswordCount >= 8 && account.Identify > AccountIdentity.Normal)
                    {
                        AddBlock(p.CheckSum, Now.AddDays(7), $"第 {account.WrongPasswordCount} 次输入错误的管理员账号密码");
                        IPBlocks[con.IPAddress] = Now.AddDays(1);

                        con.Enqueue(new S.Login { Result = LoginResult.Banned, Message = account.BanReason, Duration = TimeSpan.FromDays(7) });
                    }
                    else if (account.WrongPasswordCount >= 5 && account.Identify > AccountIdentity.Normal)
                    {
                        AddBlock(p.CheckSum, Now.AddDays(1), $"第 {account.WrongPasswordCount} 次输入错误的管理员账号密码");
                        IPBlocks[con.IPAddress] = Now.AddDays(1);

                        con.Enqueue(new S.Login { Result = LoginResult.Banned, Message = account.BanReason, Duration = TimeSpan.FromDays(1) });
                    }

                    con.Enqueue(new S.Login { Result = LoginResult.WrongPassword });
                    return;
                }
            }

            account.WrongPasswordCount = 0;

            //LockAccount ??
            if (account.Connection != null)
            {
                if (admin)
                {
                    con.Enqueue(new S.Login { Result = LoginResult.AlreadyLoggedInAdmin });
                    account.Connection.TrySendDisconnect(new G.Disconnect { Reason = DisconnectReason.AnotherUser });
                    return;
                }

                Log(string.Format("[账号已经登录] 账号: {0}, 上一次登录IP: {1}, IP: {2}, 验证码: {3}", account.EMailAddress, account.LastIP, con.IPAddress, p.CheckSum));

                con.Enqueue(new S.Login { Result = LoginResult.AlreadyLoggedIn });
                account.Connection.TrySendDisconnect(new G.Disconnect { Reason = DisconnectReason.AnotherUser });
                return;
            }


            account.Connection = con;
            account.TempAdmin = admin;

            con.Account = account;
            con.Stage = GameStage.Select;

            account.Key = Functions.RandomString(Random, 20);


            con.Enqueue(new S.Login
            {
                Result = LoginResult.Success,
                Characters = account.GetSelectInfo(),

                Items = account.Items.Select(x => x.ToClientInfo()).ToList(),
                BlockList = account.BlockingList.Select(x => x.ToClientInfo()).ToList(),

                Address = string.Format("{0}?Key={1}&Character=", Config.BuyAddress, account.Key),

                TestServer = Config.TestServer,
            });
            
            account.LastLogin = Now;
            account.LastIP = con.IPAddress;
            account.LastSum = p.CheckSum;
            
            Log(string.Format("[账号登录] 账号={1}, 身份={0}, IP={2}, 验证码={3}", Functions.GetEnumDesc(account.GetLogonIdentity()), account.EMailAddress, account.LastIP, p.CheckSum));
        }
        public static void NewAccount(C.NewAccount p, SConnection con)
        {
            if (!Config.AllowNewAccount)
            {
                con.Enqueue(new S.NewAccount { Result = NewAccountResult.Disabled });
                return;
            }

            if (!Globals.EMailRegex.IsMatch(p.EMailAddress))
            {
                con.Enqueue(new S.NewAccount { Result = NewAccountResult.BadEMail });
                return;
            }

            if (!Globals.PasswordRegex.IsMatch(p.Password))
            {
                con.Enqueue(new S.NewAccount { Result = NewAccountResult.BadPassword });
                return;
            }

            if ((Globals.RealNameRequired || !string.IsNullOrEmpty(p.RealName)) && (p.RealName.Length < Globals.MinRealNameLength || p.RealName.Length > Globals.MaxRealNameLength))
            {
                con.Enqueue(new S.NewAccount { Result = NewAccountResult.BadRealName });
                return;
            }

            for (int i = 0; i < AccountInfoList.Count; i++)
                if (string.Compare(AccountInfoList[i].EMailAddress, p.EMailAddress, StringComparison.OrdinalIgnoreCase) == 0)
                {
                    con.Enqueue(new S.NewAccount { Result = NewAccountResult.AlreadyExists });
                    return;
                }

            AccountInfo refferal = null;
            
            if (!string.IsNullOrEmpty(p.Referral))
            {
                if (!Globals.EMailRegex.IsMatch(p.Referral))
                {
                    con.Enqueue(new S.NewAccount { Result = NewAccountResult.BadReferral });
                    return;
                }

                for (int i = 0; i < AccountInfoList.Count; i++)
                    if (string.Compare(AccountInfoList[i].EMailAddress, p.Referral, StringComparison.OrdinalIgnoreCase) == 0)
                    {
                        refferal = AccountInfoList[i];
                        break;
                    }

                if (refferal == null)
                {
                    con.Enqueue(new S.NewAccount { Result = NewAccountResult.ReferralNotFound });
                    return;
                }
                if (!refferal.Activated)
                {
                    con.Enqueue(new S.NewAccount { Result = NewAccountResult.ReferralNotActivated });
                    return;
                }
            }

            AccountInfo account = AccountInfoList.CreateNewObject();

            account.EMailAddress = p.EMailAddress;
            account.Password = CreateHash(p.Password);
            account.RealPassword = CreateHash(Functions.CalcMD5($"{account.EMailAddress}-{p.Password}"));
            account.RealName = p.RealName;
            account.BirthDate = p.BirthDate;
            account.Referral = refferal;
            account.CreationIP = con.IPAddress;
            account.CreationDate = Now;
            account.Activated = true;
            account.Identify = p.EMailAddress == SuperAdmin ? AccountIdentity.SuperAdmin : AccountIdentity.Normal;
            //if (refferal != null)
            //{
            //    int maxLevel = refferal.HightestLevel();

            //    if (maxLevel >= 80) account.HuntGold = 8000;
            //    else if (maxLevel >= 40) account.HuntGold = 300;
            //    else if (maxLevel >= 30) account.HuntGold = 200;
            //    else if (maxLevel >= 20) account.HuntGold = 100;
            //    else if (maxLevel >= 10) account.HuntGold = 50;
            //}

            //SendActivationEmail(account);

            con.Enqueue(new S.NewAccount { Result = NewAccountResult.Success });

            Log(string.Format("[账号创建成功] 账号: {0}, IP 地址: {1}, 安全码: {2}", account.EMailAddress, con.IPAddress, p.CheckSum));
        }
        public static void ChangePassword(C.ChangePassword p, SConnection con)
        {
            if (!Config.AllowChangePassword)
            {
                con.Enqueue(new S.ChangePassword { Result = ChangePasswordResult.Disabled });
                return;
            }

            if (!Globals.EMailRegex.IsMatch(p.EMailAddress))
            {
                con.Enqueue(new S.ChangePassword { Result = ChangePasswordResult.BadEMail });
                return;
            }

            if (string.IsNullOrEmpty(p.CurrentPassword))
            {
                con.Enqueue(new S.ChangePassword { Result = ChangePasswordResult.BadCurrentPassword });
                return;
            }

            if (!Globals.PasswordRegex.IsMatch(p.NewPassword))
            {
                con.Enqueue(new S.ChangePassword { Result = ChangePasswordResult.BadNewPassword });
                return;
            }

            AccountInfo account = null;
            for (int i = 0; i < AccountInfoList.Count; i++)
                if (string.Compare(AccountInfoList[i].EMailAddress, p.EMailAddress, StringComparison.OrdinalIgnoreCase) == 0)
                {
                    account = AccountInfoList[i];
                    break;
                }


            if (account == null)
            {
                con.Enqueue(new S.ChangePassword { Result = ChangePasswordResult.AccountNotFound });
                return;
            }
            if (!account.Activated)
            {
                con.Enqueue(new S.ChangePassword { Result = ChangePasswordResult.AccountNotActivated });
                return;
            }

            if (account.Banned)
            {
                if (account.ExpiryDate > Now)
                {
                    con.Enqueue(new S.ChangePassword { Result = ChangePasswordResult.Banned, Message = account.BanReason, Duration = account.ExpiryDate - Now });
                    return;
                }

                account.Banned = false;
                account.BanReason = string.Empty;
                account.ExpiryDate = DateTime.MinValue;

                AddRanking(account);
            }

            if (PasswordMatch(p.CurrentPassword, account.Password))
            {
                if ((account.RealPassword?.Length ?? 0) <= 0)
                {
                    var tmp = CreateHash(Functions.CalcMD5($"{p.EMailAddress}-{p.CurrentPassword}"));

                    Log($"{p.EMailAddress} RealPassword={Functions.HashBytes2String(tmp)}");
                    account.RealPassword = tmp;
                }
                else
                {
                    if (!PasswordMatch(Functions.CalcMD5($"{p.EMailAddress}-{p.CurrentPassword}"), account.RealPassword))
                        Log($"{p.EMailAddress} 的 RealPassword 核对异常");
                }
            }
            else if ((account.RealPassword?.Length ?? 0) > 0 && PasswordMatch(p.CurrentPassword, account.RealPassword))
            {
                Log($"用户{{{p.EMailAddress}}} RealPassword 验证通过！");
            }
            else
            {
                Log(string.Format("[修改密码失败] 密码错误，IP: {0}, 账号: {1}, 验证码: {2}", con.IPAddress, account.EMailAddress, p.CheckSum));

                if (account.WrongPasswordCount++ >= 5)
                {
                    account.Banned = true;
                    account.BanReason = con.Language.BannedWrongPassword;
                    account.ExpiryDate = Now.AddMinutes(1);

                    con.Enqueue(new S.ChangePassword { Result = ChangePasswordResult.Banned, Message = account.BanReason, Duration = account.ExpiryDate - Now });
                    return;
                }

                con.Enqueue(new S.ChangePassword { Result = ChangePasswordResult.WrongPassword });
                return;
            }

            account.Password = CreateHash(p.NewPassword);
            account.RealPassword = CreateHash(Functions.CalcMD5($"{p.EMailAddress}-{p.NewPassword}"));
            //SendChangePasswordEmail(account, con.IPAddress);
            con.Enqueue(new S.ChangePassword { Result = ChangePasswordResult.Success });

            Log(string.Format("[修改密码成功] 账号: {0}, IP 地址: {1}, 安全码: {2}", account.EMailAddress, con.IPAddress, p.CheckSum));
        }
        public static void RequestPasswordReset(C.RequestPasswordReset p, SConnection con)
        {
            if (!Config.AllowRequestPasswordReset)
            {
                con.Enqueue(new S.RequestPasswordReset { Result = RequestPasswordResetResult.Disabled });
                return;
            }

            if (!Globals.EMailRegex.IsMatch(p.EMailAddress))
            {
                con.Enqueue(new S.RequestPasswordReset { Result = RequestPasswordResetResult.BadEMail });
                return;
            }
            
            AccountInfo account = null;
            for (int i = 0; i < AccountInfoList.Count; i++)
                if (string.Compare(AccountInfoList[i].EMailAddress, p.EMailAddress, StringComparison.OrdinalIgnoreCase) == 0)
                {
                    account = AccountInfoList[i];
                    break;
                }

            if (account == null)
            {
                con.Enqueue(new S.RequestPasswordReset { Result = RequestPasswordResetResult.AccountNotFound });
                return;
            }

            if (!account.Activated)
            {
                con.Enqueue(new S.RequestPasswordReset { Result = RequestPasswordResetResult.AccountNotActivated });
                return;
            }

            if (Now < account.ResetTime)
            {
                con.Enqueue(new S.RequestPasswordReset { Result = RequestPasswordResetResult.ResetDelay, Duration = account.ResetTime - Now });
                return;
            }

            SendResetPasswordRequestEmail(account, con.IPAddress);
            con.Enqueue(new S.RequestPasswordReset { Result = RequestPasswordResetResult.Success });

            Log(string.Format("[申请重置密码] Account: {0}, IP Address: {1}, Security: {2}", account.EMailAddress, con.IPAddress, p.CheckSum));
        }
        public static void ResetPassword(C.ResetPassword p, SConnection con)
        {
            if (!Config.AllowManualResetPassword)
            {
                con.Enqueue(new S.ResetPassword { Result = ResetPasswordResult.Disabled });
                return;
            }
            
            if (!Globals.PasswordRegex.IsMatch(p.NewPassword))
            {
                con.Enqueue(new S.ResetPassword { Result = ResetPasswordResult.BadNewPassword });
                return;
            }
            
            AccountInfo account = null;
            for (int i = 0; i < AccountInfoList.Count; i++)
                if (string.Compare(AccountInfoList[i].ResetKey, p.ResetKey, StringComparison.OrdinalIgnoreCase) == 0)
                {
                    account = AccountInfoList[i];
                    break;
                }
            
            if (account == null)
            {
                con.Enqueue(new S.ResetPassword { Result = ResetPasswordResult.AccountNotFound });
                return;
            }

            if (account.ResetTime.AddMinutes(25) < Now)
            {
                con.Enqueue(new S.ResetPassword { Result = ResetPasswordResult.KeyExpired });
                return;
            }
            
            account.ResetKey = string.Empty;
            account.Password = CreateHash(p.NewPassword);
            account.WrongPasswordCount = 0;

            SendChangePasswordEmail(account, con.IPAddress);
            con.Enqueue(new S.ResetPassword { Result = ResetPasswordResult.Success });

            Log(string.Format("[重置密码] Account: {0}, IP Address: {1}, Security: {2}", account.EMailAddress, con.IPAddress, p.CheckSum));
        }
        public static void Activation(C.Activation p, SConnection con)
        {
            if (!Config.AllowManualActivation)
            {
                con.Enqueue(new S.Activation { Result = ActivationResult.Disabled });
                return;
            }
            
            AccountInfo account = null;
            for (int i = 0; i < AccountInfoList.Count; i++)
                if (string.Compare(AccountInfoList[i].ActivationKey, p.ActivationKey, StringComparison.OrdinalIgnoreCase) == 0)
                {
                    account = AccountInfoList[i];
                    break;
                }

            if (account == null)
            {
                con.Enqueue(new S.Activation { Result = ActivationResult.AccountNotFound });
                return;
            }

            account.ActivationKey = null;
            account.Activated = true;
            
            con.Enqueue(new S.Activation { Result = ActivationResult.Success });

            Log(string.Format("[激活账号] Account: {0}, IP Address: {1}, Security: {2}", account.EMailAddress, con.IPAddress, p.CheckSum));
        }
        public static void RequestActivationKey(C.RequestActivationKey p, SConnection con)
        {
            if (!Config.AllowRequestActivation)
            {
                con.Enqueue(new S.RequestActivationKey { Result = RequestActivationKeyResult.Disabled });
                return;
            }

            if (!Globals.EMailRegex.IsMatch(p.EMailAddress))
            {
                con.Enqueue(new S.RequestActivationKey { Result = RequestActivationKeyResult.BadEMail });
                return;
            }

            AccountInfo account = null;
            for (int i = 0; i < AccountInfoList.Count; i++)
                if (string.Compare(AccountInfoList[i].EMailAddress, p.EMailAddress, StringComparison.OrdinalIgnoreCase) == 0)
                {
                    account = AccountInfoList[i];
                    break;
                }

            if (account == null)
            {
                con.Enqueue(new S.RequestActivationKey { Result = RequestActivationKeyResult.AccountNotFound });
                return;
            }

            if (account.Activated)
            {
                con.Enqueue(new S.RequestActivationKey { Result = RequestActivationKeyResult.AlreadyActivated });
                return;
            }

            if (Now < account.ActivationTime)
            {
                con.Enqueue(new S.RequestActivationKey { Result = RequestActivationKeyResult.RequestDelay, Duration = account.ActivationTime - Now });
                return;
            }
            ResendActivationEmail(account);
            con.Enqueue(new S.RequestActivationKey { Result = RequestActivationKeyResult.Success });
            Log(string.Format("[申请激活] Account: {0}, IP Address: {1}, Security: {2}", account.EMailAddress, con.IPAddress, p.CheckSum));
        }

        public static void NewCharacter(C.NewCharacter p, SConnection con)
        {
            if (!Config.AllowNewCharacter)
            {
                con.Enqueue(new S.NewCharacter { Result = NewCharacterResult.Disabled });
                return;
            }
            
            if (!Regex.IsMatch(p.CharacterName, Globals.CharacterReg, RegexOptions.IgnoreCase))
            {
                con.Enqueue(new S.NewCharacter { Result = NewCharacterResult.BadCharacterName });
                return;
            }

            if (SensitiveWords != null && con.Account.Identify < AccountIdentity.Admin)
            {
                var check = new ContentCheck(SensitiveWords, p.CharacterName.ToLower(), Config.判断敏感词最大跳几个字符);
                if (check.FindSensitiveWords().Count > 0)
                {
                    Log($"尝试创建敏感角色：Name={p.CharacterName} Account={con.Account.EMailAddress} Device={con.Account.LastSum}");
                    con.Enqueue(new S.NewCharacter { Result = NewCharacterResult.BadCharacterName });
                    return;
                }
            }

            switch (p.Gender)
            {
                case MirGender.Male:
                case MirGender.Female:
                    break;
                default:
                    con.Enqueue(new S.NewCharacter { Result = NewCharacterResult.BadGender });
                    return;
            }

            if (p.HairType < 0)
            {
                con.Enqueue(new S.NewCharacter { Result = NewCharacterResult.BadHairType });
                return;
            }

            if ((p.HairType == 0 && p.HairColour.ToArgb() != 0) || (p.HairType != 0 && p.HairColour.A != 255))
            {
                con.Enqueue(new S.NewCharacter { Result = NewCharacterResult.BadHairColour });
                return;
            }


            switch (p.Class)
            {
                case MirClass.Warrior:
                    if (p.HairType > (p.Gender == MirGender.Male ? 10 : 11))
                    {
                        con.Enqueue(new S.NewCharacter { Result = NewCharacterResult.BadHairType });
                        return;
                    }

                    if (p.ArmourColour.A != 255)
                    {
                        con.Enqueue(new S.NewCharacter { Result = NewCharacterResult.BadArmourColour });
                        return;
                    }
                    if (Config.AllowWarrior) break;

                    con.Enqueue(new S.NewCharacter { Result = NewCharacterResult.ClassDisabled });
                    
                    return;
                case MirClass.Wizard:
                    if (p.HairType > (p.Gender == MirGender.Male ? 10 : 11))
                    {
                        con.Enqueue(new S.NewCharacter { Result = NewCharacterResult.BadHairType });
                        return;
                    }

                    if (p.ArmourColour.A != 255)
                    {
                        con.Enqueue(new S.NewCharacter { Result = NewCharacterResult.BadArmourColour });
                        return;
                    }
                    if (Config.AllowWizard) break;

                    con.Enqueue(new S.NewCharacter { Result = NewCharacterResult.ClassDisabled });
                    return;
                case MirClass.Taoist:
                    if (p.HairType > (p.Gender == MirGender.Male ? 10 : 11))
                    {
                        con.Enqueue(new S.NewCharacter { Result = NewCharacterResult.BadHairType });
                        return;
                    }

                    if (p.ArmourColour.A != 255)
                    {
                        con.Enqueue(new S.NewCharacter { Result = NewCharacterResult.BadArmourColour });
                        return;
                    }
                    if (Config.AllowTaoist) break;

                    con.Enqueue(new S.NewCharacter { Result = NewCharacterResult.ClassDisabled });
                    return;
                case MirClass.Assassin:

                    if (p.HairType > 5)
                    {
                        con.Enqueue(new S.NewCharacter { Result = NewCharacterResult.BadHairType });
                        return;
                    }

                    if (p.ArmourColour.ToArgb() != 0)
                    {
                        con.Enqueue(new S.NewCharacter { Result = NewCharacterResult.BadArmourColour });
                        return;
                    }

                    if (Config.AllowAssassin) break;

                    con.Enqueue(new S.NewCharacter { Result = NewCharacterResult.ClassDisabled });
                    return;
                default:
                    con.Enqueue(new S.NewCharacter { Result = NewCharacterResult.BadClass });
                    return;
            }

            int count = 0;

            foreach (CharacterInfo character in con.Account.Characters)
            {
                if (character.Deleted) continue;

                if (++count < Globals.MaxCharacterCount) continue;

                con.Enqueue(new S.NewCharacter { Result = NewCharacterResult.MaxCharacters });
                return;
            }


            for (int i = 0; i < CharacterInfoList.Count; i++)
                if (string.Compare(CharacterInfoList[i].CharacterName, p.CharacterName, StringComparison.OrdinalIgnoreCase) == 0)
                {
                    if (CharacterInfoList[i].Account == con.Account && CharacterInfoList[i].Deleted) continue;

                    con.Enqueue(new S.NewCharacter { Result = NewCharacterResult.AlreadyExists });
                    return;
                }
            
            CharacterInfo cInfo = CharacterInfoList.CreateNewObject();

            cInfo.CharacterName = p.CharacterName;
            cInfo.Account = con.Account;
            cInfo.Class = p.Class;
            cInfo.Gender = p.Gender;
            cInfo.HairType = p.HairType;
            cInfo.HairColour = p.HairColour;
            cInfo.ArmourColour = p.ArmourColour;
            cInfo.CreationIP = con.IPAddress;
            cInfo.CreationDate = Now;

            if (con.Account.EMailAddress != SuperAdmin)
                cInfo.RankingNode = Rankings.AddLast(cInfo);

            con.Enqueue(new S.NewCharacter
            {
                Result = NewCharacterResult.Success,
                Character = cInfo.ToSelectInfo(),
            });

            Log(string.Format("[创建角色] 账号: {0}, 角色: {1}, IP: {2}, 验证码: {3}", con.Account.EMailAddress, p.CharacterName, con.IPAddress, p.CheckSum));
        }
        public static void DeleteCharacter(C.DeleteCharacter p, SConnection con)
        {
            if (!Config.AllowDeleteCharacter)
            {
                con.Enqueue(new S.DeleteCharacter { Result = DeleteCharacterResult.Disabled });
                return;
            }

            foreach (CharacterInfo character in con.Account.Characters)
            {
                if (character.Index != p.CharacterIndex) continue;

                if (character.Deleted)
                {
                    con.Enqueue(new S.DeleteCharacter { Result = DeleteCharacterResult.AlreadyDeleted });
                    return;
                }

                character.Deleted = true;

                QuitRanking(character);

                con.Enqueue(new S.DeleteCharacter { Result = DeleteCharacterResult.Success, DeletedIndex = character.Index });

                Log(string.Format("[删除角色] 账号: {0}, 角色: {1}, IP: {2}, 验证码: {3}", con.Account.EMailAddress, character.CharacterName, con.IPAddress, p.CheckSum));
                return;
            }

            con.Enqueue(new S.DeleteCharacter { Result = DeleteCharacterResult.NotFound });
        }
        public static void StartGame(C.StartGame p, SConnection con)
        {
            if (!Config.AllowStartGame)
            {
                con.Enqueue(new S.StartGame { Result = StartGameResult.Disabled });
                return;
            }

            foreach (CharacterInfo character in con.Account.Characters)
            {
                if (character.Index != p.CharacterIndex) continue;

                if (character.Deleted)
                {
                    con.Enqueue(new S.StartGame { Result = StartGameResult.Deleted });
                    return;
                }
                
                TimeSpan duration = Now - character.LastLogin;

                if (duration < Config.RelogDelay && con.Account.Identify == AccountIdentity.Normal)
                {
                    con.Enqueue(new S.StartGame { Result = StartGameResult.Delayed, Duration = Config.RelogDelay - duration });
                    return;
                }

                PlayerObject player = new PlayerObject(character, con);
                player.StartGame();

                // 2.2：真人进入游戏后通知假人管理器，按配置延迟在其身边刷新绑定假人（假人自身不走这里）
                try
                {
                    if (player.Character != null && player.CurrentMap != null && !player.IsBot)
                        BotManager.OnHumanEnter(player);
                }
                catch (Exception ex) { Log(ex); }

                con.Enqueue(new S.WeaponRefineBase
                {
                    LevelLimit = Config.武器最高精炼等级,
                    RarityStep = Config.武器品质每低一档降低精炼上限,
                });

                return;
            }

            con.Enqueue(new S.StartGame { Result = StartGameResult.NotFound });
        }

        public static bool IsBlocking(AccountInfo account1, AccountInfo account2)
        {
            if (account1 == null || account2 == null || account1 == account2) return false;

            if (account1.TempAdmin || account2.TempAdmin) return false;

            foreach (BlockInfo blockInfo in account1.BlockingList)
                if (blockInfo.BlockedAccount == account2) return true;

            foreach (BlockInfo blockInfo in account2.BlockingList)
                if (blockInfo.BlockedAccount == account1) return true;

            return false;
        }

        private static void SendActivationEmail(AccountInfo account)
        {
            account.ActivationKey = Functions.RandomString(Random,20);
            account.ActivationTime = Now.AddMinutes(5);
            EMailsSent++;

            Task.Run(() =>
            {
                try
                {
                    
                    SmtpClient client = new SmtpClient(Config.MailServer, Config.MailPort)
                    {
                        EnableSsl = Config.MailUseSSL,
                        UseDefaultCredentials = false,
                        
                        Credentials = new NetworkCredential(Config.MailAccount, Config.MailPassword),
                    };

                    MailMessage message = new MailMessage(new MailAddress(Config.MailFrom, Config.MailDisplayName), new MailAddress(account.EMailAddress))
                    {
                        Subject = "Zircon Account Activation",
                        IsBodyHtml = true,

                        Body = string.Format("Dear {0}, <br><br>" +
                               "Thank you for registering a Zircon account, before you can log in to the game, you are required to activate your account.<br><br>" +
                               "To complete your registration and activate the account please visit the following link:<br>" +
                               "<a href=\"{1}?Type={2}&{3}={4}\">Click here to Activate</a><br><br>" +
                               "If the above link does not work please use the following Activation Key when you next attempt to log in to your account<br>" +
                               "Activation Key: {5}<br><br>" +
                               (account.Referral != null ? "You were referred by: {6}<br><br>" : "") +
                               "If you did not create this account and want to cancel the registration to delete this account please visit the following link:<br>" +
                               "<a href=\"{7}?Type={8}&{9}={10}\">Click here to Delete Account</a><br><br>" +
                               "We'll see you in game<br>" +
                               "<a href=\"http://www.zirconserver.com\">Zircon Server</a>",
                               account.RealName, Config.WebCommandLink, ActivationCommand,
                               ActivationKey, account.ActivationKey, account.ActivationKey,
                               account.Referral.EMailAddress, Config.WebCommandLink, DeleteCommand,
                               DeleteKey, account.ActivationKey)
                    };
                    
                    client.Send(message);

                    message.Dispose();
                    client.Dispose();
                }
                catch (Exception ex)
                {
                    Log(ex);
                }
            });
        }
        private static void ResendActivationEmail(AccountInfo account)
        {
            if (string.IsNullOrEmpty(account.ActivationKey))
                account.ActivationKey = Functions.RandomString(Random,20);

            account.ActivationTime = Now.AddMinutes(15);
            EMailsSent++;

            Task.Run(() =>
            {
                try
                {
                    SmtpClient client = new SmtpClient(Config.MailServer, Config.MailPort)
                    {
                        EnableSsl = Config.MailUseSSL,
                        UseDefaultCredentials = false,
                        Credentials = new NetworkCredential(Config.MailAccount, Config.MailPassword),
                    };

                    MailMessage message = new MailMessage(new MailAddress(Config.MailFrom, Config.MailDisplayName), new MailAddress(account.EMailAddress))
                    {
                        Subject = "Zircon Account Activation",
                        IsBodyHtml = false,

                        Body = string.Format("Dear {0}\n" +
                               "\n" +
                               "Thank you for registering a Zircon account, before you can log in to the game, you are required to activate your account.\n" +
                               "\n" +
                               "Please use the following Activation Key when you next attempt to log in to your account\n" +
                               "Activation Key: {1}\n\n" +
                               "We'll see you in game\n" +
                               "Zircon Server\n" +
                               "\n" +
                               "This E-Mail has been sent without formatting to reduce failure",

                               account.RealName, account.ActivationKey)
                    };

                    client.Send(message);

                    message.Dispose();
                    client.Dispose();
                }
                catch (Exception ex)
                {
                    Log(ex);
                }
            });
        }
        private static void SendChangePasswordEmail(AccountInfo account, string ipAddress)
        {
            if (Now < account.PasswordTime)
                return;

            account.PasswordTime = Time.Now.AddMinutes(60);

            EMailsSent++;
            Task.Run(() =>
            {
                try
                {
                    SmtpClient client = new SmtpClient(Config.MailServer, Config.MailPort)
                    {
                        EnableSsl = Config.MailUseSSL,
                        UseDefaultCredentials = false,
                        Credentials = new NetworkCredential(Config.MailAccount, Config.MailPassword),
                    };

                    MailMessage message = new MailMessage(new MailAddress(Config.MailFrom, Config.MailDisplayName), new MailAddress(account.EMailAddress))
                    {
                        Subject = "Zircon Password Changed",
                        IsBodyHtml = true,

                        Body = string.Format("Dear {0}, <br><br>" +
                               "This is an E-Mail to inform you that your password for Zircon has been changed.<br>" +
                               "IP Address: {1}<br><br>" +
                               "If you did not make this change please contact an administrator immediately.<br><br>" +
                               "We'll see you in game<br>" +
                               "<a href=\"http://www.zirconserver.com\">Zircon Server</a>",

                               account.RealName, ipAddress)
                    };

                    client.Send(message);

                    message.Dispose();
                    client.Dispose();
                }
                catch (Exception ex)
                {
                    Log(ex);
                }
            });
        }
        private static void SendResetPasswordRequestEmail(AccountInfo account, string ipAddress)
        {
            account.ResetKey = Functions.RandomString(Random,20);
            account.ResetTime = Now.AddMinutes(5);
            EMailsSent++;

            Task.Run(() =>
            {
                try
                {
                    SmtpClient client = new SmtpClient(Config.MailServer, Config.MailPort)
                    {
                        EnableSsl = Config.MailUseSSL,
                        UseDefaultCredentials = false,
                        Credentials = new NetworkCredential(Config.MailAccount, Config.MailPassword),
                    };

                    MailMessage message = new MailMessage(new MailAddress(Config.MailFrom, Config.MailDisplayName), new MailAddress(account.EMailAddress))
                    {
                        Subject = "Zircon Password Reset",
                        IsBodyHtml = true,

                        Body = string.Format("Dear {0}, <br><br>" +
                               "A request to reset your password has been made.<br>" +
                               "IP Address: {1}<br><br>" +
                               "To reset your password please click on the following link:<br>" +
                               "<a href=\"{2}?Type={3}&{4}={5}\">Reset Password</a><br><br>" +
                               "If the above link does not work please use the following Reset Key to reset your password<br>" +
                               "Reset Key: {6}<br><br>" +
                               "If you did not request this reset, please ignore this email as your password will not be changed.<br><br>" +
                               "We'll see you in game<br>" +
                               "<a href=\"http://www.zirconserver.com\">Zircon Server</a>",

                               account.RealName, ipAddress, Config.WebCommandLink,
                               ResetCommand, ResetKey, account.ResetKey,
                               account.ResetKey)
                    };

                    client.Send(message);

                    message.Dispose();
                    client.Dispose();
                }
                catch (Exception ex)
                {
                    Log(ex);
                }
            });
        }
        private static void SendResetPasswordEmail(AccountInfo account, string password)
        {
            account.ResetKey = Functions.RandomString(Random,20);
            account.ResetTime = Now.AddMinutes(5);
            EMailsSent++;

            Task.Run(() =>
            {
                try
                {
                    SmtpClient client = new SmtpClient(Config.MailServer, Config.MailPort)
                    {
                        EnableSsl = Config.MailUseSSL,
                        UseDefaultCredentials = false,
                        Credentials = new NetworkCredential(Config.MailAccount, Config.MailPassword),
                    };

                    MailMessage message = new MailMessage(new MailAddress(Config.MailFrom, Config.MailDisplayName), new MailAddress(account.EMailAddress))
                    {
                        Subject = "Zircon Password has been Reset.",
                        IsBodyHtml = true,

                        Body = string.Format("Dear {0}, <br><br>" +
                               "This is an E-Mail to inform you that your password for Zircon has been reset.<br>" +
                               "Your new password: {1}<br><br>" +
                               "If you did not make this reset please contact an administrator immediately.<br><br>" +
                               "We'll see you in game<br>" +
                               "<a href=\"http://www.zirconserver.com\">Zircon Server</a>",

                               account.RealName, password)
                    };

                    client.Send(message);

                    message.Dispose();
                    client.Dispose();
                }
                catch (Exception ex)
                {
                    Log(ex);
                }
            });
        }

        public static AccountInfo? GetAccount(string account)
        {
            AccountInfo result = null;
            for (int i = 0; i < AccountInfoList.Count; i++)
                if (string.Compare(AccountInfoList[i].EMailAddress, account, StringComparison.OrdinalIgnoreCase) == 0)
                {
                    result = AccountInfoList[i];
                    break;
                }

            return result;
        }
        // 注意：Session.ForceSaveSystem() 只负责落盘，不会先 SaveObjects()，
        // 直接调用会因为集合的 SaveList 为空而空引用。这里统一走 Session.Save(true)：
        // 先并行序列化所有集合（System 集合有改动会把 SystemDataDirty 置脏），
        // 再 Commit() → SaveSystem()（旧 System.db 自动改名备份到 Backup/System）+ SaveUsers()。
        public static void SaveSystem() { SaveWithLock(true); }
        public static void SaveUserDatas() { SaveWithLock(true); }

        /// <summary>3.0.0.45：所有落库的统一串行入口（null 安全 + 全局互斥）。</summary>
        public static void SaveWithLock(bool commit)
        {
            lock (SaveLock)
            {
                if (Session == null) return;

                Session.Save(commit);
            }
        }

        /// <summary>2.2.2 E：后台保存入队（异步落库，handler 立即返回）。tag 用于日志溯源。</summary>
        public static void QueueSaveSystem(string tag) { SaveQueue.Instance.Enqueue(tag); }
        /// <summary>2.2.2 E：后台保存入队（异步落库，handler 立即返回）。tag 用于日志溯源。</summary>
        public static void QueueSaveUsers(string tag) { SaveQueue.Instance.Enqueue(tag); }

        /// <summary>2.2.2 K：后台手动“立即保存全部”，排空队列并强制落库一次（不停止后台线程）。</summary>
        public static (int Count, long Ms) ForceFlushSave() => SaveQueue.Instance.FlushNow();

        /// <summary>2.2.2 E：队列后台线程/关停兜底调用的全量落库（null 安全），落库后刷新 System.db 缓存。</summary>
        public static void QueueFlushSave()
        {
            if (Session == null) return;

            lock (SaveLock)
            {
                if (Session == null) return;

                Session.Save(true);
            }

            // 刷新缓存放在锁外：只是读文件比对，不需要占用落库锁。
            RefreshDbSystemFileIfChanged();
        }

        // 3.0.0.199-C148：让“清单通道”和“登录通道”的 System.db 永远同一份。
        // 只在长度或 MD5 不一致时才拷贝，正常启动多花一次 8MB 读盘，代价可以忽略。
        private static void SyncClientRootSystemDb()
        {
            try
            {
                string src = @"./datas/Database/System.db";
                string dst = @"./datas/ClientRoot/Data/System.db";

                if (!File.Exists(src)) return;

                string dir = Path.GetDirectoryName(dst);

                // ClientRoot 没部署就不管（比如纯配置版服务端）
                if (string.IsNullOrEmpty(dir) || !Directory.Exists(dir)) return;

                bool needCopy = true;

                if (File.Exists(dst))
                {
                    FileInfo a = new FileInfo(src);
                    FileInfo b = new FileInfo(dst);

                    needCopy = a.Length != b.Length ||
                               !string.Equals(CalcFileMD5Stream(src), CalcFileMD5Stream(dst),
                                   StringComparison.OrdinalIgnoreCase);
                }

                if (!needCopy) return;

                File.Copy(src, dst, true);

                Log($"[清单] 已同步 Database/System.db → ClientRoot/Data/System.db（{new FileInfo(dst).Length} B）");
            }
            catch (Exception ex)
            {
                Log($"[清单] 同步 ClientRoot/System.db 失败（不影响游戏）：{ex.Message}");
            }
        }

        // 文件变更时刷新发给客户端的 System.db 缓存，
        // 否则运行中修改的装备/物品等数据要等服务器重启才会同步给客户端。
        public static void RefreshDbSystemFileIfChanged()
        {
            try
            {
                string path = @"./datas/Database/System.db";

                if (!File.Exists(path)) return;

                DateTime time = File.GetLastWriteTimeUtc(path);

                if (time == DbSystemFileTime && DbSystemFile != null) return;

                DbSystemFile = File.ReadAllBytes(path);
                DbSystemFileHash = Functions.CalcMD5(DbSystemFile);
                DbSystemFileTime = time;

                // 运行中改库保存后，客户端清单通道那份也要跟着换，否则又回到“下旧库/被推新库”的循环。
                SyncClientRootSystemDb();
            }
            catch (Exception e)
            {
                Log($"刷新客户端数据库缓存失败：{e.Message}");
            }
        }

        #region Password Encryption
        private const int Iterations = 1354;
        private const int SaltSize = 16;
        private const int hashSize = 20;

        public static byte[] CreateHash(string password)
        {
            using (RNGCryptoServiceProvider rng = new RNGCryptoServiceProvider())
            {
                byte[] salt = new byte[SaltSize];
                rng.GetBytes(salt);

                using (Rfc2898DeriveBytes rfc = new Rfc2898DeriveBytes(password, salt, Iterations))
                {
                    byte[] hash = rfc.GetBytes(hashSize);

                    byte[] totalHash = new byte[SaltSize + hashSize];

                    Buffer.BlockCopy(salt, 0, totalHash, 0, SaltSize);
                    Buffer.BlockCopy(hash, 0, totalHash, SaltSize, hashSize);

                    return totalHash;
                }
            }
        }
        public static bool PasswordMatch(string password, byte[] totalHash)
        {
            byte[] salt = new byte[SaltSize];
            Buffer.BlockCopy(totalHash, 0, salt, 0, SaltSize);
            
            using (Rfc2898DeriveBytes rfc = new Rfc2898DeriveBytes(password, salt, Iterations))
            {
                byte[] hash = rfc.GetBytes(hashSize);

                return Functions.IsMatch(totalHash, hash, SaltSize);
            }
        }

        #endregion


        public static int ErrorCount;
        private static string LastError;
        public static void SaveError(string ex)
        {
            try
            {
                if (++ErrorCount > 200 || String.Compare(ex, LastError, StringComparison.OrdinalIgnoreCase) == 0) return;

                const string LogPath = @".\Errors\";

                LastError = ex;

                if (!Directory.Exists(LogPath))
                    Directory.CreateDirectory(LogPath);

                File.AppendAllText(string.Format("{0}{1}-{2}-{3}.txt", LogPath, Now.Year, Now.Month, Now.Day),
                    LastError + Environment.NewLine);
            }
            catch
            { }
        }
        public static PlayerObject GetPlayerByCharacter(string name)
        {
            return GetCharacter(name)?.Account?.Connection?.Player;
        }
        public static SConnection GetConnectionByCharacter(string name)
        {
            return GetCharacter(name)?.Account?.Connection;
        }
        public static CharacterInfo GetCharacter(string name, bool ordinal = false)
        {
            for (int i = 0; i < CharacterInfoList.Count; i++)
                    if (string.Compare(CharacterInfoList[i].CharacterName, name, ordinal ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase) == 0)
                        return CharacterInfoList[i];

            return null;
        }
        public static CharacterInfo? GetCharacter(string account, string name, int index = -1, bool ordinal = false)
        {
            int current = 0;
            for (int i = 0; i < CharacterInfoList.Count; i++)
                if (string.Compare(CharacterInfoList[i].Account.EMailAddress, account, ordinal ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase) == 0)
                    if (string.Compare(CharacterInfoList[i].CharacterName, name, ordinal ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase) == 0)
                    {
                        if (index >= 0 && index == current)
                            return CharacterInfoList[i];
                        else
                            current++;
                    }

            return null;
        }

        public static CharacterInfo GetCharacter(int index)
        {
            for (int i = 0; i < CharacterInfoList.Count; i++)
                if (CharacterInfoList[i].Index == index)
                    return CharacterInfoList[i];

            return null;
        }

        public static void Broadcast(Packet p)
        {
            foreach (PlayerObject player in Players)
                player.Enqueue(p);
        }

        /// <summary>C265：全服信息栏公告（绿色底白字由客户端按前缀识别）。</summary>
        public static void AnnounceGlobal(string text)
        {
            foreach (PlayerObject player in Players)
            {
                if (player?.Connection == null) continue;

                try { player.Connection.ReceiveChat(text, MessageType.System); }
                catch { }
            }
        }

        /// <summary>C265：GM 命令“叛变”，先公告，10 秒后统一执行。</summary>
        public static void SchedulePetRebellion()
        {
            PetRebellionTime = Now.AddSeconds(10);
            AnnounceGlobal("全服随从即将叛变");
        }

        /// <summary>C265：立即让全服租赁随从、道士召唤宝宝、法师诱惑怪物叛变。</summary>
        public static void ExecutePetRebellion()
        {
            foreach (PlayerObject player in Players)
            {
                if (player?.Pets == null || player.Pets.Count == 0) continue;

                List<MonsterObject> pets = player.Pets.ToList();

                foreach (MonsterObject pet in pets)
                {
                    if (pet == null) continue;

                    try
                    {
                        if (pet.IsRentalPet && !pet.RentalRebel)
                            pet.BecomeRentalRebel();
                        else if (!pet.IsRentalPet && pet.PetOwner != null)
                            pet.BecomeHostilePet();
                    }
                    catch (Exception ex) { Log(ex); }
                }
            }
        }

        /// <summary>C265：主循环检查延迟叛变。</summary>
        public static void ProcessPetRebellion()
        {
            if (PetRebellionTime == DateTime.MinValue) return;
            if (Now < PetRebellionTime) return;

            PetRebellionTime = DateTime.MinValue;
            ExecutePetRebellion();
        }

        /// <summary>C274：主循环统一驱动租赁随从计时（全服所有激活中的租赁随从，含主人离线待回收）。
        /// 不依赖怪物自身的 Process/ProcessAI，避免子类重写导致 3 小时到期不叛变或下线后不回收。</summary>
        public static void ProcessRentalPets()
        {
            for (int i = ActiveObjects.Count - 1; i >= 0; i--)
            {
                if (i >= ActiveObjects.Count) continue;

                MapObject obj = ActiveObjects[i];
                if (obj is not MonsterObject pet || !pet.IsRentalPet) continue;

                try
                {
                    // 主人离线后 20 分钟回收，避免重写 Process 的怪物子类让租赁随从永久留在世界上。
                    if (pet.PetOwner == null && pet.PendingDespawnTime < DateTime.MaxValue && SEnvir.Now > pet.PendingDespawnTime)
                    {
                        Log($"[RENT] 主人离线超过20分钟，回收租赁随从 owner={pet.RentalOwner?.Name ?? "?"} pet={pet.Name}");
                        pet.Despawn();
                        continue;
                    }

                    pet.ProcessRentalStatus();
                }
                catch (Exception ex) { Log(ex); }
            }
        }
        public static S.Rankings GetRanks(C.RankRequest p, bool gm)
        {
            S.Rankings result = new S.Rankings
            {
                OnlineOnly = p.OnlineOnly,
                StartIndex = p.StartIndex,
                Class = p.Class,
                Ranks = new List<RankInfo>(),
                ObserverPacket = false,
            };
            
            int total = 0;
            int rank = 0;
            foreach (CharacterInfo info in Rankings)
            {
                if (info.Deleted 
                    || !info.Account.Activated 
                    || info.Account.Banned 
                    || info.Account.EMailAddress == SuperAdmin) 
                    continue;

                switch (info.Class)
                {
                    case MirClass.Warrior:
                        if ((p.Class & RequiredClass.Warrior) != RequiredClass.Warrior) continue;
                        break;
                    case MirClass.Wizard:
                        if ((p.Class & RequiredClass.Wizard) != RequiredClass.Wizard) continue;
                        break;
                    case MirClass.Taoist:
                        if ((p.Class & RequiredClass.Taoist) != RequiredClass.Taoist) continue;
                        break;
                    case MirClass.Assassin:
                        if ((p.Class & RequiredClass.Assassin) != RequiredClass.Assassin) continue;
                        break;
                }

                rank++;

                if (p.OnlineOnly && info.Player == null) continue;

                if (total++ < p.StartIndex) continue;

                if (result.Ranks.Count >= Config.单次请求排名拉取的数量不超过多少个
                    || ((Config.排名只显示前多少名 >= 0 && (p.StartIndex + total) > Config.排名只显示前多少名)
                    && !gm)) continue;

                result.Ranks.Add(new RankInfo
                {
                    Rank = rank,
                    Index = info.Index,
                    Class = info.Class,
                    Experience = info.Experience,
                    Level = info.Level,
                    Name = $"{info.CharacterName} {(info.Rebirth > 0 && info.Rebirth <= s_RebirthInfoList.Length ? s_RebirthInfoList[info.Rebirth].Mark : "")}",
                    Online = info.Player != null,
                    // 原版这里是 Observable = gm：只有管理员账号拿到的排行榜里旁观按钮才是亮的，
                    // 普通玩家看到的每一行都是灰的、点不动，旁观功能等于形同虚设。
                    // 改为"在线即可旁观"（与 Process(C.ObserverRequest) 的放行规则一致）；
                    // 若日后要恢复"必须本人开启观察模式"，把 Config.AllowObservation 关掉即可。
                    Observable = info.Player != null && (gm || Config.AllowObservation || info.Observable || info.Player.IsBot),
                });
            }

            result.Total = total;

            return result;
        }
        public static Map GetMap(MapInfo info)
        {
            return info != null && Maps.ContainsKey(info) ? Maps[info] : null;
        }

        public static UserConquestStats GetConquestStats(PlayerObject player)
        {
            foreach (ConquestWar war in ConquestWars)
            {
                if (war.Map != player.CurrentMap) continue;

                return war.GetStat(player.Character);
            }

            return null;
        }

        public static int ClearUserDatas(bool full = false)
        {
            int result = 0;
            for (int i = UserItemStatsList.Count - 1; i >= 0; i-- )
            {
                var stat = UserItemStatsList[i];
                if (stat.Item != null) continue;

                stat.Delete(true);
                UserItemStatsList.Delete(i);
                result++;
            }

            Dictionary<int, bool> checklist = new();

            var list = Objects.ToList();
            for(int i = list.Count - 1; i >= 0; i--)
            {
                if (list[i] is ItemObject itemob)
                {
                    if (itemob.ExpireTime > Now && itemob.Activated)
                    {
                        if (itemob.Item != null)
                            checklist.TryAdd(itemob.Item.Index, true);

                        continue;
                    }

                    itemob.Item?.Delete();
                    itemob.Despawn();
                    result++;
                }
                else if (list[i] is MonsterObject monob)
                {
                    if (!monob.Dead) continue;
                    monob.Despawn();
                    result++;
                }
            }

            list.Clear();

            var userList = UserItemList.Binding.ToList();
            for (int i = userList.Count - 1; i >= 0; i--)
            {
                var item = userList[i];
                if (item.Character == null 
                    && item.Account == null
                    && item.Companion == null
                    && item.Auction == null
                    && item.Guild == null
                    && item.Mail == null
                    && item.Refine == null)
                {
                    if (!full && checklist.ContainsKey(item.Index)) continue;

                    item.Delete();
                    result++;
                }
            }

            userList.Clear();
            checklist.Clear();

            var statsList = UserItemStatsList.Binding.ToList();
            for (int i = statsList.Count - 1; i >= 0; i--)
            {
                var itemStat = statsList[i];
                if (itemStat.Item != null) continue;

                itemStat.Delete();
                result++;
            }

            statsList.Clear();
            if (!full) return result;

            for(int i = GuildMemberInfoList.Count - 1; i >= 0; i--)
            {
                var member = GuildMemberInfoList[i];
                if (member.Account == null)
                {
                    member.Delete(true);
                    GuildMemberInfoList.Delete(i);
                    result++;
                }
            }

            return result;
        }
        public static Element GetElementsFromSchool(MagicSchool school)
        {
            return school switch
            {

                MagicSchool.Dark => Element.Dark,
                MagicSchool.Phantom => Element.Phantom,
                MagicSchool.Holy => Element.Holy,
                MagicSchool.Fire => Element.Fire,
                MagicSchool.Lightning => Element.Lightning,
                MagicSchool.Wind => Element.Wind,
                MagicSchool.Ice => Element.Ice,
                _ => Element.None,

            };

        }

        public static string ForceJoinGuild(AccountInfo account, GuildInfo guild)
        {
            GuildMemberInfo memberInfo = GuildMemberInfoList.CreateNewObject();

            memberInfo.Account = account;
            memberInfo.Guild = guild;
            memberInfo.Rank = guild.DefaultRank;
            memberInfo.JoinDate = Now;
            memberInfo.Permission = guild.DefaultPermission;
            account.ForceGuild = true;

            var info = memberInfo.ToClientInfo();
            if (info == null)
            {
                memberInfo.Delete();
                return $"加入行会时出现了内部错误，请反馈给管理员";
            }

            S.GuildUpdate update = memberInfo.Guild.GetUpdatePacket();
            update.Members.Add(info);

            account.Connection?.Player?.SendGuildInfo();
            account.Connection?.ReceiveChat(string.Format(account.Connection.Language.GuildJoinWelcome, "管理员"), MessageType.System);

            Broadcast(new S.GuildChanged { ObjectID = ObjectID, GuildName = memberInfo.Guild.GuildName, GuildRank = memberInfo.Rank });
            account.Connection?.Player?.AddAllObjects();



            foreach (GuildMemberInfo member in memberInfo.Guild.Members)
            {
                if (member.Account.Connection == null || member == memberInfo || member.Account.Connection.Player == null)
                    continue;

                member.Account.Connection.ReceiveChat(string.Format(member.Account.Connection.Language.GuildMemberJoined, "管理员", "新"), MessageType.System);
                member.Account.Connection.Player.Enqueue(update);

                member.Account.Connection.Player.AddAllObjects();
                member.Account.Connection.Player.ApplyGuildBuff();
            }

            account.Connection?.Player?.ApplyCastleBuff();
            account.Connection?.Player?.ApplyGuildBuff();
            return "";
        }
        public static void ForceLeaveGuild(AccountInfo account)
        {
            var guildMember = account.GuildMember;
            if (guildMember == null) return;

            var guild = guildMember.Guild;
            int index = guildMember.Index;

            guildMember.Guild = null;
            guildMember.Account = null;
            guildMember.Delete();

            account.ForceGuild = false;
            account.Connection?.ReceiveChat(account.Connection.Language.GuildLeave, MessageType.System);
            account.Connection?.Enqueue(new S.GuildInfo { ObserverPacket = false });

            Broadcast(new S.GuildChanged { ObjectID = ObjectID });
            account.Connection?.Player?.RemoveAllObjects();

            foreach (GuildMemberInfo member in guild.Members)
            {
                if (member.Account == null) continue;

                member.Account.Connection?.Player?.Enqueue(new S.GuildKick { Index = index, ObserverPacket = false });
                member.Account.Connection?.ReceiveChat(string.Format(member.Account.Connection.Language.GuildMemberLeave, ""), MessageType.System);

                member.Account.Connection?.Player?.RemoveAllObjects();
                member.Account.Connection?.Player?.ApplyGuildBuff();

            }

            account.Connection?.Player?.ApplyCastleBuff();
            account.Connection?.Player?.ApplyGuildBuff();
        }

        // ==================================================================================
        // 3.0.0.57：网页后台改动世界对象，必须回到主循环线程执行
        // 事故：后台“刷怪”按钮在 ASP.NET 请求线程里直接 MonsterObject.Spawn()，
        // Spawn 内部走 SEnvir.Objects.AddLast()（LinkedList，非线程安全），同时后台线程
        // 还在调用 SEnvir.Random（System.Random，非线程安全）。主循环每秒遍历 Objects 时
        // 撞上并发的链表写入 → 节点指针损坏 / 枚举器失效 → 每帧抛异常 → 单核 CPU 81.6%
        // 空转，不再处理任何网络包。玩家表现：全服同时掉线，重连一直失败，重启才恢复。
        // ==================================================================================
        /// <summary>
        /// 3.0.0.147：后台唯一的主线程写入口。
        /// DBCollection 的 Binding 是裸 BindingList/List，CreateNewObject 里的 Index 自增也不是原子操作，
        /// Web 线程直接 Add/Remove 会让主循环遍历抛「集合已修改」，并发自增还会撞号导致后台改的记录落到别人身上、
        /// 落库后不可逆。所有后台写操作一律经这里排队，由主循环执行完再返回。
        /// 注意：超时会返回 false 但委托仍在队列里，调用方必须据此提示，不要假定已执行。
        /// </summary>
        public static bool RunOnMainThread(Action action, int timeoutMs = 8000, string tag = "")
        {
            if (action == null) return false;

            // 已经站在主线程上（例如被别的命令回调进来）就直接跑，不能入队自锁。
            if (EnvirThreadId == Thread.CurrentThread.ManagedThreadId)
            {
                action();
                return true;
            }

            if (WebCommandQueue == null)
            {
                Log($"[Admin] 主线程写操作被拒（服务端未就绪）：{tag}");
                return false;
            }

            WebCommand cmd = new WebCommand { Command = CommandType.Invoke, Invoke = action };

            WebCommandQueue.Enqueue(cmd);

            var sw = System.Diagnostics.Stopwatch.StartNew();

            while (!cmd.Completed && sw.ElapsedMilliseconds < timeoutMs)
                Thread.Sleep(5);

            if (!cmd.Completed)
            {
                Log($"[Admin] 主线程 {timeoutMs}ms 内未执行，仍在队列中：{tag}");
                return false;
            }

            if (!cmd.Success)
                Log($"[Admin] 主线程写操作失败（{tag}）：{cmd.Result}");

            return cmd.Success;
        }

        /// <summary>
        /// 3.0.0.147：后台新建配置对象（NPC/任务/地图等）统一入口。
        /// DBCollection.CreateNewObject 内部是 `Index = ++Index` 再 `Binding.Add`，两步都不原子，
        /// 在 Web 线程调用会和主线程撞号，撞号后 FastFind 命中错对象，后台改的记录会落到别的对象上且落库不可逆。
        /// </summary>
        public static T CreateOnMainThread<T>(DBCollection<T> collection, string tag, int timeoutMs = 8000) where T : DBObject, new()
        {
            if (collection == null) return null;

            T created = null;

            RunOnMainThread(() => created = collection.CreateNewObject(), timeoutMs, tag);

            return created;
        }

        /// <summary>3.0.0.147：后台删除配置对象统一入口（从 Binding 摘除，必须主线程）。</summary>
        public static bool DeleteOnMainThread(DBObject obj, string tag, int timeoutMs = 8000)
        {
            if (obj == null) return false;

            return RunOnMainThread(() => obj.Delete(), timeoutMs, tag);
        }

        public static (bool success, string message) RunWebCommandOnMainThread(WebCommand cmd, int timeoutMs = 3000)
        {
            try
            {
                if (cmd == null) return (false, "指令为空");
                if (WebCommandQueue == null) return (false, "服务端尚未就绪，请稍后重试");

                WebCommandQueue.Enqueue(cmd);

                var sw = System.Diagnostics.Stopwatch.StartNew();

                while (!cmd.Completed && sw.ElapsedMilliseconds < timeoutMs)
                    System.Threading.Thread.Sleep(10);

                if (!cmd.Completed) return (false, "服务器繁忙，指令未在 " + (timeoutMs / 1000) + " 秒内执行，请稍后重试");

                return (cmd.Success, cmd.Result ?? "未知结果");
            }
            catch (Exception ex)
            {
                return (false, "指令投递失败：" + ex.Message);
            }
        }

        /// <summary>3.0.0.57：只在主循环线程内调用。</summary>
        public static bool WebSpawnMonster(WebCommand cmd)
        {
            try
            {
                if (cmd == null) return false;
                if (string.IsNullOrEmpty(cmd.CharacterName)) { cmd.Result = "未指定角色名"; return false; }

                PlayerObject player = Players?.FirstOrDefault(p =>
                    string.Equals(p?.Character?.CharacterName, cmd.CharacterName, StringComparison.OrdinalIgnoreCase));

                if (player == null) { cmd.Result = "角色不在线"; return false; }

                var monsters = MonsterInfoList?.Binding;
                if (monsters == null) { cmd.Result = "服务器数据未就绪"; return false; }

                MonsterInfo monsterInfo = monsters.FirstOrDefault(m => m != null && m.Index == cmd.MonsterIndex);
                if (monsterInfo == null) { cmd.Result = "怪物类型不存在"; return false; }

                var map = player.CurrentMap;
                if (map == null) { cmd.Result = "玩家当前地图不存在"; return false; }

                var mapInfo = map.Info;
                if (mapInfo == null) { cmd.Result = "玩家当前地图信息缺失"; return false; }

                int count = cmd.Count < 1 ? 1 : (cmd.Count > 100 ? 100 : cmd.Count);
                int range = cmd.Range < 1 ? 3 : (cmd.Range > 20 ? 20 : cmd.Range);

                int spawned = 0;

                for (int i = 0; i < count; i++)
                {
                    var mob = MonsterObject.GetMonster(monsterInfo);
                    if (mob == null) continue;

                    Point location = Point.Empty;
                    bool found = false;

                    for (int attempt = 0; attempt < 20 && !found; attempt++)
                    {
                        int offsetX = Random.Next(-range, range + 1);
                        int offsetY = Random.Next(-range, range + 1);
                        int sx = player.CurrentLocation.X + offsetX;
                        int sy = player.CurrentLocation.Y + offsetY;

                        if (sx < 0 || sy < 0 || sx >= map.Width || sy >= map.Height) continue;

                        var testPoint = new Point(sx, sy);
                        var cell = map.GetCell(testPoint);

                        if (cell != null && cell.Movements == null)
                        {
                            location = testPoint;
                            found = true;
                        }
                    }

                    if (!found) continue;

                    if (mob.Spawn(mapInfo, location)) spawned++;
                }

                if (spawned == 0) { cmd.Result = "无法在玩家附近生成怪物（周围格子被占用）"; return false; }

                cmd.Result = $"成功在 {player.Character?.CharacterName} 附近召唤了 {spawned}/{count} 只 {monsterInfo.MonsterName}";
                Log($"[Admin] 召唤怪物: {monsterInfo.MonsterName} x{spawned} 在玩家 {cmd.CharacterName} 附近");
                return true;
            }
            catch (Exception ex)
            {
                cmd.Result = "刷怪失败：" + ex.Message;
                return false;
            }
        }

        /// <summary>3.0.0.57：只在主循环线程内调用。</summary>
        public static bool WebKillMapMonsters(WebCommand cmd)
        {
            try
            {
                if (cmd == null) return false;
                if (string.IsNullOrEmpty(cmd.CharacterName)) { cmd.Result = "未指定角色名"; return false; }

                PlayerObject player = Players?.FirstOrDefault(p =>
                    string.Equals(p?.Character?.CharacterName, cmd.CharacterName, StringComparison.OrdinalIgnoreCase));

                if (player == null) { cmd.Result = "角色不在线"; return false; }

                var map = player.CurrentMap;
                if (map == null) { cmd.Result = "玩家当前地图不存在"; return false; }

                var monsters = map.Objects?.OfType<MonsterObject>().ToList() ?? new List<MonsterObject>();
                int killed = 0;

                foreach (var monster in monsters)
                {
                    if (monster == null || monster.Dead) continue;

                    monster.Die();
                    killed++;
                }

                cmd.Result = $"已清除玩家 {cmd.CharacterName} 所在地图的 {killed} 只怪物";
                Log($"[Admin] 清除地图怪物: {map.Info?.Description} 共 {killed} 只");
                return true;
            }
            catch (Exception ex)
            {
                cmd.Result = "清除失败：" + ex.Message;
                return false;
            }
        }

        // ==================================================================================
        // 3.0.0.99：后台地图页的「刷怪设置」——新增/修改/删除刷新点。
        // 改动会同时写库（RespawnInfo）和运行时列表（Spawns），改完立即生效，不用重启。
        // 依然只在主循环线程里执行：Spawns 是主循环每秒遍历的 List，跨线程写会破坏枚举。
        // ==================================================================================
        /// <summary>3.0.0.99：只在主循环线程内调用。新增或修改一条刷新点。</summary>
        public static bool WebRespawnSave(WebCommand cmd)
        {
            try
            {
                if (cmd == null) return false;

                var monsters = MonsterInfoList?.Binding;
                var respawns = RespawnInfoList?.Binding;
                var regions = MapRegionList?.Binding;
                if (monsters == null || respawns == null || regions == null) { cmd.Result = "服务器数据未就绪"; return false; }

                MonsterInfo monster = monsters.FirstOrDefault(m => m != null && m.Index == cmd.MonsterIndex);
                if (monster == null) { cmd.Result = "怪物不存在"; return false; }

                MapRegion region = null;

                // regionIndex > 0：用现成区域；= 0：按矩形坐标新建一个刷怪区
                if (cmd.RegionIndex > 0)
                {
                    region = regions.FirstOrDefault(r => r != null && r.Index == cmd.RegionIndex);
                    if (region == null) { cmd.Result = "刷怪范围不存在"; return false; }
                }
                else
                {
                    var mapInfo = MapInfoList?.Binding?.FirstOrDefault(m => m != null && m.Index == cmd.MapIndex);
                    if (mapInfo == null) { cmd.Result = "地图不存在"; return false; }

                    var map = GetMap(mapInfo);
                    if (map == null) { cmd.Result = "地图未加载"; return false; }

                    int x1 = Math.Min(cmd.RectX1, cmd.RectX2), x2 = Math.Max(cmd.RectX1, cmd.RectX2);
                    int y1 = Math.Min(cmd.RectY1, cmd.RectY2), y2 = Math.Max(cmd.RectY1, cmd.RectY2);

                    if (x1 < 0 || y1 < 0) { cmd.Result = "坐标不能为负"; return false; }
                    if (x2 >= map.Width || y2 >= map.Height) { cmd.Result = $"坐标超出地图范围（地图 {map.Width}x{map.Height}）"; return false; }
                    if (x2 < x1 || y2 < y1) { cmd.Result = "坐标区间无效"; return false; }

                    long area = (long)(x2 - x1 + 1) * (y2 - y1 + 1);
                    if (area > 20000) { cmd.Result = $"范围太大（{area} 格），请控制在 20000 格以内"; return false; }

                    var newRegion = MapRegionList.CreateNewObject();
                    if (newRegion == null) { cmd.Result = "创建刷怪区失败"; return false; }

                    var points = new List<Point>();
                    for (int y = y1; y <= y2; y++)
                        for (int x = x1; x <= x2; x++)
                            points.Add(new Point(x, y));

                    newRegion.Map = mapInfo;
                    newRegion.Description = $"刷怪区 {x1},{y1}-{x2},{y2}";
                    newRegion.PointRegion = points.ToArray();
                    newRegion.Size = points.Count;
                    newRegion.CreatePoints(map.Width);

                    region = newRegion;
                }

                RespawnInfo info;
                bool isNew = cmd.RespawnIndex <= 0;
                if (isNew)
                {
                    info = RespawnInfoList.CreateNewObject();
                    if (info == null) { cmd.Result = "创建刷新点失败"; return false; }
                }
                else
                {
                    info = respawns.FirstOrDefault(r => r != null && r.Index == cmd.RespawnIndex);
                    if (info == null) { cmd.Result = "刷新点不存在"; return false; }
                }

                int oldRegionIndex = info.Region?.Index ?? 0;
                int oldMonsterIndex = info.Monster?.Index ?? 0;

                info.Monster = monster;
                info.Region = region;
                info.Count = cmd.Count < 1 ? 1 : cmd.Count;
                info.Delay = cmd.Delay < 1 ? 60 : cmd.Delay;
                info.EventSpawn = cmd.EventSpawn;
                info.Announce = cmd.Announce;
                info.DropSet = cmd.DropSet;
                info.EasterEventChance = cmd.EasterEventChance < 0 ? 0 : cmd.EasterEventChance;

                // 运行时同步：改了怪物或范围必须重建 SpawnInfo（CurrentMap 是构造时算好的）
                var existing = Spawns.FirstOrDefault(x => x != null && x.Info == info);
                if (isNew)
                {
                    Spawns.Add(new SpawnInfo(info));
                }
                else if (existing != null && (oldRegionIndex != region.Index || oldMonsterIndex != monster.Index))
                {
                    Spawns.Remove(existing);
                    Spawns.Add(new SpawnInfo(info));
                }

                cmd.Result = $"{(isNew ? "新增" : "修改")}成功：{monster.MonsterName} 在「{region.ServerDescription}」每次刷 {info.Count} 只，间隔 {info.Delay} 分钟";
                Log($"[Admin] 刷新点{(isNew ? "新增" : "修改")}: {monster.MonsterName}[{monster.Index}] @ {region.ServerDescription} x{info.Count} 间隔{info.Delay}分 活动刷怪={info.EventSpawn} 公告={info.Announce}");
                return true;
            }
            catch (Exception ex)
            {
                cmd.Result = "保存刷新点失败：" + ex.Message;
                return false;
            }
        }

        /// <summary>3.0.0.99：只在主循环线程内调用。删除一条刷新点（已刷出来的怪留在原地，死后不再补）。</summary>
        public static bool WebRespawnDelete(WebCommand cmd)
        {
            try
            {
                if (cmd == null) return false;

                var respawns = RespawnInfoList?.Binding;
                if (respawns == null) { cmd.Result = "服务器数据未就绪"; return false; }

                var info = respawns.FirstOrDefault(r => r != null && r.Index == cmd.RespawnIndex);
                if (info == null) { cmd.Result = "刷新点不存在"; return false; }

                string desc = $"{info.MonsterName} @ {info.RegionName}";

                var existing = Spawns.FirstOrDefault(x => x != null && x.Info == info);
                if (existing != null) Spawns.Remove(existing);

                info.Delete();

                cmd.Result = $"已删除刷新点：{desc}";
                Log($"[Admin] 刷新点删除: {desc}");
                return true;
            }
            catch (Exception ex)
            {
                cmd.Result = "删除刷新点失败：" + ex.Message;
                return false;
            }
        }

        /// <summary>
        /// 3.0.0.107：后台「提升等级 / 设置转生」。只在主循环线程内调用。
        /// 以前这段逻辑直接跑在后台 HTTP 请求线程里，player.LevelUp() / RefreshStats() 会重建
        /// Stats、Buffs 等集合；主循环正在 Packet.WriteObject 里遍历同一个 SortedSet 时被改，
        /// 抛 InvalidOperationException，该玩家的连接当场断掉（表现就是「后台一提交就掉线」）。
        /// 现在统一走 WebCommandQueue，由主线程执行。
        /// </summary>
        public static bool WebLevelUpPlayer(WebCommand cmd)
        {
            try
            {
                if (cmd == null) return false;
                if (string.IsNullOrEmpty(cmd.CharacterName)) { cmd.Result = "未指定角色名"; return false; }

                PlayerObject player = Players?.FirstOrDefault(p =>
                    string.Equals(p?.Character?.CharacterName, cmd.CharacterName, StringComparison.OrdinalIgnoreCase));

                if (player?.Character == null) { cmd.Result = "角色不在线"; return false; }

                int levels = cmd.Levels;
                bool hasRebirth = cmd.HasRebirth;
                int rebirth = cmd.Rebirth;

                if (levels < 0) { cmd.Result = "提升等级数不能为负数"; return false; }
                if (levels == 0 && !hasRebirth) { cmd.Result = "提升等级数和转生等级至少要填一项"; return false; }

                int maxRebirth = Config.最高转生次数;
                if (hasRebirth && (rebirth < 0 || rebirth > maxRebirth))
                {
                    cmd.Result = $"转生等级必须在 0-{maxRebirth} 之间";
                    return false;
                }

                var ops = new List<string>();
                int currentLevel = player.Level;

                if (levels > 0)
                {
                    int newLevel = currentLevel + levels;
                    int maxLevel = Config.MaxLevel;

                    if (newLevel > maxLevel)
                    {
                        cmd.Result = $"等级不能超过{maxLevel}（当前{currentLevel}级，尝试提升到{newLevel}级）";
                        return false;
                    }

                    player.Level = newLevel;
                    player.LevelUp();
                    ops.Add($"等级 {currentLevel} → {player.Level}");
                }

                if (hasRebirth)
                {
                    int oldRebirth = player.Stats[Stat.Rebirth];
                    player.Character.Rebirth = rebirth;
                    player.RefreshStats();

                    // 名字色必须在这里主动推给客户端。
                    // StartProcess 里的广播靠「oldColour != NameColour」触发：
                    // 如果先调 ProcessNameColour() 把字段改了，差异就没了，
                    // 客户端永远收不到 ObjectNameColour —— 表现就是排行榜已是新转生、名字还是白的。
                    player.ProcessNameColour();
                    var colourPacket = new S.ObjectNameColour { ObjectID = player.ObjectID, Colour = player.NameColour };
                    player.Enqueue(colourPacket);    // 自己（Broadcast 不含 SeenByPlayers 里的自己）
                    player.Broadcast(colourPacket);  // 同屏其他人

                    ops.Add($"转生 {oldRebirth} → {player.Stats[Stat.Rebirth]}");
                }

                cmd.NewLevel = player.Level;
                cmd.NewRebirth = player.Stats[Stat.Rebirth];
                cmd.Result = $"已修改 {cmd.CharacterName}：{string.Join("，", ops)}";
                Log($"[Admin] 后台改等级/转生: {cmd.CharacterName} {string.Join("，", ops)}");
                return true;
            }
            catch (Exception ex)
            {
                cmd.Result = "修改失败：" + ex.Message;
                return false;
            }
        }
    }

    public class WebCommand
    {
        public CommandType Command { get; set; }
        public AccountInfo Account { get; set; }

        // 3.0.0.57：网页后台“刷怪 / 清怪”的参数。
        // 以前这些按钮在自己的请求线程里直接操作 SEnvir.Objects（LinkedList）和 SEnvir.Random，
        // 两者都不是线程安全的。主循环正在遍历怪物链表时被后台线程插进去，
        // 链表结构被写坏，主循环随后每帧抛异常、单核 CPU 打满、所有玩家瞬间掉线且连不回来。
        // 现在参数走这条队列，由主循环自己的线程执行，结果写回这里。
        public string CharacterName { get; set; }
        public int MonsterIndex { get; set; }
        public int Count { get; set; }
        public int Range { get; set; }

        // 3.0.0.99：地图页「刷怪设置」参数（RespawnSave / RespawnDelete）。
        // Delay 单位是分钟（服务端 SpawnInfo.DoSpawn 里按 Info.Delay * 60 秒计算）；
        // Delay >= 1000000 表示「每天固定时刻」，时刻 = Delay - 1000000 分钟。
        public int RespawnIndex { get; set; }
        public int RegionIndex { get; set; }
        public int MapIndex { get; set; }
        public int Delay { get; set; }
        public bool EventSpawn { get; set; }
        public bool Announce { get; set; }
        public int DropSet { get; set; }
        public int EasterEventChance { get; set; }
        public int RectX1 { get; set; }
        public int RectY1 { get; set; }
        public int RectX2 { get; set; }
        public int RectY2 { get; set; }

        // 3.0.0.107：在线玩家「提升等级 / 设置转生」参数与回写结果。
        public int Levels { get; set; }
        public int Rebirth { get; set; }
        public bool HasRebirth { get; set; }
        public int NewLevel { get; set; }
        public int NewRebirth { get; set; }

        // 3.0.0.147：后台通用写操作。后台页面不再在自己的请求线程里直接改内存集合，
        // 统一把「要做的改动」包成委托丢进这条队列，由主循环线程执行。
        public Action Invoke;

        public volatile bool Completed;
        public volatile bool Success;
        public volatile string Result;

        public WebCommand()
        {
        }

        public WebCommand(CommandType command, AccountInfo account)
        {
            Command = command;
            Account = account;
        }
    }

    public enum CommandType
    {
        None,
        Activation,
        PasswordReset,
        AccountDelete,
        SpawnMonster,
        KillMapMonsters,
        RespawnSave,
        RespawnDelete,
        LevelUpPlayer,
        Invoke
    }

    public sealed class IPNMessage
    {
        public string Message { get; set; }
        public bool Verified { get; set; } //Ensures Paypal sent it
        public string FileName { get; set; }
        public bool Duplicate { get; set; }
    }
}

