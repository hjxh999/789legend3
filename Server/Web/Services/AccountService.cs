using Server.DBModels;
using Server.Envir;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using Library;

namespace Server.Web.Services
{
    /// <summary>
    /// 账户管理服务
    /// </summary>
    public class AccountService
    {
        /// <summary>
        /// 获取所有账户（分页）
        /// </summary>
        public (List<AccountViewModel> Accounts, int TotalCount) GetAllAccounts(int page = 1, int pageSize = 10)
        {
            var accounts = new List<AccountViewModel>();
            int totalCount = 0;

            try
            {
                var allAccounts = SEnvir.AccountInfoList.Binding.ToList();
                totalCount = allAccounts.Count;

                foreach (var account in allAccounts.Skip((page - 1) * pageSize).Take(pageSize))
                {
                    accounts.Add(MapToViewModel(account));
                }
            }
            catch
            {
                // 防止数据库访问异常
            }

            return (accounts, totalCount);
        }

        /// <summary>
        /// 搜索账户（分页）
        /// </summary>
        public (List<AccountViewModel> Accounts, int TotalCount) SearchAccounts(string keyword, int page = 1, int pageSize = 10)
        {
            var accounts = new List<AccountViewModel>();
            int totalCount = 0;

            try
            {
                var query = SEnvir.AccountInfoList.Binding;

                if (!string.IsNullOrWhiteSpace(keyword))
                {
                    query = query.Where(a =>
                        (a.EMailAddress != null && a.EMailAddress.Contains(keyword, System.StringComparison.OrdinalIgnoreCase)) ||
                        a.Characters.Any(c => c.CharacterName != null && c.CharacterName.Contains(keyword, System.StringComparison.OrdinalIgnoreCase)))
                        .ToList();
                }

                totalCount = query.Count;

                foreach (var account in query.Skip((page - 1) * pageSize).Take(pageSize))
                {
                    accounts.Add(MapToViewModel(account));
                }
            }
            catch
            {
                // 防止数据库访问异常
            }

            return (accounts, totalCount);
        }

        /// <summary>
        /// 获取账户详情
        /// </summary>
        public AccountViewModel? GetAccountByEmail(string email)
        {
            try
            {
                var account = FindAccountByEmail(email);
                if (account == null) return null;
                return MapToViewModel(account);
            }
            catch
            {
                return null;
            }
        }

        /// <summary>
        /// 根据邮箱查找账户
        /// </summary>
        private AccountInfo? FindAccountByEmail(string email)
        {
            if (SEnvir.AccountInfoList?.Binding == null) return null;

            for (int i = 0; i < SEnvir.AccountInfoList.Count; i++)
            {
                var account = SEnvir.AccountInfoList[i];
                if (string.Compare(account.EMailAddress, email, StringComparison.OrdinalIgnoreCase) == 0)
                {
                    return account;
                }
            }
            return null;
        }

        /// <summary>
        /// 获取账户总数
        /// </summary>
        public int GetAccountCount()
        {
            try
            {
                return SEnvir.AccountInfoList.Binding.Count;
            }
            catch
            {
                return 0;
            }
        }

        /// <summary>
        /// 封禁账户
        /// </summary>
        public bool BanAccount(string email, bool banned)
        {
            try
            {
                var account = FindAccountByEmail(email);
                if (account == null) return false;

                account.Banned = banned;
                return true;
            }
            catch
            {
                return false;
            }
        }

        /// <summary>
        /// 生成随机密码：避开易混淆字符（0/O/o、1/l/I/i），长度默认 10 位。
        /// </summary>
        public static string GenerateRandomPassword(int length = 10)
        {
            const string chars = "ABCDEFGHJKMNPQRSTUVWXYZabcdefghjkmnpqrstuvwxyz23456789";
            var sb = new StringBuilder(length);
            var buf = new byte[4];
            using var rng = RandomNumberGenerator.Create();
            for (int i = 0; i < length; i++)
            {
                rng.GetBytes(buf);
                int idx = BitConverter.ToInt32(buf, 0) & int.MaxValue;
                sb.Append(chars[idx % chars.Length]);
            }
            return sb.ToString();
        }

        /// <summary>
        /// 重置账户密码：同时写旧 Password 字段与 RealPassword 字段，旧密码立即失效。
        /// </summary>
        public (bool Ok, string Message) ResetPassword(string email, string newPassword)
        {
            try
            {
                var account = FindAccountByEmail(email);
                if (account == null) return (false, $"账户 {email} 不存在");
                if (string.IsNullOrWhiteSpace(newPassword) || newPassword.Length < 6)
                    return (false, "新密码至少 6 位");

                // 与 NewAccount / ChangePassword 保持一致的双写：
                // Password = PBKDF2(明文密码)；RealPassword = PBKDF2(MD5(邮箱-密码))
                account.Password = SEnvir.CreateHash(newPassword);
                account.RealPassword = SEnvir.CreateHash(Functions.CalcMD5($"{account.EMailAddress}-{newPassword}"));

                SEnvir.Log($"[Admin] 后台重置账户密码: {email}");
                return (true, $"账户 {email} 密码已重置，旧密码已失效");
            }
            catch (Exception ex)
            {
                return (false, $"重置失败: {ex.Message}");
            }
        }

        /// <summary>
        /// 修改账户权限
        /// </summary>
        public bool SetPermission(string email, AccountIdentity permission)
        {
            try
            {
                var account = FindAccountByEmail(email);
                if (account == null) return false;

                account.Identify = permission;
                return true;
            }
            catch
            {
                return false;
            }
        }

        private AccountViewModel MapToViewModel(AccountInfo account)
        {
            return new AccountViewModel
            {
                Email = account.EMailAddress ?? "",
                Permission = account.Identify.ToString(),
                PermissionValue = (int)account.Identify,
                GameGold = account.GameGold,
                HuntGold = account.HuntGold,
                Banned = account.Banned,
                CreatedDate = account.CreationDate,
                LastLogin = account.LastLogin,
                CharacterCount = account.Characters.Count,
                Characters = account.Characters.Select(c => new CharacterViewModel
                {
                    Name = c.CharacterName ?? "",
                    Class = c.Class.ToString(),
                    Level = c.Level,
                    Deleted = c.Deleted
                }).ToList()
            };
        }
    }

    /// <summary>
    /// 账户视图模型
    /// </summary>
    public class AccountViewModel
    {
        public string Email { get; set; } = "";
        public string Permission { get; set; } = "";
        public int PermissionValue { get; set; }
        public int GameGold { get; set; }
        public int HuntGold { get; set; }
        public bool Banned { get; set; }
        public DateTime CreatedDate { get; set; }
        public DateTime LastLogin { get; set; }
        public int CharacterCount { get; set; }
        public List<CharacterViewModel> Characters { get; set; } = new();
    }

    /// <summary>
    /// 角色视图模型
    /// </summary>
    public class CharacterViewModel
    {
        public string Name { get; set; } = "";
        public string Class { get; set; } = "";
        public int Level { get; set; }
        public bool Deleted { get; set; }
    }
}
