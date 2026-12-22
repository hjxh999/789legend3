using System;
using System.IO;

namespace Server.Envir
{
    /// <summary>
    /// 攻击链路诊断日志（只在设置环境变量 ZIRCON_ATTACKLOG=1 时写入 datas/AttackDebug.txt）
    /// 用途：确认“客户端有没有把攻击包发到服务端”“服务端算出来的伤害是多少”“怪物实际掉了多少血”。
    /// </summary>
    public static class AttackDiag
    {
        public static readonly bool Enabled = Environment.GetEnvironmentVariable("ZIRCON_ATTACKLOG") == "1";

        private static readonly object Sync = new object();
        private static string _path;

        public static void Log(string message)
        {
            if (!Enabled) return;

            try
            {
                if (_path == null)
                {
                    string dir = Path.Combine(Directory.GetCurrentDirectory(), "datas");
                    if (!Directory.Exists(dir)) Directory.CreateDirectory(dir);
                    _path = Path.Combine(dir, "AttackDebug.txt");
                }

                lock (Sync)
                {
                    File.AppendAllText(_path, DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff") + "  " + message + Environment.NewLine);
                }
            }
            catch
            {
                // 诊断日志失败不影响主流程
            }
        }
    }
}
