using System;
using System.IO;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Net.Sockets;
using System.Reflection;
using System.Linq.Expressions;
using G = Library.Network.GeneralPackets;


//TODO Dispose ?
namespace Library.Network
{
    public abstract class BaseConnection
    {
        public static Dictionary<string, DiagnosticValue> Diagnostics = new Dictionary<string, DiagnosticValue>();
        public static Dictionary<Type, Action<BaseConnection, Packet>> PacketMethods = new Dictionary<Type, Action<BaseConnection, Packet>>();
        public static bool Monitor;

        public bool Connected { get; set; }

        // Sending 由 IO 完成端口的回调线程写、由主循环线程读，必须是 volatile。
        // 原先是一个普通自动属性，x86 强内存模型下看不出问题，
        // 但在 ARM 上主循环可能一直读到旧的 true，从此不再发送任何数据（大文件传到一半就没声了）。
        protected volatile bool Sending;

        public int TotalBytesSent { get; set; }
        public int TotalBytesReceived { get; set; }

        public bool AdditionalLogging { get; private set; } = true;

        /// <summary>只发不收的假连接标记（假人）：所有发包直接丢弃，不序列化、不入队、不写 socket。
        /// 假人 AI 全部走服务端内部调用，从不依赖自己收到的包，因此丢弃对其行为无影响。</summary>
        public bool DiscardOutgoing { get; set; }

        protected TcpClient Client;

        public DateTime TimeConnected { get; set; }
        public TimeSpan Duration => Time.Now - TimeConnected;

        protected abstract TimeSpan TimeOutDelay { get; }
        public DateTime TimeOutTime { get; set; }

        private bool _disconnecting;
        public bool Disconnecting
        {
            get { return _disconnecting; }
            set
            {
                if (_disconnecting == value) return;
                _disconnecting = value;
                TimeOutTime = Time.Now.AddSeconds(2);
            }
        }

        protected ConcurrentQueue<Packet> ReceiveList { get; private set; } = new ConcurrentQueue<Packet>();
        protected ConcurrentQueue<Packet> SendList { get; private set; } = new ConcurrentQueue<Packet>();
        private byte[] _rawData = new byte[0];

        public EventHandler<Exception> OnException { get; set; }

        protected BaseConnection(TcpClient client)
        {
            Client = client;
            Client.NoDelay = true;


            Connected = true;
            TimeConnected = Time.Now;
        }

        protected void BeginReceive()
        {
            try
            {
                if (Client == null || !Client.Connected) return;

                byte[] rawBytes = new byte[8 * 1024];

                Client.Client.BeginReceive(rawBytes, 0, rawBytes.Length, SocketFlags.None, ReceiveData, rawBytes);
            }
            catch (Exception ex)
            {
                if (AdditionalLogging)
                    OnException(this, ex);
                Disconnecting = true;
            }
        }
        private void ReceiveData(IAsyncResult result)
        {
            try
            {
                if (!Connected) return;

                int dataRead = Client.Client.EndReceive(result);

                if (dataRead == 0)
                {
                    Disconnecting = true;
                    return;
                }
                TotalBytesReceived += dataRead;

                UpdateTimeOut();

                byte[] rawBytes = result.AsyncState as byte[];

                byte[] temp = _rawData;
                _rawData = new byte[dataRead + temp.Length];
                Buffer.BlockCopy(temp, 0, _rawData, 0, temp.Length);
                Buffer.BlockCopy(rawBytes, 0, _rawData, temp.Length, dataRead);

                Packet p;

                while ((p = Packet.ReceivePacket(_rawData, out _rawData)) != null)
                    ReceiveList.Enqueue(p);

                BeginReceive();
            }
            catch (Exception ex)
            {
                if (AdditionalLogging)
                    OnException(this, ex);
                Disconnecting = true;
            }
        }
        private void BeginSend(byte[] data, int length)
        {
            if (!Connected || length == 0) return;

            try
            {
                Sending = true;
                TotalBytesSent += length;
                Client.Client.BeginSend(data, 0, length, SocketFlags.None, SendData, null);
                UpdateTimeOut();
            }
            catch (Exception ex)
            {
                if (AdditionalLogging)
                    OnException(this, ex);
                Disconnecting = true;
                Sending = false;
            }
        }
        private void SendData(IAsyncResult result)
        {
            try
            {
                Sending = false;
                Client.Client.EndSend(result);
                UpdateTimeOut();
            }
            catch (Exception ex)
            {
                if (AdditionalLogging)
                    OnException(this, ex);
                Disconnecting = true;
            }
        }
        public virtual void Enqueue(Packet p)
        {
            if (!Connected || p == null) return;

            // 假人连接：直接丢弃，不进入发送队列（省序列化 / MemoryStream / socket 写）
            if (DiscardOutgoing) return;

            SendList.Enqueue(p);
        }

        public abstract void TryDisconnect();

        public virtual void Disconnect()
        {
            if (!Connected) return;

            Connected = false;

            SendList = null;
            ReceiveList = null;
            _rawData = null;

            Client.Client.Dispose();
            Client = null;
        }

        public abstract void TrySendDisconnect(Packet p);

