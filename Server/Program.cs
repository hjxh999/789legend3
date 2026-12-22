using System.Threading;
using System.Threading.Tasks;
using System.Runtime;
using Library;
using Server.Envir;
using Server.WebApi;
using System.Reflection;

ConfigReader.Load();

// 3.0.0.147：进程级异常兜底。以前后台 500 或后台线程抛异常都是「一声不响地少了个效果」，
// 日志里查不到任何痕迹。
AppDomain.CurrentDomain.UnhandledException += (s, e) =>
{
    try
    {
        Console.Error.WriteLine("[Fatal] 未捕获异常: " + e.ExceptionObject);
        SEnvir.Log("[Fatal] 未捕获异常: " + e.ExceptionObject);
    }
    catch { }
};

TaskScheduler.UnobservedTaskException += (s, e) =>
{
    try
    {
        SEnvir.Log("[Fatal] 未观察的任务异常: " + e.Exception);
    }
    catch { }
    e.SetObserved();
};

if (Environment.GetEnvironmentVariable("ZIRCON_DBTOOL") == "1")
{
    Server.DumpTool.Run(Environment.GetEnvironmentVariable("ZIRCON_DBROOT") ?? @"./datas/Database/",
        Environment.GetEnvironmentVariable("ZIRCON_DBMODE") ?? "diag");
    return;
}

string version = Assembly.GetExecutingAssembly().GetName().Version.ToString();



Console.WriteLine($"789传奇3 v{version}");
Console.WriteLine($"789传奇3 服务端");
Console.WriteLine($"客户端更新路径：{Config.ClientPath}");
Console.WriteLine($"地图文件路径：{Config.MapPath}");

if (Config.ConnectionLimit <= 0 || Config.ConnectionLimit >= 65534)
{
    Config.ConnectionLimit = 200;
    Console.WriteLine($"[最大连接数量限制] 配置了无效值，恢复默认值 {Config.ConnectionLimit}...");
}

Console.WriteLine($"最大连接数量限制：{Config.ConnectionLimit}");

if (Config.武器重置等待分钟 < 0)
{
    Config.武器重置等待分钟 = 24 * 60;
    Console.WriteLine($"[武器重置等待分钟] 配置了无效值，恢复默认值 {Config.武器重置等待分钟} ...");
}

if (Config.挖出的黑铁矿最小纯度 < 0 )
{
    Config.挖出的黑铁矿最小纯度 = 25;
    Console.WriteLine($"[挖出的黑铁矿最小纯度] 设置了无效值，恢复默认值 {Config.挖出的黑铁矿最小纯度} ...");
}

if (Config.挖出的黑铁矿最大纯度 < Config.挖出的黑铁矿最小纯度)
{
    Config.挖出的黑铁矿最大纯度 = Config.挖出的黑铁矿最小纯度;
    Console.WriteLine($"[挖出的黑铁矿最大纯度] 设置了无效值，恢复默认值 {Config.挖出的黑铁矿最大纯度}...");
}

if (Config.技能最高等级 < 0)
{
    Config.技能最高等级 = 3;
    Console.WriteLine($"[技能最高等级] 设置了无效值，恢复默认值 {Config.技能最高等级} ...");
}

if (Config.数据清理间隔分钟 < 0)
{
    Config.数据清理间隔分钟 = 0;
    Console.WriteLine($"[内存垃圾回收间隔多少分钟] 设置了无效值，恢复默认值 {Config.数据清理间隔分钟} ...");
}

if (Config.武器重置时每多少点属性保留一点 <= 0)
{
    Config.武器重置时每多少点属性保留一点 = 10;
    Console.WriteLine($"[武器重置时每多少点属性保留一点] 设置了无效值，恢复默认值 {Config.武器重置时每多少点属性保留一点} ...");
}

if (Config.武器重置冷却分钟 < 0)
{
    Config.武器重置冷却分钟 = 1440;
    Console.WriteLine($"[武器重置冷却分钟] 设置了无效值，恢复默认值 {Config.武器重置冷却分钟} ...");
}

if (Config.判断敏感词最大跳几个字符 < 0)
{
    Config.判断敏感词最大跳几个字符 = 2;
    Console.WriteLine($"[判断敏感词最大跳几个字符] 设置了无效值，恢复默认值 {Config.判断敏感词最大跳几个字符} ...");
}

if (Config.宠物不追击距离玩家多少格以外的敌人 <= 0)
{
    Config.宠物不追击距离玩家多少格以外的敌人 = 10;
    Console.WriteLine($"[宠物不追击距离玩家多少格以外的敌人] 设置了无效值，恢复默认值 {Config.宠物不追击距离玩家多少格以外的敌人} ...");
}

GCSettings.LatencyMode = GCLatencyMode.SustainedLowLatency;

bool stop = false;
bool running = true;

Task.Run(() =>
{
    stop = false;
    while (running)
    {
        while (SEnvir.DisplayLogs.TryDequeue(out string? log))
        {
            if (log != null) Console.WriteLine(log);
        }

        Thread.Sleep(100);
    }

    stop = true;
});

SEnvir.LoadBlock();
SEnvir.LoadClientHash();
SEnvir.StartClientRootWatcher();
var log = SEnvir.LoadRebirthInfo();
if (!string.IsNullOrEmpty(log)) SEnvir.Log(log);

// Start WebAPI server (must be before StartServer because EnvirLoop blocks)
WebApiStartup.Start();

// Start livse 管理后台（Razor Pages，独立端口，必须在 StartServer 之前，因为 EnvirLoop 是阻塞的）
Server.Web.AdminWebHost.Start();

SEnvir.StartServer();

while(!stop) Thread.Sleep(100);

//ConfigReader.Save();