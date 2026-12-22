using System;

namespace Client
{
    /// <summary>
    /// 客户端版本号登记处。每发布一版客户端都要改这里。
    ///
    /// 规则：
    ///   Client —— 客户端版本，格式「服务端镜像版本-C+两位修订号」。
    ///             同一服务端镜像下每改一次客户端，修订号加一；回滚和试验版不占号。
    ///   Server —— 这一版客户端所配套的服务端镜像版本，必须与线上 docker 镜像 tag 完全一致。
    ///   Display —— 登录界面右下角和窗口标题上显示的文本。
    /// </summary>
    public static class BuildVersion
    {
        public const string Client = "3.0.0.187-C303";

        public const string Server = "3.0.0.177-arm64";

        public const string Display = "v" + Client + "  /  服务端 " + Server;
    }
}

