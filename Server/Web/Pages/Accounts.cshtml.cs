using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Server.Envir;
using Server.Web.Services;
using System;
using System.Collections.Generic;
using Library;

namespace Server.Web.Pages
{
    [Authorize]
    public class AccountsModel : PageModel
    {
        private readonly AccountService _accountService;
        private readonly AdminAuthService _authService;
        private readonly AuditService _audit;

        public AccountsModel(AccountService accountService, AdminAuthService authService, AuditService audit)
        {
            _accountService = accountService;
            _authService = authService;
            _audit = audit;
        }

        // 权限等级列表（用于下拉选择）
        public List<(string Name, int Value)> PermissionLevels { get; } = new()
        {
            ("Normal - 普通玩家", 0),
            ("Supervisor - 监督者", 1),
            ("Operator - 运营者", 2),
            ("Admin - 管理员", 3),
            ("SuperAdmin - 超级管理员", 4)
        };

        public List<AccountViewModel> Accounts { get; set; } = new();
        public int TotalCount { get; set; }
        public int CurrentPage { get; set; } = 1;
        public int PageSize { get; set; } = 10;
        public int TotalPages => (int)Math.Ceiling((double)TotalCount / PageSize);

        [BindProperty(SupportsGet = true)]
        public string? Keyword { get; set; }

        [BindProperty(SupportsGet = true)]
        public int PageNumber { get; set; } = 1;

        public string? Message { get; set; }

        /// <summary>当前登录后台的账户邮箱，用于禁止对自己执行封禁/批量操作</summary>
        public string? CurrentUserEmail => User.Identity?.Name;

        /// <summary>单次批量操作允许的最大账户数</summary>
        public const int BatchLimit = 100;

        /// <summary>随机生成的新密码（只在本次页面展示一次，不入库、不回显到下次）</summary>
        public string? GeneratedPassword { get; set; }

        public void OnGet()
        {
            CurrentPage = PageNumber > 0 ? PageNumber : 1;

            if (!string.IsNullOrWhiteSpace(Keyword))
            {
                // 搜索模式
                var result = _accountService.SearchAccounts(Keyword, CurrentPage, PageSize);
                Accounts = result.Accounts;
                TotalCount = result.TotalCount;
            }
            else
            {
                // 默认显示所有账号（分页）
                var result = _accountService.GetAllAccounts(CurrentPage, PageSize);
                Accounts = result.Accounts;
                TotalCount = result.TotalCount;
            }
        }

        public IActionResult OnPostBan(string email)
        {
            if (!HasPermission(AccountIdentity.Admin))
            {
                Message = "权限不足，需要 Admin 权限";
                OnGet();
                return Page();
            }

            if (IsCurrentUser(email))
            {
                Message = "不能封禁当前登录的账户";
                _audit.Write(HttpContext, "账户-封禁", email, "已拒绝：目标是当前登录账户");
                OnGet();
                return Page();
            }

            // C290（W-01）：不允许封禁同级及以上账户（Admin 封超管 = 横向提权）
            var denyBan = CheckTargetPrivilege(email, false);
            if (denyBan != null)
            {
                Message = denyBan;
                _audit.Write(HttpContext, "账户-封禁", email, "已拒绝：" + denyBan);
                OnGet();
                return Page();
            }

            if (_accountService.BanAccount(email, true))
            {
                Message = $"账户 {email} 已被封禁";
            }
            else
            {
                Message = $"封禁失败，账户 {email} 不存在";
            }

            _audit.Write(HttpContext, "账户-封禁", email, Message);

            OnGet();
            return Page();
        }

        public IActionResult OnPostUnban(string email)
        {
            if (!HasPermission(AccountIdentity.Admin))
            {
                Message = "权限不足，需要 Admin 权限";
                OnGet();
                return Page();
            }

            // C290（W-01）：与封禁对称，不允许操作同级及以上账户
            var denyUnban = CheckTargetPrivilege(email, false);
            if (denyUnban != null)
            {
                Message = denyUnban;
                _audit.Write(HttpContext, "账户-解封", email, "已拒绝：" + denyUnban);
                OnGet();
                return Page();
            }

            if (_accountService.BanAccount(email, false))
            {
                Message = $"账户 {email} 已解除封禁";
            }
            else
            {
                Message = $"解封失败，账户 {email} 不存在";
            }

            _audit.Write(HttpContext, "账户-解封", email, Message);

            OnGet();
            return Page();
        }

