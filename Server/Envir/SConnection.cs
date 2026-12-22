using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Sockets;
using System.Threading;
using Library;
using Library.Network;
using Library.SystemModels;
using Server.DBModels;
using Server.Envir.Translations;
using Zircon.Server.Models;
using G = Library.Network.GeneralPackets;
using C = Library.Network.ClientPackets;
using S = Library.Network.ServerPackets;
using System.Security.Principal;
using Library.Network.ClientPackets;
using System.Numerics;
using System.Text;

namespace Server.Envir
{

    public sealed class SConnection : BaseConnection
    {
        private static int SessionCount;
        private bool Upgrading = false;

        // 客户端更新文件的流式发送状态。
        // 老实现是把整个文件切成所有 512KB 包一次性 Enqueue 到 SendList：
        // 6MB 的文件没问题，但整包客户端分卷有 1.19GB —— 那个写法会直接吃掉 1.19GB 内存把服务端压垮。
        // 改成每帧只推 2 个包，队列积压超过 8 个就暂停，内存占用恒定在几 MB。
        private FileStream UpgradeStream;
        private string UpgradeKey;
        private int UpgradeIndex;
        private int UpgradeTotal;
        private int _pumpLog;
        private int _pumpCount;
        private DateTime _debugNext;

        protected override TimeSpan TimeOutDelay
        {
            // 2.2.5：假人假连接不参与玩家心跳超时。建角色（SpawnBot）会长时间占用主循环，
            // 期间 BotManager.Update 无法刷新 UpdateTimeOut，导致刚上线的假人被判定 TimedOut 踢下线，
            // 再被 Reconcile 补位重复上线（同账号两个会话）。
            get
            {
                if (IsFakeBot) return TimeSpan.FromHours(24);

                // 下发客户端整包期间客户端全程不发包，用普通超时会被判成掉线中途掐断
                if (Upgrading) return TimeSpan.FromMinutes(30);

                return Config.TimeOut;
            }
        }

        /// <summary>2.2.5：由 BotManager.CreateFakeConnection 创建的假连接，恒不超时</summary>
        public bool IsFakeBot { get; set; }

        private DateTime PingTime;
        private bool PingSent;
        private int PingMissed;

        /// <summary>C166：心跳实际发出的时刻。原来直接用「下一次发送时刻」PingTime 去算往返，
        /// 算出来是负数（日志里那个 Ping -2492ms），诊断完全失真。</summary>
        private DateTime PingSendTime = DateTime.MinValue;
        /// <summary>C163：真人连接最后一次收到客户端包的时间，用于下线诊断（定位“服务端静默导致客户端15秒超时”）。</summary>
        public DateTime LastPacketReceived { get; private set; } = DateTime.MinValue;
        public int PendingSendCount => SendList?.Count ?? 0;
        public bool PingOutstanding => PingSent;
        public int Ping { get; private set; }

        public GameStage Stage { get; set; }
        public AccountInfo Account { get; set; }
        public PlayerObject Player { get; set; }
        public string IPAddress { get; private set; }
        public int SessionID { get; private set; }

        public SConnection Observed;
        public List<SConnection> Observers = new List<SConnection>();

        public List<AuctionInfo> MPSearchResults = new List<AuctionInfo>();
        public HashSet<AuctionInfo> VisibleResults = new HashSet<AuctionInfo>();

        public StringMessages Language { get; set; }

        public SConnection(TcpClient client, string realIp) : base(client)
        {
            IPAddress = realIp;
            SessionID = ++SessionCount;


            Language = (StringMessages) ConfigReader.ConfigObjects[typeof(EnglishMessages)]; //Todo Language Selections

            OnException += (o, e) =>
            {
                // 2.2.7：玩家强退/网络抖动属正常现象，只记一行日志，不再刷 Errors.txt 堆栈
                if (e is SocketException)
                {
                    SEnvir.Log($"网络崩溃: 账号={(Account != null ? Account.EMailAddress : "empty")}, 角色={(Player != null ? Player.Name : "empty")}.");
                    return;
                }

                if (e is IOException || e is ObjectDisposedException)
                {
                    SEnvir.Log($"连接中断: 账号={(Account != null ? Account.EMailAddress : "empty")}, 角色={(Player != null ? Player.Name : "empty")} ({e.GetType().Name}).");
                    return;
                }

                SEnvir.Log(string.Format("崩溃: 账号={0}, 角色={1}.", (Account != null ? Account.EMailAddress : "empty"), Player != null ? Player.Name : "empty"));
                SEnvir.Log(e.ToString());

                if (e.StackTrace != null)
                    SEnvir.Log(e.StackTrace.ToString());

                File.AppendAllText("./datas/Errors.txt", (e.StackTrace ?? e.ToString()) + Environment.NewLine);
            };

            SEnvir.Log(string.Format("[连接] IP:{0}", IPAddress));

            // C166：TCP 层保活。客户端/家用路由器侧的 NAT 会把长时间无载荷的会话当空闲回收，
            // 回收时给两端各回一个 RST（就是那串「网络崩溃 + 客户端远程主机强迫关闭」）。
            // 服务端也开 keepalive，双向都有零载荷探测，中间设备不会把这条会话判死。
            try
            {
                Client.NoDelay = true;
                Client.Client.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.KeepAlive, true);

                // Windows 走 IOControl，Linux（容器）走 TcpKeepAliveTime 系列；
                // IOControlCode.KeepAliveValues 在 Linux 上会抛 PlatformNotSupported，必须分开。
                if (System.Runtime.InteropServices.RuntimeInformation.IsOSPlatform(System.Runtime.InteropServices.OSPlatform.Windows))
                {
                    byte[] ka = new byte[12];
                    BitConverter.GetBytes(30000).CopyTo(ka, 0);
                    BitConverter.GetBytes(5000).CopyTo(ka, 4);
                    BitConverter.GetBytes(1).CopyTo(ka, 8);

                    Client.Client.IOControl(IOControlCode.KeepAliveValues, ka, null);
                }
                else
                {
                    Client.Client.SetSocketOption(SocketOptionLevel.Tcp, SocketOptionName.TcpKeepAliveTime, 30);      // 空闲 30 秒
                    Client.Client.SetSocketOption(SocketOptionLevel.Tcp, SocketOptionName.TcpKeepAliveInterval, 5);   // 间隔 5 秒
                    Client.Client.SetSocketOption(SocketOptionLevel.Tcp, SocketOptionName.TcpKeepAliveRetryCount, 3); // 3 次探测
                }
            }
            catch (Exception ex)
            {
                SEnvir.Log($"[连接] 设置 TCP KeepAlive 失败：{ex.Message}");
            }

            UpdateTimeOut();
            BeginReceive();

            Enqueue(new G.Connected());
        }

        public override void Disconnect()
        {
            // 必须先关流再判断 Connected：socket 先断时 Connected 已经是 false，
            // 提前 return 会把 Upgrading 永远留在 true，之后这个连接再也不可能下发文件。
            CloseUpgrade();

            if (!Connected) return;

            base.Disconnect();

            CleanUp();

            if (!SEnvir.Connections.Contains(this))
                throw new InvalidOperationException("Connection was not found in list");

            SEnvir.Connections.Remove(this);
            SEnvir.IPCount[IPAddress]--;
            SEnvir.DBytesSent += TotalBytesSent;
            SEnvir.DBytesReceived += TotalBytesReceived;
        }

        public override void SendDisconnect(Packet p)
        {
            base.SendDisconnect(p);

            CleanUp();
        }
        public override void TryDisconnect()
        {
            if (Stage == GameStage.Game)
            {
                if (SEnvir.Now >= Player.CombatTime.AddSeconds(10))
                {
                    Disconnect();
                    return;
                }

                if (!Disconnecting)
                {
                    Disconnecting = true;
                    TimeOutTime = Time.Now.AddSeconds(2);
                }

                if (SEnvir.Now <= TimeOutTime) return;
            }

            Disconnect();
        }
        public override void TrySendDisconnect(Packet p)
        {
            if (Stage == GameStage.Game)
            {
                if (SEnvir.Now >= Player.CombatTime.AddSeconds(10))
                {
                    Disconnect();
                    return;
                }

                if (!Disconnecting)
                {
                    base.SendDisconnect(p);

                    TimeOutTime = Time.Now.AddSeconds(2);
                }

                if (SEnvir.Now <= TimeOutTime) return;

            }

            SendDisconnect(p);
        }

