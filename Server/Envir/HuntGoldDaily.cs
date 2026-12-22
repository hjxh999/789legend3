using Library;
using Server.DBModels;

namespace Server.Envir
{
    /// <summary>
    /// C299：狩猎储备（打怪换猎币的额度）改成按自然日发放。
    ///
    /// 原逻辑：HuntGold buff 每分钟 tick 一次，储备不足上限就 +1，于是只要在线就在无限回补，
    /// 而且每次登录补满，反复下线重上等于无限猎币。
    /// 现逻辑：每天第一次用到时把储备补满 DailyPoints，当天用完不再回补，次日 0 点再补满。
    /// 日期记录复用 datas/DailyBoard.json（kind = "huntgold"），不动 MirDB 的二进制 schema。
    /// 攻城战地图每分钟直接 +1 猎币（进账户余额，不进储备）的规则不受影响。
    /// </summary>
    public static class HuntGoldDaily
    {
        /// <summary>每天可用的储备点数。</summary>
        public const int DailyPoints = 15;

        private const string Kind = "huntgold";

        /// <summary>
        /// 跨天则把储备补满，返回 true 表示这次真的补了（调用方据此决定要不要推 BuffChanged 刷新客户端）。
        /// 同一天内重复调用只会是一次字典查询，不写盘。
        /// </summary>
        public static bool Ensure(AccountInfo account, BuffInfo buff)
        {
            if (account == null || buff == null) return false;
            if (buff.Stats == null) return false;

            string key = account.EMailAddress;
            if (string.IsNullOrEmpty(key)) key = "idx:" + account.Index;

            if (!DailyBoard.TryClaim(key, Kind)) return false;

            buff.Stats[Stat.AvailableHuntGold] = DailyPoints;

            if (buff.Stats[Stat.AvailableHuntGoldCap] < DailyPoints)
                buff.Stats[Stat.AvailableHuntGoldCap] = DailyPoints;

            return true;
        }
    }
}
