using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Server.Envir;
using Server.Web.Services;
using System.Linq;
using System.Security.Claims;

namespace Server.Web.Pages
{
    public class LoginModel : PageModel
    {
        private readonly AdminAuthService _authService;

        public string? ErrorMessage { get; set; }
        public string? SuccessMessage { get; set; }

        // 是否显示创建默认超管按钮
        public bool ShowCreateSuperAdmin { get; set; }

        // 默认超管邮箱
        public string DefaultSuperAdminEmail => SEnvir.SuperAdmin;

        [BindProperty]
        public string Email { get; set; } = "";

        [BindProperty]
        public string Password { get; set; } = "";

        // 3.0.0.147：登录失败节流表（邮箱+IP → 失败次数 / 解锁时间）
        private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, (int Fails, DateTime LockUntil)> LoginThrottle
            = new System.Collections.Concurrent.ConcurrentDictionary<string, (int Fails, DateTime LockUntil)>();

        public LoginModel(AdminAuthService authService)
        {
            _authService = authService;
        }

        public IActionResult OnGet()
        {
            if (User.Identity?.IsAuthenticated == true)
            {
                return RedirectToPage("/Dashboard");
            }

            // 检查默认超管账户是否存在
            ShowCreateSuperAdmin = !_authService.DefaultSuperAdminExists();

            return Page();
        }

        /// <summary>
        /// 创建默认超管账户
        /// 3.0.0.147：只允许服务器本机（回环地址）发起，密码改为一次性随机密码并只在页面上显示一次。
        /// </summary>
        public IActionResult OnPostCreateSuperAdmin()
        {
            // 只允许本机引导，外部 IP 一律拒绝
            // C290（W-02）：不能只看 RemoteIpAddress 是否回环 —— 反代挂在同机时所有请求都是 127.0.0.1，
            // 远程玩家点一下「创建超管」就能把一次性密码显示在自己页面上。必须同时要求「没有代理头」。
            var remoteIp = HttpContext.Connection.RemoteIpAddress;
            bool isLocal = AdminWebHost.IsLocalDirectRequest(HttpContext);

            if (!isLocal)
            {
                SEnvir.Log($"[Admin] 拒绝远程引导超管请求: {remoteIp}（可能经反代或带转发头）");
                ErrorMessage = "仅允许在服务器本机初始化超管账户";
                ShowCreateSuperAdmin = !_authService.DefaultSuperAdminExists();
                return Page();
            }

            // 生成一次性随机密码（16 位，字母数字混合，去掉易混字符）
            const string chars = "ABCDEFGHJKLMNPQRSTUVWXYZabcdefghijkmnopqrstuvwxyz23456789";
            var pwd = new string(Enumerable.Range(0, 16)
                .Select(_ => chars[Random.Shared.Next(chars.Length)]).ToArray());

            var (success, message) = _authService.CreateDefaultSuperAdmin(pwd);

            if (success)
            {
                SuccessMessage = $"{message}，初始密码：{pwd}（只显示这一次，请立刻登录并修改密码）";
                ShowCreateSuperAdmin = false;
            }
            else
            {
                ErrorMessage = message;
                ShowCreateSuperAdmin = !_authService.DefaultSuperAdminExists();
            }

            return Page();
        }

        public async Task<IActionResult> OnPostAsync()
        {
            // 检查默认超管账户状态
            ShowCreateSuperAdmin = !_authService.DefaultSuperAdminExists();

            if (string.IsNullOrWhiteSpace(Email) || string.IsNullOrWhiteSpace(Password))
            {
                ErrorMessage = "请输入邮箱和密码";
                return Page();
            }

            // 3.0.0.147：登录失败节流，防止被在线爆破
            var key = (Email ?? "").Trim().ToLowerInvariant() + "|" + (HttpContext.Connection.RemoteIpAddress?.ToString() ?? "");
            if (LoginThrottle.TryGetValue(key, out var st) && st.LockUntil > DateTime.UtcNow)
            {
                var wait = (int)Math.Ceiling((st.LockUntil - DateTime.UtcNow).TotalSeconds);
                ErrorMessage = $"登录失败次数过多，请 {wait} 秒后再试";
                return Page();
            }

            var account = _authService.ValidateLogin(Email, Password);
            if (account == null)
            {
                var fail = LoginThrottle.TryGetValue(key, out var old) ? old.Fails + 1 : 1;
                var lockUntil = fail >= 5 ? DateTime.UtcNow.AddMinutes(5) : DateTime.MinValue;
                LoginThrottle[key] = (fail, lockUntil);

                if (fail >= 5)
                    SEnvir.Log($"[Admin] 登录失败次数过多，锁定 5 分钟: {Email} / {HttpContext.Connection.RemoteIpAddress}");

                ErrorMessage = fail >= 5
                    ? "登录失败次数过多，已锁定 5 分钟"
                    : $"登录失败：账户不存在、密码错误或权限不足（第 {fail} 次）";
                return Page();
            }

            LoginThrottle.TryRemove(key, out _);

            // 创建 Claims
            var claims = new List<Claim>
            {
                new Claim(ClaimTypes.Name, account.EMailAddress ?? ""),
                new Claim(ClaimTypes.Email, account.EMailAddress ?? ""),
                new Claim(ClaimTypes.Role, account.Identify.ToString()),
                new Claim("Permission", ((int)account.Identify).ToString())
            };

            var identity = new ClaimsIdentity(claims, CookieAuthenticationDefaults.AuthenticationScheme);
            var principal = new ClaimsPrincipal(identity);

            var authProperties = new AuthenticationProperties
            {
                IsPersistent = true,
                ExpiresUtc = DateTimeOffset.UtcNow.AddHours(8)
            };

            await HttpContext.SignInAsync(CookieAuthenticationDefaults.AuthenticationScheme, principal, authProperties);

            SEnvir.Log($"[Admin] 后台登录: {account.EMailAddress} / {HttpContext.Connection.RemoteIpAddress}");

            return RedirectToPage("/Dashboard");
        }
    }
}