        public void EndObservation()
        {
            Observed.Observers.Remove(this);
            Observed = null;

            if (Account != null)
            {
                Stage = GameStage.Select;
                Enqueue(new S.GameLogout { Characters = Account.GetSelectInfo() });
            }
            else
            {
                Stage = GameStage.Login;
                Enqueue(new S.SelectLogout());
            }
        }
        public void CleanUp()
        {
            Stage = GameStage.Disconnected;

            if (Account != null && Account.Connection == this)
            {
                Account.TempAdmin = false;
                Account.Connection = null;
            }

            Account = null;
            if (Player != null)
                Player.StopGame();
            Player = null;

            if (Observed != null && Observed.Observers != null)
                Observed.Observers.Remove(this);
            Observed = null;

            //   ItemList.Clear();
            //    MagicList.Clear();
        }
        /// <summary>3.0.0.45：Stage 声称在游戏内、但 Player/Character 已失效（真人下线清理中、旁观错位、
        /// 重建中的残留对象）时，任何游戏内 handler 都会裸空引用。原来这些异常被 ProcessPacket 的 catch
        /// 静默吞掉、连接又不断，玩家表现就是“点什么都没反应”（历史卡死就是这样）。
        /// 这里统一拦一道：退回选人界面并断开，让客户端走正常重连，而不是留一个半死连接。</summary>
        protected override void ProcessPacket(Packet p)
        {
            if (!IsFakeBot) LastPacketReceived = SEnvir.Now;

            if (Stage == GameStage.Game && Player?.Character == null)
            {
                SEnvir.Log("[连接] Stage=Game 但 Player 已失效，丢弃包 " + (p == null ? "null" : p.GetType().Name) + " 并断开连接，客户端可重连。");

                try { Stage = GameStage.Select; } catch { }
                try { Disconnect(); } catch { }

                return;
            }

            base.ProcessPacket(p);
        }

        public override void Process()
        {
            // C163：心跳不再等上一跳的回包。原实现是「发一跳、等回包才发下一跳」（!PingSent），
            // 一旦某一跳的回包在客户端没被处理/丢在途上，这条连接就再也不会发心跳；
            // 玩家如果正处在静默状态（站桩挂机、附近没有其它人），客户端 15 秒收不到任何包就自判超时下线，
            // 服务端这边什么都不会记 —— 这就是“莫名断线、服务端日志无异常”的来源。
            // 现在改成按 PingDelay 无条件发，缺跳只累计 PingMissed 做诊断。
            if (SEnvir.Now >= PingTime && Stage != GameStage.None)
            {
                if (PingSent && !IsFakeBot)
                {
                    PingMissed++;

                    if (PingMissed == 1 || PingMissed % 10 == 0)
                        SEnvir.Log($"[心跳] {Account?.EMailAddress ?? "空"}-{Player?.Name ?? "空"} 上一跳未回，已连续 {PingMissed} 跳无回包（继续发送，不断线）。");
                }

                PingTime = SEnvir.Now + Config.PingDelay;
                PingSent = true;
                PingSendTime = SEnvir.Now;
                Enqueue(new G.Ping { ObserverPacket = false });
            }

            if (!Disconnecting && ReceiveList.Count > Config.MaxPacket)
            {
                Dictionary<Type, uint> dict = new Dictionary<Type, uint>();
                foreach(var pack in ReceiveList)
                {
                    if (pack == null) continue;

                    if (!dict.TryGetValue(pack.PacketType, out uint counter))
                    {
                        dict.Add(pack.PacketType, 1);
                        continue;
                    }

                    counter++;
                    dict[pack.PacketType] = counter;
                }

                StringBuilder sb = new StringBuilder();
                foreach(var pair in dict)
                {
                    if (sb.Length<= 0) sb.Append($"[{pair.Key.FullName}]x{pair.Value}");
                    else sb.Append($"、[{pair.Key.FullName}]x{pair.Value}");
                }

                dict.Clear();


                var checknum = Account?.LastSum ?? "";
                SEnvir.Log($"网络包太多，断开用户连接：账号={Account?.EMailAddress ?? "空"} 角色={Player?.Character?.CharacterName ?? "空"} IP={IPAddress} 验证码={Account?.LastSum ?? ""}");
                SEnvir.Log($"积压的网络包共有 {ReceiveList.Count} 个：{sb.ToString()}");
                sb.Clear();

                TryDisconnect();
                SEnvir.IPBlocks[IPAddress] = SEnvir.Now.Add(Config.PacketBanTime);


                for (int i = SEnvir.Connections.Count - 1; i >= 0; i--)
                {
                    var con = SEnvir.Connections[i];
                    if (con == null || con.Account == null)
                        continue;

                    if (!string.IsNullOrEmpty(checknum) && con.Account.LastSum == checknum)
                    {
                        SEnvir.Log($"断开相同验证码的连接 账号={con.Account} 角色={con.Player?.Character?.CharacterName ?? ""}");
                        SEnvir.Connections[i].TryDisconnect();
                    }
                    else if (con.IPAddress == IPAddress)
                    {
                        SEnvir.Log($"断开相同IP的连接 账号={con.Account} 角色={con.Player?.Character?.CharacterName ?? ""}");
                        SEnvir.Connections[i].TryDisconnect();
                    }
                }
            }

            // 客户端下载大文件时全程不发包，如果不主动刷新就会被判成 60 秒超时、
            // 进而走进 Process 的超时分支直接 return —— 数据发到一半就永远停了。
            if (Upgrading || SendList.Count > 0)
                UpdateTimeOut();

            if (DateTime.Now >= _debugNext)
            {
                _debugNext = DateTime.Now.AddSeconds(10);

                if (Upgrading)
                    SEnvir.Log($"[{IPAddress}] 下发中 {UpgradeKey} {UpgradeIndex}/{UpgradeTotal} 队列={SendList.Count}");
            }

            // 客户端更新数据按帧推进；必须在 base.Process()（真正发送）之前入队
            PumpUpgrade();

            base.Process();
        }

        public override void Enqueue(Packet p)
        {
            base.Enqueue(p);

            if (p == null || !p.ObserverPacket) return;

            foreach (SConnection observer in Observers)
                observer.Enqueue(p);
        }

        public void ReceiveChat(string text, MessageType type, uint objectID = 0)
        {

            switch (Stage)
            {
                case GameStage.Game:
                case GameStage.Observer:
                    Enqueue(new S.Chat
                    {
                        Text = text,
                        Type = type,
                        ObjectID = objectID, // && type != guild

                        ObserverPacket = false,
                    });
                    break;
                default:
                    return;
            }
        }