        public IActionResult OnPostModifyGold(string email, int? targetGold)
        {
            if (!HasPermission(AccountIdentity.Admin))
            {
                Message = "权限不足，需要 Admin 权限";
                OnGet();
                return Page();
            }

            // 表单没带新数值时绝不按 0 处理，避免误清零
            if (targetGold == null)
            {
                Message = "没有填写新的元宝数量，未做修改";
                OnGet();
                return Page();
            }

            // C290（W-01）：不能改同级及以上账户的元宝；改自己允许
            var denyGold = CheckTargetPrivilege(email, true);
            if (denyGold != null)
            {
                Message = denyGold;
                _audit.Write(HttpContext, "账户-改元宝", email, "已拒绝：" + denyGold);
                OnGet();
                return Page();
            }

            try
            {
                var account = FindAccountByEmail(email);
                if (account == null)
                {
                    Message = $"账户 {email} 不存在";
                }
                else
                {
                    var target = targetGold.Value;
                    if (target < 0) target = 0;

                    var oldGold = account.GameGold;
                    account.GameGold = target;
                    Message = $"账户 {email} 元宝 {oldGold} → {target}";
                }
            }
            catch (System.Exception ex)
            {
                Message = $"修改失败: {ex.Message}";
            }

            _audit.Write(HttpContext, "账户-改元宝", email, $"target={targetGold.Value}；{Message}");

            OnGet();
            return Page();
        }

        /// <summary>
        /// 修改账户权限
        /// </summary>
        public IActionResult OnPostSetPermission(string email, int permission)
        {
            // 只有 SuperAdmin 才能修改权限
            if (!HasPermission(AccountIdentity.SuperAdmin))
            {
                Message = "权限不足，需要 SuperAdmin 权限才能修改账户权限";
                OnGet();
                return Page();
            }

            // 验证权限值范围
            if (permission < 0 || permission > 4)
            {
                Message = "无效的权限等级";
                OnGet();
                return Page();
            }

            // C290（W-01）：不能改同级及以上账户的权限，也不能改自己（防止自己把权限改低锁死后台）
            var denyPerm = CheckTargetPrivilege(email, false);
            if (denyPerm != null)
            {
                Message = denyPerm;
                _audit.Write(HttpContext, "账户-改权限", email, "已拒绝：" + denyPerm);
                OnGet();
                return Page();
            }

            // C290（W-01）：不能把别人提升到与自己同级或更高（唯一例外是超管授予超管，属于超管本职）
            int myLevel = MyPermissionLevel;
            if (myLevel < (int)AccountIdentity.SuperAdmin && permission >= myLevel)
            {
                Message = $"不能把账户提升到同级或更高权限（你的权限为 {(AccountIdentity)myLevel}）";
                _audit.Write(HttpContext, "账户-改权限", email, "已拒绝：越级授权");
                OnGet();
                return Page();
            }

            var newPermission = (AccountIdentity)permission;
            var (success, message) = _authService.SetAccountPermission(email, newPermission);

            Message = message;
            _audit.Write(HttpContext, "账户-改权限", email, $"permission={permission}；{message}");
            OnGet();
            return Page();
        }

        /// <summary>
        /// 重置账户密码：Admin 权限；可手输新密码（≥6 位）或生成随机密码（只展示这一次）。
        /// </summary>
        public IActionResult OnPostResetPassword(string email, string? newPassword, bool random)
        {
            if (!HasPermission(AccountIdentity.Admin))
            {
                Message = "权限不足，需要 Admin 权限";
                OnGet();
                return Page();
            }

            // C290（W-01）：核心修复点。原来 Admin 可以重置超管密码，再用新密码登录超管，
            // 等于一次横向提权，整套权限体系作废。同级及以上一律拒绝；改自己的密码仍然允许。
            var denyReset = CheckTargetPrivilege(email, true);
            if (denyReset != null)
            {
                Message = denyReset;
                _audit.Write(HttpContext, "账户-重置密码", email, "已拒绝：" + denyReset);
                OnGet();
                return Page();
            }

            try
            {
                string finalPassword = random
                    ? AccountService.GenerateRandomPassword()
                    : (newPassword ?? string.Empty);

                var (success, message) = _accountService.ResetPassword(email, finalPassword);
                Message = message;

                if (success && random)
                {
                    GeneratedPassword = finalPassword; // 只在本次响应展示一次
                }
            }
            catch (Exception ex)
            {
                Message = $"重置失败: {ex.Message}";
            }

            // 只记“用了随机密码还是指定密码”，绝不记录密码明文
            _audit.Write(HttpContext, "账户-重置密码", email, random ? "随机生成密码" : "手工指定密码");

            OnGet();
            return Page();
        }

