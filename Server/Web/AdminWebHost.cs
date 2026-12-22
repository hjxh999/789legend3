using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.AspNetCore.ResponseCompression;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Logging;
using Microsoft.Net.Http.Headers;
using Library;
using Server.DBModels;
using Server.Envir;
using Server.Web.Services;
using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net;
using System.Security.Claims;
using System.Threading.Tasks;

namespace Server.Web
{
    /// <summary>
    /// Admin Web Host - 管理后台 Web 主机
    /// 嵌入式 ASP.NET Core 服务器，与游戏服务器共进程运行
    /// </summary>
    public static class AdminWebHost
    {
        private static WebApplication? _app;

        /// <summary>
        /// 启动管理后台 Web 服务
        /// </summary>
        public static void Start()
        {
            // 直接输出到控制台，用于调试
            Console.WriteLine($"[Admin] ========== AdminWebHost.Start() 被调用 ==========");
            Console.WriteLine($"[Admin] AdminEnabled={Config.AdminEnabled}, AdminPort={Config.AdminPort}");

            SEnvir.Log($"[Admin] 正在启动管理后台... AdminEnabled={Config.AdminEnabled}, Port={Config.AdminPort}");

            if (!Config.AdminEnabled)
            {
                SEnvir.Log("[Admin] 管理后台已禁用 (AdminEnabled=false)");
                return;
            }

            try
            {
                // 确定源代码根目录（包含 Web/Pages 的目录）
                // 在开发环境中使用源码目录，在发布环境中使用 AppContext.BaseDirectory
                var contentRoot = AppContext.BaseDirectory;

                // 检查是否在开发环境（Web/Pages 目录在源码中）
                var sourceRoot = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", ".."));
                var sourcePagesPath = Path.Combine(sourceRoot, "Web", "Pages");
                if (Directory.Exists(sourcePagesPath))
                {
                    contentRoot = sourceRoot;
                    Console.WriteLine($"[Admin] 检测到开发环境，使用源码目录: {contentRoot}");
                }
                else
                {
                    Console.WriteLine($"[Admin] 检测到发布环境，使用运行目录: {contentRoot}");
                }

                var builder = WebApplication.CreateBuilder(new WebApplicationOptions
                {
                    ContentRootPath = contentRoot
                });

                // 禁用 ASP.NET Core 默认的控制台日志
                builder.Logging.ClearProviders();

                // 配置 Kestrel 监听端口
                builder.WebHost.UseUrls($"http://0.0.0.0:{Config.AdminPort}");

                // 配置 Razor Pages - 指定页面根目录
                var pagesPath = Path.Combine(AppContext.BaseDirectory, "Web", "Pages");
                Console.WriteLine($"[Admin] Razor Pages 路径: {pagesPath}, 存在: {Directory.Exists(pagesPath)}");

                builder.Services.AddRazorPages(options =>
                {
                    options.RootDirectory = "/Web/Pages";
                });

                // 全站 CSRF 防护：所有 POST 必须携带并校验防伪令牌
                builder.Services.Configure<Microsoft.AspNetCore.Mvc.MvcOptions>(o =>
                {
                    o.Filters.Add(new AutoValidateAntiforgeryTokenAttribute());
                });

                // 配置响应压缩
                builder.Services.AddResponseCompression(options =>
                {
                    options.EnableForHttps = true;
                    options.Providers.Add<BrotliCompressionProvider>();
                    options.Providers.Add<GzipCompressionProvider>();
                    options.MimeTypes = ResponseCompressionDefaults.MimeTypes.Concat(new[]
                    {
                        "text/css",
                        "application/javascript",
                        "text/javascript",
                        "application/json",
                        "image/svg+xml",
                        "font/woff2",
                        "font/woff"
                    });
                });

                builder.Services.Configure<BrotliCompressionProviderOptions>(options =>
                {
                    options.Level = CompressionLevel.Fastest;
                });

                builder.Services.Configure<GzipCompressionProviderOptions>(options =>
                {
                    options.Level = CompressionLevel.Optimal;
                });

                // 配置 Cookie 认证
                builder.Services.AddAuthentication(CookieAuthenticationDefaults.AuthenticationScheme)
                    .AddCookie(options =>
                    {
                        options.LoginPath = "/Login";
                        options.LogoutPath = "/Logout";
                        options.AccessDeniedPath = "/AccessDenied";
                        // 3.0.0.147：24 小时滑动 → 8 小时滑动，且每次请求校验账户权限，降权/封禁即时生效
                        options.ExpireTimeSpan = TimeSpan.FromHours(8);
                        options.SlidingExpiration = true;
                        options.Cookie.Name = "ZirconAdmin";
                        options.Cookie.HttpOnly = true;
                        options.Cookie.SameSite = Microsoft.AspNetCore.Http.SameSiteMode.Strict;

                        options.Events = new CookieAuthenticationEvents
                        {
                            OnValidatePrincipal = context =>
                            {
                                try
                                {
                                    var email = context.Principal?.FindFirst(ClaimTypes.Name)?.Value;
                                    var claimPerm = context.Principal?.FindFirst("Permission")?.Value ?? "";

                                    if (string.IsNullOrEmpty(email))
                                    {
                                        context.RejectPrincipal();
                                        context.Response.Cookies.Delete("ZirconAdmin");
                                        return Task.CompletedTask;
                                    }

                                    // 账户不在了 / 被封禁 / 权限被降，立即踢出，不等 cookie 过期
                                    var account = SEnvir.AccountInfoList?.Binding?
                                        .FirstOrDefault(a => string.Equals(a.EMailAddress, email, StringComparison.OrdinalIgnoreCase));

                                    if (account == null)
                                    {
                                        SEnvir.Log($"[Admin] 会话账户已不存在，强制下线: {email}");
                                        context.RejectPrincipal();
                                        context.Response.Cookies.Delete("ZirconAdmin");
                                        return Task.CompletedTask;
                                    }

                                    var currentPerm = ((int)account.Identify).ToString();
                                    if (currentPerm != claimPerm && account.Identify < AccountIdentity.Supervisor)
                                    {
                                        SEnvir.Log($"[Admin] 会话权限已失效，强制下线: {email} ({claimPerm} -> {currentPerm})");
                                        context.RejectPrincipal();
                                        context.Response.Cookies.Delete("ZirconAdmin");
                                        return Task.CompletedTask;
                                    }

                                    // C291（审查项 W-05）：被封禁 / 未激活的账户，即使 cookie 未过期也立即踢出。
                                    if (account.Banned || !account.Activated)
                                    {
                                        SEnvir.Log($"[Admin] 会话账户已{(account.Banned ? "被封禁" : "未激活")}，强制下线: {email}");
                                        context.RejectPrincipal();
                                        context.Response.Cookies.Delete("ZirconAdmin");
                                        return Task.CompletedTask;
                                    }

                                    // 权限有提升或轻微变化时签发新 cookie，保持 claims 与账号一致
                                    if (currentPerm != claimPerm)
                                    {
                                        var claims = new List<Claim>
                                        {
                                            new Claim(ClaimTypes.Name, account.EMailAddress ?? ""),
                                            new Claim(ClaimTypes.Email, account.EMailAddress ?? ""),
                                            new Claim(ClaimTypes.Role, account.Identify.ToString()),
                                            new Claim("Permission", currentPerm)
                                        };
                                        context.ReplacePrincipal(new ClaimsPrincipal(
                                            new ClaimsIdentity(claims, CookieAuthenticationDefaults.AuthenticationScheme)));
                                        context.ShouldRenew = true;
                                    }
                                }
                                catch (Exception ex)
                                {
                                    // C291（审查项 W-05）：原来这里 fail-open（异常就放行），
                                    // 意味着数据库读取抖动会让所有人带着旧 cookie 继续用后台。
                                    // 改成 fail-closed：异常一律踢下线，让用户重新登录。
                                    SEnvir.Log($"[Admin] 会话校验异常，按拒绝处理并踢下线: {ex.Message}");
                                    try
                                    {
                                        context.RejectPrincipal();
                                        context.Response.Cookies.Delete("ZirconAdmin");
                                    }
                                    catch (Exception inner)
                                    {
                                        SEnvir.Log($"[Admin] 清理会话失败: {inner.Message}");
                                    }
                                }

                                return Task.CompletedTask;
                            }
                        };
                    });

                builder.Services.AddAuthorization();

                // 注册业务服务
                builder.Services.AddSingleton<AdminAuthService>();
                builder.Services.AddSingleton<PlayerService>();
                builder.Services.AddSingleton<AccountService>();
                builder.Services.AddSingleton<ConfigService>();
                builder.Services.AddSingleton(new AuditService(contentRoot));

                var app = builder.Build();

                // C290（审查项 W-02）：反代/隧道场景下 RemoteIpAddress 恒为 127.0.0.1，
                // 会让 AdminAllowedIPs 白名单和「仅本机可引导超管」同时失效。
                // 处理原则：只有显式配置了可信反代（AdminTrustedProxies）才采信 X-Forwarded-For，
                // 否则一律用 TCP 源地址 —— 否则任何人直接伪造 XFF 就能绕过白名单。
                var trustedProxies = (Config.AdminTrustedProxies ?? "")
                    .Split(new[] { ',', ';', ' ' }, StringSplitOptions.RemoveEmptyEntries)
                    .Select(x => x.Trim())
                    .Where(x => x.Length > 0)
                    .ToList();

                if (trustedProxies.Count > 0)
                {
                    var parsed = new List<IPAddress>();
                    foreach (var entry in trustedProxies)
                    {
                        if (IPAddress.TryParse(entry, out var ip)) parsed.Add(ip);
                        else SEnvir.Log($"[Admin] AdminTrustedProxies 项无法解析，已忽略: {entry}");
                    }

                    if (parsed.Count > 0)
                    {
                        var fwd = new ForwardedHeadersOptions
                        {
                            ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto,
                            ForwardLimit = 1,
                            RequireHeaderSymmetry = false
                        };
                        fwd.KnownProxies.Clear();
                        fwd.KnownNetworks.Clear();
                        foreach (var ip in parsed) fwd.KnownProxies.Add(ip);

                        app.UseForwardedHeaders(fwd);
                        SEnvir.Log($"[Admin] 已启用 X-Forwarded-For 解析，可信代理：{string.Join(",", parsed)}");
                    }
                }
                else
                {
                    SEnvir.Log("[Admin] 未配置 AdminTrustedProxies：后台一律以 TCP 源地址为准（不采信 X-Forwarded-For）");
                }

                // 启用响应压缩（必须在静态文件之前）
                app.UseResponseCompression();

                // C291（审查项 W-06）：静态文件注册已下移到安全响应头 + IP 白名单之后，
                // 避免 wwwroot 里的资源绕过白名单被任意来源直接抓取。这里只准备路径。
                var webRootPath = Path.Combine(contentRoot, "Web", "wwwroot");
                SEnvir.Log($"[Admin] 静态文件路径: {webRootPath}, 存在: {Directory.Exists(webRootPath)}");

                // 安全响应头（3.0.0.147 新增）
                app.Use(async (context, next) =>
                {
                    var h = context.Response.Headers;
                    h["X-Content-Type-Options"] = "nosniff";
                    h["X-Frame-Options"] = "SAMEORIGIN";
                    h["Referrer-Policy"] = "same-origin";
                    await next();
                });

                // IP 白名单中间件（3.0.0.147：改为整段精确匹配，支持 CIDR 前缀；不再用 Contains 子串匹配）
                var allowedIpEntries = (Config.AdminAllowedIPs ?? "")
                    .Split(new[] { ',', ';', ' ' }, StringSplitOptions.RemoveEmptyEntries)
                    .Select(x => x.Trim())
                    .Where(x => x.Length > 0)
                    .ToArray();

                if (allowedIpEntries.Length == 0)
                {
                    SEnvir.Log("[Admin] 警告：AdminAllowedIPs 未配置，后台对所有来源开放，建议在 Server.ini 里限定为局域网 IP");
                }
                else if (allowedIpEntries.Contains("*"))
                {
                    SEnvir.Log("[Admin] 警告：AdminAllowedIPs 含 *，后台对所有来源开放");
                }

                app.Use(async (context, next) =>
                {
                    if (allowedIpEntries.Length > 0 && !allowedIpEntries.Contains("*"))
                    {
                        var remoteIp = context.Connection.RemoteIpAddress?.ToString() ?? "";

                        // IPv6 映射地址转回 IPv4 形式
                        if (remoteIp.StartsWith("::ffff:")) remoteIp = remoteIp.Substring(7);

                        bool allowed = allowedIpEntries.Any(entry => AdminWebHost.MatchIp(remoteIp, entry));

                        if (!allowed)
                        {
                            SEnvir.Log($"[Admin] 拒绝非法来源: {remoteIp} {context.Request.Path}");
                            context.Response.StatusCode = 403;
                            await context.Response.WriteAsync("Forbidden: IP not allowed");
                            return;
                        }
                    }

                    await next();
                });

                // C291（审查项 W-04）：Items / Npcs / Save 三页因为大量 AJAX POST，保留了 IgnoreAntiforgeryToken。
                // 改用「同站来源」兜底校验：浏览器发起跨站写请求一定会带 Origin（至少带 Referer），
                // 对不上当前 Host 就直接拒绝。不带这两个头的（curl/脚本）放行，不影响本机运维脚本。
                app.Use(async (context, next) =>
                {
                    var method = context.Request.Method;
                    if (HttpMethods.IsGet(method) || HttpMethods.IsHead(method) ||
                        HttpMethods.IsOptions(method) || HttpMethods.IsTrace(method))
                    {
                        await next();
                        return;
                    }

                    var origin = context.Request.Headers["Origin"].ToString();
                    if (string.IsNullOrEmpty(origin)) origin = context.Request.Headers["Referer"].ToString();

                    if (!string.IsNullOrEmpty(origin) && Uri.TryCreate(origin, UriKind.Absolute, out var originUri))
                    {
                        var expected = context.Request.Host.Value;
                        if (!string.Equals(originUri.Authority, expected, StringComparison.OrdinalIgnoreCase))
                        {
                            SEnvir.Log($"[Admin] 拒绝跨站写请求: {method} {context.Request.Path} Origin={origin} Host={expected} IP={context.Connection.RemoteIpAddress}");
                            context.Response.StatusCode = 403;
                            await context.Response.WriteAsync("Forbidden: cross-site request rejected");
                            return;
                        }
                    }

                    await next();
                });

                // C291（审查项 W-06）：静态文件放在安全头 + IP 白名单之后注册，
                // 这样 wwwroot 下的资源（含手机端地图/Zl 包）同样受白名单约束，并带安全响应头。
                if (Directory.Exists(webRootPath))
                {
                    app.UseStaticFiles(new StaticFileOptions
                    {
                        FileProvider = new PhysicalFileProvider(webRootPath),
                        RequestPath = "",
                        // 手机端资源按需下载：.map / *.Zl 等自定义扩展名不能因 MIME 未知被 404。
                        ServeUnknownFileTypes = true,
                        DefaultContentType = "application/octet-stream",
                        OnPrepareResponse = ctx =>
                        {
                            var path = ctx.File.Name.ToLowerInvariant();

                            // CSS/JS/字体：不再长缓存（后台改样式后必须立刻生效，否则浏览器拿旧文件看到旧颜色）
                            if (path.EndsWith(".css") || path.EndsWith(".js") ||
                                path.EndsWith(".woff2") || path.EndsWith(".woff") ||
                                path.EndsWith(".ttf") || path.EndsWith(".eot"))
                            {
                                ctx.Context.Response.Headers[HeaderNames.CacheControl] =
                                    "no-cache, no-store, must-revalidate";
                                ctx.Context.Response.Headers[HeaderNames.Pragma] = "no-cache";
                            }
                            // 图片缓存 30 天
                            else if (path.EndsWith(".png") || path.EndsWith(".jpg") ||
                                     path.EndsWith(".gif") || path.EndsWith(".ico") ||
                                     path.EndsWith(".svg"))
                            {
                                ctx.Context.Response.Headers[HeaderNames.CacheControl] =
                                    "public, max-age=2592000";
                            }
                            // 其他资源缓存 1 小时
                            else
                            {
                                ctx.Context.Response.Headers[HeaderNames.CacheControl] =
                                    "public, max-age=3600";
                            }
                        }
                    });
                }

                app.UseAuthentication();
                app.UseAuthorization();
                app.MapRazorPages();

                _app = app;

                // 非阻塞启动
                _ = app.RunAsync();

                Console.WriteLine($"[Admin] ========== 管理后台已启动 ==========");
                Console.WriteLine($"[Admin] 访问地址: http://localhost:{Config.AdminPort}");
                SEnvir.Log($"[Admin] 管理后台已启动: http://localhost:{Config.AdminPort}");
            }
            catch (Exception ex)
            {
                Console.WriteLine($"[Admin] ========== 管理后台启动失败 ==========");
                Console.WriteLine($"[Admin] 错误信息: {ex.Message}");
                Console.WriteLine($"[Admin] 详细堆栈: {ex}");
                SEnvir.Log($"[Admin] 管理后台启动失败: {ex.Message}");
                SEnvir.Log($"[Admin] 详细错误: {ex}");
            }
        }