        public void Process(C.SelectLanguage p)
        {
            switch (p.Language.ToUpper())
            {
                case "ENGLISH":
                    Language = (StringMessages)ConfigReader.ConfigObjects[typeof(EnglishMessages)]; //Todo Language Selections
                    break;
                case "CHINESE":
                    Language = (StringMessages)ConfigReader.ConfigObjects[typeof(ChineseMessages)]; //Todo Language Selections
                    break;
            }

            var packet = new S.CheckClientHash()
            {
                ClientFileHash = new List<ClientUpgradeItem>(),
            };

            foreach (var pair in SEnvir.ClientFileHash)
            {
                packet.ClientFileHash.Add(pair.Value);
            }

            Enqueue(packet);
        }
        public void Process(G.Disconnect p)
        {
            Disconnecting = true;
        }
        public void Process(G.Connected p)
        {
            //if (Config.CheckVersion)
            //{
            //    Enqueue(new G.CheckVersion());
            //    return;
            //}

            Stage = GameStage.Login;
            Enqueue(new G.GoodVersion());
        }
        public void Process(G.Version p)
        {
            if (Stage != GameStage.None) return;

            //if (!Functions.IsMatch(Config.ClientHash, p.ClientHash))
            //{
            //    SendDisconnect(new G.Disconnect { Reason = DisconnectReason.WrongVersion });
            //    return;
            //}

            Stage = GameStage.Login;
            Enqueue(new G.GoodVersion());
        }
        public void Process(G.Ping p)
        {
            if (Stage == GameStage.None) return;

            // C166：往返只按「这跳实际发出的时刻」算，PingTime 是下一次发送时刻，不能再拿来当发送点。
            int ping = -1;

            if (PingSendTime != DateTime.MinValue)
            {
                double ms = (SEnvir.Now - PingSendTime).TotalMilliseconds;

                if (ms >= 0 && ms < 60000) ping = (int)(ms / 2);
            }

            PingSent = false;
            PingSendTime = DateTime.MinValue;
            PingTime = SEnvir.Now + Config.PingDelay;

            Ping = ping;
            Enqueue(new G.PingResponse { Ping = Ping, ObserverPacket = false });
        }
        public void Process(C.UpgradeClient p)
        {
            // 同一个连接正常只会串行请求下一个分卷；如果还留着上一份的流，说明上一次没收尾干净，
            // 直接抢占重来，否则这个连接就彻底卡死在这一步了。
            CloseUpgrade();

            if (SEnvir.ClientFileHash.Count <= 0)
            {
                Enqueue(new S.UpgradeClient()
                {
                    FileKey = p.FileKey,
                    TotalSize = 0,
                    Datas = [0],
                });
                return;
            }

            if (string.IsNullOrEmpty(p.FileKey))
            {
                SEnvir.Log($"客户端请求更新的文件名为空 FileKey={p.FileKey}");
                Enqueue(new S.UpgradeClient()
                {
                    FileKey = p.FileKey,
                    TotalSize = 0,
                    Datas = [0],
                });
                return;
            }

            if (!SEnvir.ClientFileHash.ContainsKey(p.FileKey) && !SEnvir.ClientFullHash.ContainsKey(p.FileKey))
            {
                SEnvir.Log($"更新清单中没有找到请求的文件：{p.FileKey}");

                Enqueue(new S.UpgradeClient()
                {
                    FileKey = p.FileKey,
                    TotalSize = 0,
                    Datas = [0],
                });
                return;
            }

            string filename;
            if (!SEnvir.ClientFileSource.TryGetValue(p.FileKey, out filename) &&
                !SEnvir.ClientFullSource.TryGetValue(p.FileKey, out filename))
                filename = Path.Combine(Config.ClientPath, p.FileKey);
            if (!File.Exists(filename))
            {
                SEnvir.Log($"请求更新的文件找不到对应的实体文件：FileKey={p.FileKey} {filename}");

                Enqueue(new S.UpgradeClient()
                {
                    FileKey = p.FileKey,
                    TotalSize = 0,
                    Datas = [0],
                });
                return;
            }

            SEnvir.Log($"[{IPAddress}] 请求更新 {p.FileKey} ...");

            CloseUpgrade();

            try
            {
                UpgradeStream = File.OpenRead(filename);
                UpgradeKey = p.FileKey;
                UpgradeIndex = 0;
                UpgradeTotal = (int)Math.Min(UpgradeStream.Length, int.MaxValue);
                Upgrading = true;

                // 立刻推第一批，客户端能马上看到进度
                PumpUpgrade();
            }
            catch (Exception ex)
            {
                SEnvir.Log($"[{IPAddress}] 打开待更新文件失败：{filename} {ex.Message}");
                CloseUpgrade();

                Enqueue(new S.UpgradeClient()
                {
                    FileKey = p.FileKey,
                    TotalSize = 0,
                    Datas = [0],
                });
            }
        }

        /// <summary>
        /// 3.0.0.51：客户端全量对比更新 —— 只把未压缩干净全量客户端目录的完整清单发下去。
        /// 登录握手不会走这里，旧客户端也永远不会发这个包，所以对现有玩家零影响。
        /// </summary>
        public void Process(C.ClientFullCheck p)
        {
            // 3.0.0.52：按 60 秒节流重扫目录后再下发，换过文件不用重启服务端
            List<ClientUpgradeItem> items = SEnvir.GetClientFullItems();

            if (items.Count <= 0)
            {
                // 服务端还没准备全量目录：回一个空清单，让客户端明确提示而不是干等
                Enqueue(new S.ClientFullHash
                {
                    ClientFileHash = new List<ClientUpgradeItem>(),
                    RootTag = "",
                });

                SEnvir.Log($"[{IPAddress}] 请求全量清单，但服务端尚未准备 datas/ClientRoot");
                return;
            }

            SEnvir.Log($"[{IPAddress}] 下发全量客户端清单：{items.Count} 项（{SEnvir.ClientFullTag}）");

            Enqueue(new S.ClientFullHash
            {
                ClientFileHash = items,
                RootTag = SEnvir.ClientFullTag,
            });
        }

        /// <summary>3.0.0.52：拉模式分块下载 —— 客户端要哪一块就只回哪一块，回完立刻关文件。
        /// 推送模式在整包 1.19 GB 时会把客户端接收缓冲压满、也容易和服务端帧循环抢带宽；
        /// 拉模式一问一答天然有流控，中途断了还能按 offset 续传。</summary>
        public void Process(C.ClientChunk p)
        {
            if (p == null || string.IsNullOrEmpty(p.FileKey))
            {
                EnqueueEmptyChunk(p == null ? "" : p.FileKey, 0);
                return;
            }

            if (!SEnvir.ClientFileHash.ContainsKey(p.FileKey) && !SEnvir.ClientFullHash.ContainsKey(p.FileKey))
            {
                SEnvir.Log($"[{IPAddress}] 分块请求的文件不在清单中：{p.FileKey}");
                EnqueueEmptyChunk(p.FileKey, p.StartIndex);
                return;
            }

            string filename;
            if (!SEnvir.ClientFileSource.TryGetValue(p.FileKey, out filename) &&
                !SEnvir.ClientFullSource.TryGetValue(p.FileKey, out filename))
                filename = Path.Combine(Config.ClientPath, p.FileKey);

            if (!File.Exists(filename))
            {
                SEnvir.Log($"[{IPAddress}] 分块请求找不到实体文件：{p.FileKey} {filename}");
                EnqueueEmptyChunk(p.FileKey, p.StartIndex);
                return;
            }

            int chunk = Config.UpgradeChunkSize > 1024 ? Config.UpgradeChunkSize : 512 * 1024;

            try
            {
                using (FileStream fs = File.OpenRead(filename))
                {
                    long total = fs.Length;

                    if (total > int.MaxValue)
                    {
                        SEnvir.Log($"[{IPAddress}] 文件超过 2 GB，不支持分块下发：{p.FileKey} {total}");
                        EnqueueEmptyChunk(p.FileKey, p.StartIndex);
                        return;
                    }

                    int offset = p.StartIndex < 0 ? 0 : p.StartIndex;

                    if (offset >= total)
                    {
                        EnqueueEmptyChunk(p.FileKey, offset);
                        return;
                    }

                    int cur = (int)Math.Min(chunk, total - offset);

                    fs.Seek(offset, SeekOrigin.Begin);

                    byte[] datas = new byte[cur];
                    int read = fs.Read(datas, 0, cur);

                    if (read <= 0)
                    {
                        EnqueueEmptyChunk(p.FileKey, offset);
                        return;
                    }

                    if (read != cur) Array.Resize(ref datas, read);

                    Enqueue(new S.UpgradeClient
                    {
                        FileKey = p.FileKey,
                        TotalSize = (int)total,
                        StartIndex = offset,
                        Datas = datas,
                    });
                }
            }
            catch (Exception ex)
            {
                SEnvir.Log($"[{IPAddress}] 分块读取失败：{p.FileKey} {ex.Message}");
                EnqueueEmptyChunk(p.FileKey, p.StartIndex);
            }
        }