        /// <summary>
        /// 批量封禁 / 批量解封：逐条执行并汇总结果，单条失败不影响其余；跳过当前登录账户。
        /// </summary>
        public IActionResult OnPostBatchSetBan(string[]? emails, bool ban)
        {
            if (!HasPermission(AccountIdentity.Admin))
            {
                Message = "权限不足，需要 Admin 权限";
                OnGet();
                return Page();
            }

            var targets = new List<string>();
            if (emails != null)
            {
                foreach (var raw in emails)
                {
                    if (string.IsNullOrWhiteSpace(raw)) continue;
                    var mail = raw.Trim();
                    if (targets.Exists(x => string.Equals(x, mail, StringComparison.OrdinalIgnoreCase))) continue;
                    targets.Add(mail);
                }
            }

            if (targets.Count == 0)
            {
                Message = "请先勾选要处理的账户";
                OnGet();
                return Page();
            }

            if (targets.Count > BatchLimit)
            {
                Message = $"一次最多处理 {BatchLimit} 个账户，本次勾选了 {targets.Count} 个，请分批操作";
                OnGet();
                return Page();
            }

            int ok = 0, notFound = 0, skippedSelf = 0, skippedPrivilege = 0;

            foreach (var mail in targets)
            {
                if (IsCurrentUser(mail))
                {
                    skippedSelf++;
                    continue;
                }

                // C290（W-01）：批量封禁同样跳过同级及以上账户
                if (CheckTargetPrivilege(mail, false) != null)
                {
                    skippedPrivilege++;
                    continue;
                }

                if (_accountService.BanAccount(mail, ban)) ok++;
                else notFound++;
            }

            var verb = ban ? "封禁" : "解封";
            var parts = new List<string> { $"已{verb} {ok} 个账户" };
            if (notFound > 0) parts.Add($"{notFound} 个账户不存在");
            if (skippedSelf > 0) parts.Add($"跳过当前登录账户 {skippedSelf} 个");
            if (skippedPrivilege > 0) parts.Add($"跳过同级/更高级账户 {skippedPrivilege} 个");

            Message = string.Join("，", parts);

            _audit.Write(HttpContext, ban ? "账户-批量封禁" : "账户-批量解封", $"{targets.Count} 个账户", Message);

            OnGet();
            return Page();
        }

        private bool IsCurrentUser(string? email)
        {
            var self = CurrentUserEmail;
            return !string.IsNullOrEmpty(self)
                && !string.IsNullOrEmpty(email)
                && string.Equals(self, email.Trim(), StringComparison.OrdinalIgnoreCase);
        }

        private Server.DBModels.AccountInfo? FindAccountByEmail(string email)
        {
            if (SEnvir.AccountInfoList?.Binding == null) return null;

            for (int i = 0; i < SEnvir.AccountInfoList.Count; i++)
            {
                var account = SEnvir.AccountInfoList[i];
                if (string.Compare(account.EMailAddress, email, System.StringComparison.OrdinalIgnoreCase) == 0)
                {
                    return account;
                }
            }
            return null;
        }

        private bool HasPermission(AccountIdentity required)
        {
            var permissionClaim = User.FindFirst("Permission")?.Value;
            if (string.IsNullOrEmpty(permissionClaim)) return false;

            if (int.TryParse(permissionClaim, out int permValue))
            {
                return permValue >= (int)required;
            }
            return false;
        }

        /// <summary>当前登录后台账户的权限等级；-1 表示取不到（视为无权限）</summary>
        private int MyPermissionLevel
        {
            get
            {
                var claim = User.FindFirst("Permission")?.Value;
                return int.TryParse(claim, out int v) ? v : -1;
            }
        }

        /// <summary>
        /// C290（审查项 W-01）：越权保护。返回 null = 允许执行，返回字符串 = 拒绝原因。
        /// 规则：不允许对「同级或更高权限」的账户执行封禁 / 重置密码 / 改元宝 / 改权限，
        /// 否则 Admin 可以重置超管密码再登录，等于横向提权。
        /// </summary>
        /// <param name="allowSelf">是否允许操作当前登录账户自己（改自己元宝允许，封自己/重置自己密码不允许）</param>
        private string? CheckTargetPrivilege(string? email, bool allowSelf)
        {
            if (string.IsNullOrWhiteSpace(email)) return "没有指定账户";

            if (IsCurrentUser(email))
                return allowSelf ? null : "不能对当前登录的账户执行该操作";

            var account = FindAccountByEmail(email.Trim());
            if (account == null) return null; // 账户不存在交给下层报错，避免两套文案

            int myLevel = MyPermissionLevel;
            if ((int)account.Identify >= myLevel)
                return $"目标账户权限为 {account.Identify}，不低于你的权限（{(AccountIdentity)myLevel}），已拒绝";

            return null;
        }
    }
}
