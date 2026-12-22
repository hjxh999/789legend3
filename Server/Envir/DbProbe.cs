using MirDB;

namespace Server.Envir
{
    /// <summary>
    /// 自测计数探针入口（非业务逻辑）：由外部 dbcount 控制台调用。
    /// 放在 Server 程序集内，是为了让 Session.Initialize 的 GetCallingAssembly 枚举到 Server.DBModels 类型。
    /// </summary>
    public static class DbProbe
    {
        public static Session Open(string root, string backup) =>
            new Session(SessionMode.Both, root, backup);
    }
}