        private void EnqueueEmptyChunk(string key, int offset)
        {
            Enqueue(new S.UpgradeClient { FileKey = key, TotalSize = 0, StartIndex = offset, Datas = [0] });
        }

        /// <summary>每帧推进一点，把积压压在几个包以内</summary>
        private void PumpUpgrade()
        {
            if (!Upgrading || UpgradeStream == null) return;

            try
            {
                if (SendList.Count > 16)
                {
                    if (_pumpLog >= 0 && _pumpLog < 6)
                    {
                        SEnvir.Log($"[{IPAddress}] 下发受阻：队列 {SendList.Count} 包，Sending={Sending}，已发 {UpgradeIndex}/{UpgradeTotal}");
                        _pumpLog++;
                    }

                    return;
                }

                int chunk = Config.UpgradeChunkSize > 1024 ? Config.UpgradeChunkSize : 512 * 1024;

                if (_pumpLog == 0)
                {
                    SEnvir.Log($"[{IPAddress}] 开始下发 {UpgradeKey}（{UpgradeTotal} B，每包 {chunk} B，队列 {SendList.Count}）");
                    _pumpLog = 1;
                }

                for (int n = 0; n < 4 && Upgrading; n++)
                {
                    if (UpgradeIndex >= UpgradeTotal)
                    {
                        CloseUpgrade();
                        return;
                    }

                    int cur = Math.Min(chunk, UpgradeTotal - UpgradeIndex);
                    byte[] datas = new byte[cur];
                    int read = UpgradeStream.Read(datas, 0, cur);

                    if (read <= 0)
                    {
                        CloseUpgrade();
                        return;
                    }

                    if (read != cur) Array.Resize(ref datas, read);

                    Enqueue(new S.UpgradeClient()
                    {
                        FileKey = UpgradeKey,
                        TotalSize = UpgradeTotal,
                        StartIndex = UpgradeIndex,
                        Datas = datas,
                    });

                    UpgradeIndex += read;
                    _pumpCount++;

                    if (_pumpCount % 200 == 0)
                        SEnvir.Log($"[{IPAddress}] 下发进度 {_pumpCount} 包 / {UpgradeIndex}/{UpgradeTotal} B，队列 {SendList.Count}，Sending={Sending}");

                    // 最后一包发完立刻收尾：客户端收到就会马上请求下一卷，
                    // 如果这里还留着 Upgrading=true，下一个请求会被开头的 if 吞掉，客户端直接卡死。
                    if (UpgradeIndex >= UpgradeTotal)
                    {
                        SEnvir.Log($"[{IPAddress}] 更新完成 {UpgradeKey}");
                        CloseUpgrade();
                        return;
                    }
                }
            }
            catch (Exception ex)
            {
                SEnvir.Log($"[{IPAddress}] 发送更新数据失败：{ex.Message}");
                CloseUpgrade();
            }
        }

        private void CloseUpgrade()
        {
            if (Upgrading || UpgradeStream != null)
            {
                try { SEnvir.Log($"[{IPAddress}] 关闭下发流 {UpgradeKey} {UpgradeIndex}/{UpgradeTotal}"); }
                catch { }
            }

            Upgrading = false;

            try { UpgradeStream?.Dispose(); }
            catch { }

            UpgradeStream = null;
            UpgradeKey = null;
            UpgradeIndex = 0;
            UpgradeTotal = 0;
            _pumpLog = 0;
            _pumpCount = 0;
        }

        public void Process(C.NewAccount p)
        {
            if (Stage != GameStage.Login) return;
            SEnvir.NewAccount(p, this);
        }
        public void Process(C.ChangePassword p)
        {
            if (Stage != GameStage.Login) return;
            SEnvir.ChangePassword(p, this);
        }
        public void Process(C.RequestPasswordReset p)
        {
            if (Stage != GameStage.Login) return;
            Enqueue(new S.NewAccount { Result = NewAccountResult.Disabled });
            //SEnvir.RequestPasswordReset(p, this);
        }
        public void Process(C.ResetPassword p)
        {
            if (Stage != GameStage.Login) return;
            Enqueue(new S.NewAccount { Result = NewAccountResult.Disabled });
            //SEnvir.ResetPassword(p, this);
        }
        public void Process(C.Activation p)
        {
            if (Stage != GameStage.Login) return;
            SEnvir.Activation(p, this);
        }
        public void Process(C.RequestActivationKey p)
        {
            if (Stage != GameStage.Login) return;

            SEnvir.RequestActivationKey(p, this);
        }
        public void Process(C.Login p)
        {
            if (Stage != GameStage.Login) return;

            SEnvir.Login(p, this);
        }
        public void Process(C.LoginSimple p)
        {
            if (Stage != GameStage.Login) return;
            SEnvir.LoginSimple(p, this);
        }
        public void Process(C.AccountExpand p)
        {
            if (Stage != GameStage.Game) return;

            Enqueue(new S.AccountExpand()
            {
                BlockList = Account.BlockingList.Select(x => x.ToClientInfo()).ToList(),
                Items = Account.Items.Select(x => x.ToClientInfo()).ToList(),
            });
        }
        public void Process(C.Logout p)
        {

            switch (Stage)
            {
                case GameStage.Select:
                    Stage = GameStage.Login;
                    Account.Connection = null;
                    Account = null;

                    Enqueue(new S.SelectLogout());
                    break;
                case GameStage.Game:

                    if (SEnvir.Now < Player.CombatTime.AddSeconds(10)) return;

                    Player.StopGame();

                    Stage = GameStage.Select;

                    Enqueue(new S.GameLogout { Characters = Account.GetSelectInfo() });
                    break;
                case GameStage.Observer:
                    EndObservation();
                    break;
            }
            ;

        }

        public void Process(C.NewCharacter p)
        {
            if (Stage != GameStage.Select) return;

            SEnvir.NewCharacter(p, this);
        }
        public void Process(C.DeleteCharacter p)
        {
            if (Stage != GameStage.Select) return;

            SEnvir.DeleteCharacter(p, this);
        }
        public void Process(C.StartGame p)
        {
            if (Stage != GameStage.Select) return;


            SEnvir.StartGame(p, this);
        }
        public void Process(C.TownRevive p)
        {
            if (Stage != GameStage.Game) return;

            Player.TownRevive();
        }
        public void Process(C.Turn p)
        {
            if (Stage != GameStage.Game) return;

            if (p.Direction < MirDirection.Up || p.Direction > MirDirection.UpLeft) return;

            Player.Turn(p.Direction);
        }
        public void Process(C.Harvest p)
        {
            if (Stage != GameStage.Game) return;

            if (p.Direction < MirDirection.Up || p.Direction > MirDirection.UpLeft) return;

            try { Player.Harvest(p.Direction); }
            catch(Exception ex) 
            { 
                SEnvir.Log($"[{Player.Name}] 发生异常：{ex.Message}"); 

                if (ex.StackTrace != null)
                    SEnvir.Log(ex.StackTrace);

                if (ex.InnerException != null)
                    SEnvir.Log(ex.InnerException);
            }
        }
        public void Process(C.Move p)
        {
            if (Stage != GameStage.Game) return;

            if (Player != null && !Player.IsBot)
                SEnvir.Log($"[MB] 收包 {Player.Name} dir={p.Direction} dist={p.Distance} 位={Player.CurrentLocation} 图={Player.CurrentMap?.Info?.Index}");

            if (p.Direction < MirDirection.Up || p.Direction > MirDirection.UpLeft) return;

            /*  if (p.Distance > 1 && (Player.BagWeight > Player.Stats[Stat.BagWeight] || Player.WearWeight > Player.Stats[Stat.WearWeight]))
              {
                  Enqueue(new S.UserLocation { Direction = Player.Direction, Location = Player.CurrentLocation });
                  return;
              }*/

            Player.Move(p.Direction, p.Distance);
        }
        public void Process(C.Mount p)
        {
            if (Stage != GameStage.Game) return;

            Player.Mount();
        }
        public void Process(C.Attack p)
        {
            if (Stage != GameStage.Game) return;

            if (p.Direction < MirDirection.Up || p.Direction > MirDirection.UpLeft) return;

            AttackDiag.Log($"[收包] {Player?.Name} C.Attack dir={p.Direction} magic={p.AttackMagic} 位置={Player?.CurrentLocation} 地图={Player?.CurrentMap?.Info?.Description}");

            Player.Attack(p.Direction, p.AttackMagic);
        }
        public void Process(C.Magic p)
        {
            if (Stage != GameStage.Game) return;

            if (p.Direction < MirDirection.Up || p.Direction > MirDirection.UpLeft) return;

            Player.Magic(p);
        }
        public void Process(C.MagicToggle p)
        {
            if (Stage != GameStage.Game) return;

            Player.MagicToggle(p);
        }
        public void Process(C.Mining p)
        {
            if (Stage != GameStage.Game) return;

            if (p.Direction < MirDirection.Up || p.Direction > MirDirection.UpLeft) return;

            Player.Mining(p.Direction);
        }