        public virtual void SendDisconnect(Packet p)
        {
            if (!Connected || Disconnecting)
            {
                Disconnecting = true;
                return;
            }

            List<byte> data = new List<byte>();

            data.AddRange(p.GetPacketBytes());

            BeginSendDisconnect(data);
        }
        private void BeginSendDisconnect(List<byte> data)
        {
            if (!Connected || data.Count == 0) return;

            if (Disconnecting) return;

            try
            {
                Disconnecting = true;

                TotalBytesSent += data.Count;
                Client.Client.BeginSend(data.ToArray(), 0, data.Count, SocketFlags.None, SendDataDisconnect, null);
            }
            catch (Exception ex)
            {
                if (AdditionalLogging)
                    OnException(this, ex);
            }
        }
        private void SendDataDisconnect(IAsyncResult result)
        {

            try
            {
                Client.Client.EndSend(result);
            }
            catch (Exception ex)
            {
                if (AdditionalLogging)
                    OnException(this, ex);
            }
        }

        public virtual void Process()
        {
            if (Client == null || !Client.Connected)
            {
                TryDisconnect();
                return;
            }

            // 3.0.0.54：一次 Process 最多占用 4 毫秒处理收包。
            // 原来是 while 把整个接收队列一口气吃完：批量补客户端文件时一帧就要处理好几 MB，
            // 登录界面跑在主线程上，直接掉帧、看起来像卡死。到点就收手，剩下的下一帧继续。
            int processDeadline = Environment.TickCount + 4;

            while (!ReceiveList.IsEmpty && !Disconnecting)
            {
                try
                {
                    Packet p;
                    if (!ReceiveList.TryDequeue(out p)) continue;

                    ProcessPacket(p);

                    if (Environment.TickCount >= processDeadline && !ReceiveList.IsEmpty) break;
                }
                catch (NotImplementedException ex)
                {
                    OnException(this, ex);
                }
                catch (Exception ex)
                {
                    OnException(this, ex);
                    // 3.0.0.45：原来写的是 throw ex，会重置堆栈起点，日志里看不到真正出错的那一行。
                    throw;
                }
            }

            if (Time.Now >= TimeOutTime)
            {
                if (!Disconnecting)
                    TrySendDisconnect(new G.Disconnect { Reason = DisconnectReason.TimedOut });
                else
                    TryDisconnect();

                return;
            }

            if (!Disconnecting && Sending)
                UpdateTimeOut();

            if (SendList.IsEmpty || Sending) return;

            MemoryStream data = new MemoryStream(8192);
            while (!SendList.IsEmpty)
            {
                Packet p;

                if (!SendList.TryDequeue(out p)) continue;

                if (p == null) continue;

                try
                {
                    byte[] bytes = p.GetPacketBytes();

                    data.Write(bytes, 0, bytes.Length);
                }
                catch (Exception ex)
                {
                    OnException?.Invoke(this, ex);
                    Disconnecting = true;
                    return;
                }


                if (!Monitor) continue;
                
                DiagnosticValue value;
                Type type = p.GetType();

                if (!Diagnostics.TryGetValue(type.FullName, out value))
                    Diagnostics[type.FullName] = value = new DiagnosticValue { Name = type.FullName };

                value.Count++;
                value.TotalSize += p.Length;
                
                if (p.Length > value.LargestSize)
                    value.LargestSize = p.Length;
            }

            BeginSend(data.GetBuffer(), (int)data.Length);
        }

        // 3.0.0.45：改为 protected virtual，让 SConnection 能在分发前统一拦住
        // “Stage 声称在游戏内、但 Player/Character 已失效”的残留状态（历史上旁观/下线卡死的机制）。
        protected virtual void ProcessPacket(Packet p)
        {
            if (p == null) return;

            DateTime start = Time.Now;
            
            Action<BaseConnection, Packet> handler;
            if (!PacketMethods.TryGetValue(p.PacketType, out handler))
            {
                MethodInfo info = GetType().GetMethod("Process", new[] { p.PacketType });
                if (info == null)
                    throw new NotImplementedException($"Not Implemented Exception: Method Process({p.PacketType}).");

                ParameterExpression connParam = Expression.Parameter(typeof(BaseConnection), "conn");
                ParameterExpression packetParam = Expression.Parameter(typeof(Packet), "p");
                MethodCallExpression call = Expression.Call(
                    Expression.Convert(connParam, info.DeclaringType),
                    info,
                    Expression.Convert(packetParam, p.PacketType));
                handler = Expression.Lambda<Action<BaseConnection, Packet>>(call, connParam, packetParam).Compile();
                PacketMethods[p.PacketType] = handler;
            }

            try { handler(this, p); }
            catch(Exception e)
            {
                if (AdditionalLogging)
                    OnException(this, e);

                //Disconnecting = true;
            }
            

            if (!Monitor) return;

            TimeSpan execution = Time.Now - start;
            DiagnosticValue value;

            if (!Diagnostics.TryGetValue(p.PacketType.FullName, out value))
                Diagnostics[p.PacketType.FullName] = value = new DiagnosticValue { Name = p.PacketType.FullName };

            value.Count++;
            value.TotalTime += execution;
            value.TotalSize += p.Length;

            if (execution > value.LargestTime)
                value.LargestTime = execution;

            if (p.Length > value.LargestSize)
                value.LargestSize = p.Length;


        }
        public void UpdateTimeOut()
        {
            if (Disconnecting) return;

            TimeOutTime = Time.Now + TimeOutDelay;
        }
    }


    public class DiagnosticValue
    {
        public string Name { get; set; }
        public TimeSpan TotalTime { get; set; }
        public TimeSpan LargestTime { get; set; }
        public int Count { get; set; }
        public long TotalSize { get; set; }
        public long LargestSize { get; set; }

        public long TotalTicks => TotalTime.Ticks;
        public long TotalMilliseconds => TotalTicks / TimeSpan.TicksPerMillisecond;

        public long LargestTicks => LargestTime.Ticks;
        public long LargestMilliseconds => LargestTicks / TimeSpan.TicksPerMillisecond;
    }
}