        /// <summary>
        /// C290（审查项 W-02）：判断请求是否「直连本机」。
        /// 除了 TCP 源地址必须是回环，还要求请求没带任何代理头 ——
        /// 反代挂在同机时 RemoteIpAddress 永远是 127.0.0.1，只看 IP 会把所有远程访问都当成管理员本机。
        /// </summary>
        public static bool IsLocalDirectRequest(HttpContext context)
        {
            if (context == null) return false;

            var req = context.Request;
            if (req.Headers.ContainsKey("X-Forwarded-For")) return false;
            if (req.Headers.ContainsKey("X-Forwarded-Host")) return false;
            if (req.Headers.ContainsKey("X-Forwarded-Proto")) return false;
            if (req.Headers.ContainsKey("X-Real-IP")) return false;
            if (req.Headers.ContainsKey("Forwarded")) return false;

            var ip = context.Connection.RemoteIpAddress;
            return ip != null && IPAddress.IsLoopback(ip);
        }

        /// <summary>
        /// 3.0.0.147：IP 匹配。支持精确 IP、x.x.x.*、CIDR（a.b.c.d/8|/16|/24）。
        /// 旧实现用 remoteIp.Contains(entry)，配置 192.168.7.1 会放过 192.168.7.100，等于白名单失效。
        /// </summary>
        private static bool MatchIp(string remoteIp, string entry)
        {
            if (string.IsNullOrEmpty(remoteIp) || string.IsNullOrEmpty(entry)) return false;
            if (entry == "*") return true;
            if (string.Equals(remoteIp, entry, StringComparison.OrdinalIgnoreCase)) return true;

            // x.x.x.* —— 前缀通配
            if (entry.EndsWith(".*"))
            {
                var prefix = entry.Substring(0, entry.Length - 1); // 保留末尾的点
                return remoteIp.StartsWith(prefix, StringComparison.OrdinalIgnoreCase);
            }

            // CIDR：只支持 /8 /16 /24 /32
            if (entry.Contains('/'))
            {
                var parts = entry.Split('/');
                if (parts.Length != 2) return false;
                if (!int.TryParse(parts[1], out var bits)) return false;

                var net = parts[0].Split('.');
                var host = remoteIp.Split('.');
                if (net.Length != 4 || host.Length != 4) return false;

                int octets;
                if (bits == 8) octets = 1;
                else if (bits == 16) octets = 2;
                else if (bits == 24) octets = 3;
                else if (bits == 32) octets = 4;
                else return false;

                for (int i = 0; i < octets; i++)
                {
                    if (!string.Equals(net[i], host[i], StringComparison.OrdinalIgnoreCase)) return false;
                }

                return true;
            }

            return false;
        }

        /// <summary>
        /// 停止管理后台 Web 服务
        /// </summary>
        public static void Stop()
        {
            try
            {
                _app?.StopAsync().Wait(TimeSpan.FromSeconds(5));
                SEnvir.Log("[Admin] 管理后台已停止");
            }
            catch (Exception ex)
            {
                SEnvir.Log($"[Admin] 管理后台停止失败: {ex.Message}");
            }
        }
    }
}