        public void Process(C.ItemMove p)
        {
            if (Stage != GameStage.Game) return;

            Player.ItemMove(p);
        }
        public void Process(C.ItemDrop p)
        {
            if (Stage != GameStage.Game) return;

            Player.ItemDrop(p);
        }
        public void Process(C.PickUp p)
        {
            if (Stage != GameStage.Game) return;

            int type = (int)p.PickType;

            if (Enum.IsDefined(typeof(PickType), type))
                Player.PickUp((PickType)type);
        }
        public void Process(C.GoldDrop p)
        {
            if (Stage != GameStage.Game) return;

            Player.GoldDrop(p);
        }
        public void Process(C.ItemUse p)
        {
            if (Stage != GameStage.Game) return;

            Player.ItemUse(p.Link);
        }

        public void Process(C.CheckClientDb p)
        {
            if (string.IsNullOrEmpty(p.Hash)) return;

            // 运行中修改装备/物品等系统数据并保存后，文件已变，这里刷新缓存，
            // 否则下发的仍是服务器启动时的旧库，客户端会一直同步不到更新。
            SEnvir.RefreshDbSystemFileIfChanged();

            if (p.Hash == SEnvir.DbSystemFileHash)
                Enqueue(new S.CheckClientDb()
                {
                    CurrentIndex = 0,
                    Datas = [0],
                    IsUpgrading = false,
                    TotalCount = 0,
                });
            else
            {
                Enqueue(new S.CheckClientDb()
                {
                    CurrentIndex = 0,
                    Datas = SEnvir.DbSystemFile,
                    IsUpgrading = true,
                    TotalCount = 1,
                });
            }
        }

        public void Process(C.BeltLinkChanged p)
        {
            if (Stage != GameStage.Game) return;

            Player.BeltLinkChanged(p);
        }
        public void Process(C.AutoPotionLinkChanged p)
        {
            if (Stage != GameStage.Game) return;

            Player.AutoPotionLinkChanged(p);
        }

        public void Process(C.Chat p)
        {
            // 装备图标链接 token 比普通聊天长，只要正文里含 [#i: 就放宽上限
            int maxLen = Globals.MaxChatLength;
            if (!string.IsNullOrEmpty(p.Text) && p.Text.IndexOf("[#i:", System.StringComparison.Ordinal) >= 0) maxLen = 400;

            if (p.Text.Length > maxLen) return;

            try
            {
                if (Stage == GameStage.Game)
                    Player.Chat(p.Text);

                if (Stage == GameStage.Observer)
                    Observed.Player.ObserverChat(this, p.Text);
            }
            catch(Exception e)
            {
                SEnvir.Log($"发送聊天消息：{p.Text}");
                OnException(this, e);
            }

        }
        public void Process(C.NPCCall p)
        {
            if (Stage != GameStage.Game) return;

            Player.NPCCall(p.ObjectID);
        }
        public void Process(C.NPCButton p)
        {
            if (Stage != GameStage.Game) return;

            Player.NPCButton(p.ButtonID);
        }
        public void Process(C.GuideSearch p)
        {
            if (Stage != GameStage.Game) return;

            Player.GuideSearch(p.Query);
        }
        public void Process(C.NPCBuy p)
        {
            if (Stage != GameStage.Game) return;

            Player.NPCBuy(p);
        }
        public void Process(C.NPCSell p)
        {
            if (Stage != GameStage.Game) return;

            Player.NPCSell(p.Links);
        }
        public void Process(C.NPCRepair p)
        {
            if (Stage != GameStage.Game) return;

            Player.NPCRepair(p);
        }
        public void Process(C.NPCRefinementStone p)
        {
            if (Stage != GameStage.Game) return;

            Player.NPCRefinementStone(p);
        }
        public void Process(C.NPCRefine p)
        {
            if (Stage != GameStage.Game) return;

            Player.NPCRefine(p);
        }
        public void Process(C.NPCRefineRetrieve p)
        {
            if (Stage != GameStage.Game) return;

            Player.NPCRefineRetrieve(p.Index);
        }
        public void Process(C.NPCRefineSpeedUp p)
        {
            if (Stage != GameStage.Game) return;

            Player.NPCRefineSpeedUp(p.Index);
        }
        public void Process(C.NPCMasterRefine p)
        {
            if (Stage != GameStage.Game) return;

            Player.NPCMasterRefine(p);
        }
        public void Process(C.NPCMasterRefineEvaluate p)
        {
            if (Stage != GameStage.Game) return;

            Player.NPCMasterRefineEvaluate(p);
        }
        public void Process(C.NPCClose p)
        {
            if (Stage != GameStage.Game) return;

            Player.NPC = null;
            Player.NPCPage = null;

            foreach (SConnection con in Observers)
            {
                con.Enqueue(new S.NPCClose());
            }
        }
        public void Process(C.NPCFragment p)
        {
            if (Stage != GameStage.Game) return;

            Player.NPCFragment(p.Links);
        }
        public void Process(C.NPCAccessoryLevelUp p)
        {
            if (Stage != GameStage.Game) return;

            Player.NPCAccessoryLevelUp(p);
        }
        public void Process(C.NPCAccessoryUpgrade p)
        {
            if (Stage != GameStage.Game) return;

            Player.NPCAccessoryUpgrade(p);
        }


        public void Process(C.MagicKey p)
        {
            if (Stage != GameStage.Game) return;


            foreach (KeyValuePair<MagicType, UserMagic> pair in Player.Magics)
            {
                if (pair.Value.Set1Key == p.Set1Key)
                    pair.Value.Set1Key = SpellKey.None;

                if (pair.Value.Set2Key == p.Set2Key)
                    pair.Value.Set2Key = SpellKey.None;

                if (pair.Value.Set3Key == p.Set3Key)
                    pair.Value.Set3Key = SpellKey.None;

                if (pair.Value.Set4Key == p.Set4Key)
                    pair.Value.Set4Key = SpellKey.None;
            }

            UserMagic magic;

            if (!Player.Magics.TryGetValue(p.Magic, out magic)) return;

            magic.Set1Key = p.Set1Key;
            magic.Set2Key = p.Set2Key;
            magic.Set3Key = p.Set3Key;
            magic.Set4Key = p.Set4Key;
        }

        public void Process(C.GroupSwitch p)
        {
            if (Stage != GameStage.Game) return;

            Player.GroupSwitch(p.Allow);
        }
        public void Process(C.GroupInvite p)
        {
            if (Stage != GameStage.Game) return;

            Player.GroupInvite(p.Name);
        }
        public void Process(C.GroupRemove p)
        {
            if (Stage != GameStage.Game) return;

            Player.GroupRemove(p.Name);
        }
        public void Process(C.GroupResponse p)
        {
            if (Stage != GameStage.Game) return;

            if (p.Accept)
                Player.GroupJoin();

            Player.GroupInvitation = null;
        }

        public void Process(C.Inspect p)
        {
            if (Stage == GameStage.Game)
                Player.Inspect(p.Index, this);

            if (Stage == GameStage.Observer)
                Observed.Player.Inspect(p.Index, this);
        }
        public void Process(C.RankRequest p)
        {
            if (Stage != GameStage.Game && Stage != GameStage.Observer && Stage != GameStage.Login) return;

            Enqueue(SEnvir.GetRanks(p, Account?.Identify != AccountIdentity.Normal));
        }

        public void Process(C.ObserverRequest p)
        {
            if (Account == null) return;

            if (!Config.AllowObservation && Account.Identify == AccountIdentity.Normal)
            {
                ReceiveChat("服务器已关闭旁观功能。", MessageType.System);
                return;
            }

            PlayerObject player = FindObserveTarget(p.Name);

            // Character 为空的 PlayerObject 是下线/重建过程中的残留对象，
            // 直接拿去 SetUpObserver 会 NullReferenceException，把玩家卡在 Observer 态。
            if (player == null || player.Character == null)
            {
                ReceiveChat($"无法旁观[{p.Name}]：该角色不在线。", MessageType.System);
                return;
            }

            if (player == Player)
            {
                ReceiveChat("不能旁观自己。", MessageType.System);
                return;
            }

            // 3.0.0.43：先预检能否打包，再停自己的游戏。
            // 预检失败时玩家还在游戏里，只收一条提示，绝不会卡死。
            try
            {
                player.ProbeObserverStart();
            }
            catch (Exception ex)
            {
                SEnvir.Log($"[旁观] 预检失败 {Account?.EMailAddress} → [{player?.Character?.CharacterName ?? p.Name}]：{ex.GetType().Name} | {ex.Message} | {ex.StackTrace}");
                ReceiveChat("无法旁观：目标数据异常，请换一个目标再试。", MessageType.System);
                return;
            }

            bool privileged = Account.Identify != AccountIdentity.Normal;

            // 原版这里失败一律静默 return，玩家只看到"点了没反应"。
            // 现在：假人一律允许被旁观；Config.AllowObservation 打开时任何在线角色都可被旁观，
            // 与排行榜里旁观按钮的放行规则保持一致；关闭该配置则回到"必须本人开启观察模式"。
            if (!privileged && !player.IsBot && !Config.AllowObservation && !player.Character.Observable)
            {
                ReceiveChat($"无法旁观[{player.Name}]：对方未开启观察模式。", MessageType.System);
                return;
            }

            try
            {
                if (Stage == GameStage.Game)
                {
                    // 3.0.0.44：旁观只是"离开游戏画面"，人还连着，不能走"真人下线带走绑定假人"
                    try { Player.StopGame(false); }
                    catch (Exception sex) { SEnvir.Log("[旁观] StopGame 异常（已忽略，继续旁观）：" + sex); }
                }

                if (Stage == GameStage.Observer)
                {
                    if (Observed != null) Observed.Observers.Remove(this);
                    Observed = null;
                }

                player.SetUpObserver(this);
            }
            catch (Exception ex)
            {
                // 这一行本身也可能抛（player.Character 已为空时 Name 取不到），必须单独兜住，
                // 否则回滚代码执行不到，玩家就永久卡在 Observer 态。
                try
                {
                    SEnvir.Log($"[旁观] {Account?.EMailAddress} 旁观 [{player?.Character?.CharacterName ?? p.Name}] 失败：{ex}");
                }
                catch { }

                try
                {
                    if (Observed != null)
                    {
                        Observed.Observers.Remove(this);
                        Observed = null;
                    }

                    Stage = GameStage.Select;

                    List<SelectInfo> selects = null;
                    try { selects = Account?.GetSelectInfo(); } catch { }

                    // 即使取角色列表失败，也必须把 GameLogout 发出去，
                    // 否则客户端会停在黑屏/卡住，而不是回到选人界面。
                    Enqueue(new S.GameLogout { Characters = selects ?? new List<SelectInfo>() });
                }
                catch { }

                ReceiveChat($"旁观[{player?.Character?.CharacterName ?? p.Name}]失败，请稍后再试。", MessageType.System);
            }
        }

        /// <summary>
        /// 按排行榜显示名找在线玩家。
        /// 排行榜显示名是"角色名 + 转生标记"，客户端把这个显示名原样发回来，
        /// 所以依次尝试：原样 -&gt; 去掉标记 -&gt; 在线列表忽略空白比较 -&gt; 前缀兜底。
        /// 全部失败时把在线名单写日志，方便下次直接定位。
        /// </summary>
        private static PlayerObject FindObserveTarget(string name)
        {
            if (string.IsNullOrWhiteSpace(name)) return null;

            PlayerObject player = SEnvir.GetPlayerByCharacter(name);
            if (IsObservable(player)) return player;

            // 排行榜名字形如"血战八方 Ⅰ"，按最后一个空格切掉标记再查一次
            int index = name.LastIndexOf(' ');
            if (index > 0)
            {
                player = SEnvir.GetPlayerByCharacter(name.Substring(0, index).Trim());
                if (IsObservable(player)) return player;
            }

            string key = NormalizeName(name);

            foreach (PlayerObject ob in SEnvir.Players)
            {
                if (ob == null || ob.Character == null) continue;

                string charName = NormalizeName(ob.Character.CharacterName);
                if (charName.Length == 0) continue;

                if (string.Equals(NormalizeName(ob.Name), key, StringComparison.Ordinal)) return ob;
                if (string.Equals(charName, key, StringComparison.Ordinal)) return ob;

                // 转生角色可能把标记直接并进了角色名，长度差控制在 8 个字符内，避免"血战"误配"血战八方"
                if (key.StartsWith(charName, StringComparison.Ordinal) && key.Length - charName.Length <= 8) return ob;
            }

            try
            {
                List<string> online = new List<string>();

                foreach (PlayerObject ob in SEnvir.Players)
                {
                    if (ob?.Character == null) continue;
                    online.Add($"{ob.Character.CharacterName}({ob.Name}){(ob.IsBot ? "[假人]" : "")}");
                }

                SEnvir.Log($"[旁观] 未找到目标 [{name}]，在线名单：{string.Join(" / ", online)}");
            }
            catch { }

            return null;
        }

        /// <summary>角色对象是否处于可旁观的完整状态（Character 为空的是下线/重建中的残留）</summary>
        private static bool IsObservable(PlayerObject player)
        {
            return player != null && player.Character != null && !string.IsNullOrEmpty(player.Character.CharacterName);
        }

        /// <summary>去掉所有空白字符并转大写，用来抹平全角空格、转生标记前的空格等差异</summary>
        private static string NormalizeName(string value)
        {
            if (string.IsNullOrEmpty(value)) return string.Empty;

            return new string(value.Where(c => !char.IsWhiteSpace(c)).ToArray()).ToUpperInvariant();
        }
        public void Process(C.ObservableSwitch p)
        {
            if (Stage != GameStage.Game) return;

            Player.ObservableSwitch(p.Allow);
        }

        public void Process(C.Hermit p)
        {
            if (Stage != GameStage.Game) return;

            Player.AssignHermit(p.Stat);
        }

        public void Process(C.MarketPlaceHistory p)
        {
            if (Stage != GameStage.Game && Stage != GameStage.Observer) return;


            S.MarketPlaceHistory result = new S.MarketPlaceHistory { Index = p.Index, Display = p.Display, ObserverPacket = false };
            Enqueue(result);

            AuctionHistoryInfo info = SEnvir.AuctionHistoryInfoList.Binding.FirstOrDefault(x => x.Info == p.Index && x.PartIndex == p.PartIndex);

            if (info == null) return;

            result.SaleCount = info.SaleCount;
            result.LastPrice = info.LastPrice;

            long average = 0;
            int count = 0;

            foreach (int value in info.Average)
            {
                if (value == 0) break;

                average += value;
                count++;
            }

            if (count == 0) return;
            result.AveragePrice = average/count;
        }
        public void Process(C.MarketPlaceConsign p)
        {
            if (Stage != GameStage.Game) return;

            Player.MarketPlaceConsign(p);
        }

        public void Process(C.MarketPlaceSearch p)
        {
            if (Stage != GameStage.Game && Stage != GameStage.Observer) return;

            MPSearchResults.Clear();
            VisibleResults.Clear();

            HashSet<int> matches = new HashSet<int>();

            foreach (ItemInfo info in SEnvir.ItemInfoList.Binding)
            {
                try
                {
                if (!string.IsNullOrEmpty(p.Name) && info.ItemName.IndexOf(p.Name, StringComparison.OrdinalIgnoreCase) < 0) continue;
                
                matches.Add(info.Index);

                }
                catch (Exception e)
                {
                    Console.WriteLine(e);
                    throw;
                }
            }

            foreach (AuctionInfo info in SEnvir.AuctionInfoList.Binding)
            {
                if (info.Item == null) continue;

                if (p.ItemTypeFilter && info.Item.Info.ItemType != p.ItemType) continue;

                switch (info.Item.Info.Effect)
                {
                    case ItemEffect.ItemPart:
                        if (!matches.Contains(info.Item.Stats[Stat.ItemIndex])) continue;
                        break;
                    default:
                        if (!matches.Contains(info.Item.Info.Index)) continue;
                        break;
                }

                MPSearchResults.Add(info);
            }

            switch (p.Sort)
            {
                case MarketPlaceSort.Newest:
                    MPSearchResults.Sort((x1, x2) => x2.Index.CompareTo(x1.Index));
                    break;
                case MarketPlaceSort.Oldest:
                    MPSearchResults.Sort((x1, x2) => x1.Index.CompareTo(x2.Index));
                    break;
                case MarketPlaceSort.HighestPrice:
                    MPSearchResults.Sort((x1, x2) => x2.Price.CompareTo(x1.Price));
                    break;
                case MarketPlaceSort.LowestPrice:
                    MPSearchResults.Sort((x1, x2) => x1.Price.CompareTo(x2.Price));
                    break;
            }

            //Send Rows 1 ~ 9
            List<ClientMarketPlaceInfo> results = new List<ClientMarketPlaceInfo>();

            foreach (AuctionInfo info in MPSearchResults)
            {
                if (results.Count >= 9) break;

                results.Add(info.ToClientInfo(Account));
                VisibleResults.Add(info);
            }


            Enqueue(new S.MarketPlaceSearch { Count = MPSearchResults.Count, Results = results, ObserverPacket = false });
        }
        public void Process(C.MarketPlaceSearchIndex p)
        {
            if (Stage != GameStage.Game && Stage != GameStage.Observer) return;

            if (p.Index < 0 || p.Index >= MPSearchResults.Count) return;


            AuctionInfo info = MPSearchResults[p.Index];

            if (info == null || VisibleResults.Contains(info)) return;

            VisibleResults.Add(info);

            Enqueue(new S.MarketPlaceSearchIndex { Index = p.Index, Result = info.ToClientInfo(Account), ObserverPacket = false });
        }
        public void Process(C.MarketPlaceCancelConsign p)
        {
            if (Stage != GameStage.Game) return;

            Player.MarketPlaceCancelConsign(p);
        }
        public void Process(C.MarketPlaceBuy p)
        {
            if (Stage != GameStage.Game) return;

            Player.MarketPlaceBuy(p);
        }
        public void Process(C.MarketPlaceStoreBuy p)
        {
            if (Stage != GameStage.Game) return;

            Player.MarketPlaceStoreBuy(p);
        }

        public void Process(C.MailOpened p)
        {
            if (Stage != GameStage.Game) return;

            MailInfo mail = Account.Mail.FirstOrDefault(x => x.Index == p.Index);

            if (mail == null) return;

            mail.Opened = true;
        }
        public void Process(C.MailGetItem p)
        {
            if (Stage != GameStage.Game) return;

            Player.MailGetItem(p);
        }
        public void Process(C.MailDelete p)
        {
            if (Stage != GameStage.Game) return;

            Player.MailDelete(p.Index);
        }
        public void Process(C.MailSend p)
        {
            if (Stage != GameStage.Game) return;

            Player.MailSend(p);
        }

        public void Process(C.ChangeAttackMode p)
        {
            if (Stage != GameStage.Game) return;

            switch (p.Mode)
            {
                case AttackMode.Peace:
                case AttackMode.Group:
                case AttackMode.Guild:
                case AttackMode.WarRedBrown:
                case AttackMode.All:
                    Player.AttackMode = p.Mode;
                    Enqueue(new S.ChangeAttackMode { Mode = p.Mode });
                    break;
            }
        }
        public void Process(C.ChangePetMode p)
        {
            if (Stage != GameStage.Game) return;

            switch (p.Mode)
            {
                case PetMode.Both:
                case PetMode.Move:
                case PetMode.Attack:
                case PetMode.PvP:
                case PetMode.None:
                    Player.PetMode = p.Mode;
                    Enqueue(new S.ChangePetMode { Mode = p.Mode });
                    break;
            }
        }
        
        public void Process(C.ItemSplit p)
        {
            if (Stage != GameStage.Game) return;

            Player.ItemSplit(p);
        }
        public void Process(C.ItemLock p)
        {
            if (Stage != GameStage.Game) return;

            Player.ItemLock(p);
        }


        public void Process(C.TradeRequest p)
        {
            if (Stage != GameStage.Game) return;

            Player.TradeRequest();
        }
        public void Process(C.TradeRequestResponse p)
        {
            if (Stage != GameStage.Game) return;

            if (p.Accept)
                Player.TradeAccept();

            Player.TradePartnerRequest = null;
        }
        public void Process(C.TradeClose p)
        {
            if (Stage != GameStage.Game) return;

            Player.TradeClose();
        }
        public void Process(C.TradeAddItem p)
        {
            if (Stage != GameStage.Game) return;

            Player.TradeAddItem(p.Cell);
        }
        public void Process(C.TradeAddGold p)
        {
            if (Stage != GameStage.Game) return;

            Player.TradeAddGold(p.Gold);
        }
        public void Process(C.TradeConfirm p)
        {
            if (Stage != GameStage.Game) return;

            Player.TradeConfirm();
        }

        public void Process(C.GuildCreate p)
        {
            if (Stage != GameStage.Game) return;

            Player.GuildCreate(p);
        }
        public void Process(C.GuildEditNotice p)
        {
            if (Stage != GameStage.Game) return;

            Player.GuildEditNotice(p);
        }
        public void Process(C.GuildEditMember p)
        {
            if (Stage != GameStage.Game) return;

            Player.GuildEditMember(p);
        }
        public void Process(C.GuildTax p)
        {
            if (Stage != GameStage.Game) return;

            Player.GuildTax(p);
        }
        public void Process(C.GuildIncreaseMember p)
        {
            if (Stage != GameStage.Game) return;

            Player.GuildIncreaseMember(p);
        }
        public void Process(C.GuildIncreaseStorage p)
        {
            if (Stage != GameStage.Game) return;

            Player.GuildIncreaseStorage(p);
        }
        public void Process(C.GuildInviteMember p)
        {
            if (Stage != GameStage.Game) return;

            Player.GuildInviteMember(p);
        }
        public void Process(C.GuildKickMember p)
        {
            if (Stage != GameStage.Game) return;

            Player.GuildKickMember(p);
        }
        public void Process(C.GuildResponse p)
        {
            if (Stage != GameStage.Game) return;

            if (p.Accept)
                Player.GuildJoin();

            Player.GuildInvitation = null;
        }
        public void Process(C.GuildWar p)
        {
            if (Stage != GameStage.Game) return;

            Player.GuildWar(p.GuildName);
        }
        public void Process(C.GuildRequestConquest p)
        {
            if (Stage != GameStage.Game) return;

            Player.GuildConquest(p.Index);
        }

        public void Process(C.QuestAccept p)
        {
            if (Stage != GameStage.Game) return;

            Player.QuestAccept(p.Index);
        }
        public void Process(C.QuestComplete p)
        {
            if (Stage != GameStage.Game) return;

            Player.QuestComplete(p);
        }
        public void Process(C.QuestTrack p)
        {
            if (Stage != GameStage.Game) return;

            Player.QuestTrack(p);
        }

        public void Process(C.CompanionUnlock p)
        {
            if (Stage != GameStage.Game) return;

            Player.CompanionUnlock(p.Index);
        }
        public void Process(C.CompanionAdopt p)
        {
            if (Stage != GameStage.Game) return;

            Player.CompanionAdopt(p);
        }

        public void Process(C.MasterApply p)
        {
            if (Stage != GameStage.Game) return;

            Player.MasterApply(p.Name, p.AsPupil);
        }

        public void Process(C.MasterSkillRequest p)
        {
            if (Stage != GameStage.Game) return;

            Player.MasterSkillListRequest();
        }

        public void Process(C.MasterSkillChoose p)
        {
            if (Stage != GameStage.Game) return;

            Player.MasterSkillChoose(p.Infos);
        }
        public void Process(C.CompanionRetrieve p)
        {
            if (Stage != GameStage.Game) return;

            Player.CompanionRetrieve(p.Index);
        }

        public void Process(C.CompanionStore p)
        {
            if (Stage != GameStage.Game) return;

            Player.CompanionStore(p.Index);
        }

        public void Process(C.MarriageResponse p)
        {
            if (Stage != GameStage.Game) return;

            if (p.Accept)
                Player.MarriageJoin();

            Player.MarriageInvitation = null;
        }
        public void Process(C.MarriageMakeRing p)
        {
            if (Stage != GameStage.Game) return;

            Player.MarriageMakeRing(p.Slot);

        }
        public void Process(C.MarriageTeleport p)
        {
            if (Stage != GameStage.Game) return;

            Player.MarriageTeleport();
        }

        public void Process(C.BlockAdd p)
        {
            if (Stage != GameStage.Game && Stage != GameStage.Observer) return;

            if (Account == null) return;

            CharacterInfo info = SEnvir.GetCharacter(p.Name);

            if (info == null)
            {
                ReceiveChat(string.Format(Language.CannotFindPlayer, p.Name), MessageType.System);

                return;
            }

            foreach (BlockInfo blockInfo in Account.BlockingList)
            {
                if (blockInfo.BlockedAccount == info.Account)
                {
                    ReceiveChat(string.Format(Language.AlreadyBlocked, p.Name), MessageType.System);
                    return;
                }
            }

            BlockInfo block = SEnvir.BlockInfoList.CreateNewObject();

            block.Account = Account;
            block.BlockedAccount = info.Account;
            block.BlockedName = info.CharacterName;

            Enqueue(new S.BlockAdd { Info = block.ToClientInfo(), ObserverPacket = false });
        }
        public void Process(C.BlockRemove p)
        {
            if (Stage != GameStage.Game && Stage != GameStage.Observer) return;

            BlockInfo block = Account.BlockingList.FirstOrDefault(x => x.Index == p.Index);

            if (block == null) return;

            block.Delete();

            Enqueue(new S.BlockRemove { Index = p.Index, ObserverPacket = false });
        }

        public void Process(C.HelmetToggle p)
        {
            if (Stage != GameStage.Game) return;

            Player.HelmetToggle(p.HideHelmet);
        }

        public void Process(C.GenderChange p)
        {
            if (Stage != GameStage.Game) return;

            
            Player.GenderChange(p);
        }
        public void Process(C.HairChange p)
        {
            if (Stage != GameStage.Game) return;


            Player.HairChange(p);

        }
        public void Process(C.ArmourDye p)
        {
            if (Stage != GameStage.Game) return;


            Player.ArmourDye(p.ArmourColour);
        }
        public void Process(C.NameChange p)
        {
            if (Stage != GameStage.Game) return;

            
            Player.NameChange(p.Name);
        }

        public void Process(C.FortuneCheck p)
        {
            if (Stage != GameStage.Game) return;
            
            Player.FortuneCheck(p.ItemIndex);
        }
        public void Process(C.TeleportRing p)
        {
            if (Stage != GameStage.Game) return;

            Player.TeleportRing(p.Location, p.Index);

        }
        public void Process(C.JoinStarterGuild p)
        {
            if (Stage != GameStage.Game) return;

            Player.JoinStarterGuild();

        }
        public void Process(C.NPCAccessoryReset p)
        {
            if (Stage != GameStage.Game) return;

            Player.NPCAccessoryReset(p);
        }

        public void Process(C.NPCWeaponCraft p)
        {
            if (Stage != GameStage.Game) return;

            Player.NPCWeaponCraft(p);
        }

        public void Process(C.AutoFightConfChanged p)
        {
            if (Stage != GameStage.Game)
                return;
            Player.AutoFightConfChanged(p);
        }

        public void Process(C.SortBagItem p)
        {
            if (Stage != GameStage.Game)
                return;

            Player.SortBagItem();
        }

        public void Process(C.SortStorageItem p)
        {
            if (Stage != GameStage.Game)
                return;

            Player.SortStorageItem();
        }

        public void Process(C.PickUpC p)
        {
            if (Stage != GameStage.Game) return;

            Player.PickUpC(p.Xpos, p.Ypos, p.ItemIdx);
        }

        public void Process(C.PickUpA p)
        {
            if (Stage != GameStage.Game) return;

            Player.PickUp(p.Xpos, p.Ypos, p.ItemIdx);
        }

        public void Process(C.PickUpS p)
        {
            if (Stage != GameStage.Game) return;
            if ((p.UserItems?.Count ?? 0) <= 0 && (p.CompanionItems?.Count ?? 0) <= 0) return;

            if (p.UserItems != null)
                foreach(var item in p.UserItems)
                    Player.PickUp(item.xPos, item.yPos, item.ItemIndex, false);

            if (p.CompanionItems != null)
                foreach (var item in p.CompanionItems)
                    Player.PickUpC(item.xPos, item.yPos, item.ItemIndex, false);
        }

        public void Process(C.PktFilterItem p)
        {
            if (Stage != GameStage.Game) return;

            foreach(var str in p.FilterStr)
                Player.FilterItem(str);
        }

        // 3.0.0.106-C15：伙伴自动捡取档位。C165 起为位组合：1=极品 2=白板高级 4=白板稀世（0=关闭）
        public void Process(C.CompanionPickGrade p)
        {
            if (Stage != GameStage.Game) return;

            int grade = p.Grade;
            if (grade < 0) grade = 0;
            if (grade > 7) grade = 7;

            Player.CompanionPickGrade = grade;

            // 3.0.0.106-C20：不捡碎片开关，与档位同包下发
            Player.CompanionPickNoPart = p.NoPart;
        }

        // C260：内挂保护栏「智能自动吃药」开关
        public void Process(C.AutoBestPotion p)
        {
            // C263 诊断：确认客户端开关包是否真的到达服务端。
            SEnvir.Log($"[SMARTPOT] 收到开关包 Stage={Stage} Player={(Player == null ? "null" : Player.Name)} Enabled={p.Enabled}");

            if (Stage != GameStage.Game) return;

            Player.SetAutoBestPotion(p.Enabled);
        }
    }


    public enum GameStage
    {
        None,
        Login,
        Select,
        Game,
        Observer,
        Disconnected,
    }
}
