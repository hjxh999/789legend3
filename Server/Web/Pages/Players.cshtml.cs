using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Server.Envir;
using Server.Web.Services;
using System.Collections.Generic;
using System.Linq;
using Library;
using Library.Network.GeneralPackets;

namespace Server.Web.Pages
{
    [Authorize]
    public class PlayersModel : PageModel
    {
        private readonly PlayerService _playerService;
        private readonly AuditService _audit;

        public PlayersModel(PlayerService playerService, AuditService audit)
        {
            _playerService = playerService;
            _audit = audit;
        }

        /// <summary>统一审计：踢人 / 召唤 / 升级 三个动作</summary>
        public override void OnPageHandlerExecuted(PageHandlerExecutedContext context)
        {
            if (!string.Equals(HttpContext.Request.Method, "POST", System.StringComparison.OrdinalIgnoreCase)) return;

            var handler = context.HandlerMethod?.Name;
            if (handler != "OnPostKick" && handler != "OnPostRecall" && handler != "OnPostLevelUp") return;

            // HandlerExecutedContext 不带参数，目标玩家直接从表单取
            var target = "-";
            try
            {
                if (context.HttpContext.Request.HasFormContentType)
                {
                    var form = context.HttpContext.Request.Form;
                    var name = form["playerName"].ToString();
                    if (!string.IsNullOrEmpty(name)) target = name;

                    var levels = form["levels"].ToString();
                    var rebirth = form["rebirth"].ToString();
                    var ops = new System.Collections.Generic.List<string>();
                    if (!string.IsNullOrEmpty(levels) && levels != "0") ops.Add($"+{levels} 级");
                    if (!string.IsNullOrEmpty(rebirth)) ops.Add($"转生 {rebirth}");
                    if (ops.Count > 0) target += $"（{string.Join("，", ops)}）";
                }
            }
            catch
            {
                // 表单读不到就只记动作
            }

            var action = handler switch
            {
                "OnPostKick" => "玩家-踢下线",
                "OnPostRecall" => "玩家-召唤",
                _ => "玩家-升级"
            };

            _audit.Write(HttpContext, action, target, Message ?? "");
        }

        public List<PlayerViewModel> Players { get; set; } = new();

        [BindProperty(SupportsGet = true)]
        public string? Keyword { get; set; }

        public string? Message { get; set; }

        private bool IsAjaxRequest()
        {
            if (HttpContext?.Request?.Headers == null) return false;
            return HttpContext.Request.Headers.TryGetValue("X-Requested-With", out var values)
                   && values.Any(v => v.Equals("XMLHttpRequest", System.StringComparison.OrdinalIgnoreCase));
        }

        public void OnGet()
        {
            if (!string.IsNullOrWhiteSpace(Keyword))
            {
                Players = _playerService.SearchPlayers(Keyword);
            }
            else
            {
                Players = _playerService.GetOnlinePlayers();
            }
        }

        public IActionResult OnPostRecall(string playerName)
        {
            try
            {
                // 3.0.0.147：查在线角色、管理员角色、传送全部回主线程执行
                var adminEmail = User.Identity?.Name;
                string failReason = null;
                bool recalled = false;

                SEnvir.RunOnMainThread(() =>
                {
                    var targetPlayer = _playerService.GetOnlinePlayer(playerName);
                    if (targetPlayer == null)
                    {
                        failReason = $"玩家 {playerName} 不在线";
                        return;
                    }

                    // 获取当前管理员的角色（如果在线）
                    var adminPlayer = SEnvir.Players.FirstOrDefault(p =>
                        p?.Character?.Account?.EMailAddress?.Equals(adminEmail, System.StringComparison.OrdinalIgnoreCase) == true);

                    if (adminPlayer == null)
                    {
                        failReason = "您当前不在线，无法召唤玩家";
                        return;
                    }

                    // 召唤到管理员身边（Teleport 会改地图格子占用表，必须主线程）
                    targetPlayer.Teleport(adminPlayer.CurrentMap, adminPlayer.CurrentLocation);
                    recalled = true;
                }, 5000, $"Players.Recall {playerName}");

                if (recalled)
                {
                    var result = new { success = true, message = $"已将 {playerName} 召唤到您身边" };
                    if (IsAjaxRequest()) return new JsonResult(result);

                    Message = result.message;
                    OnGet();
                    return Page();
                }

                var result2 = new { success = false, message = failReason ?? "服务器繁忙，召唤指令未在 5 秒内执行，请稍后重试" };
                if (IsAjaxRequest()) return new JsonResult(result2);

                Message = result2.message;
                OnGet();
                return Page();
            }
            catch (System.Exception ex)
            {
                var result = new { success = false, message = $"召唤失败: {ex.Message}" };
                if (IsAjaxRequest()) return new JsonResult(result);

                Message = result.message;
                OnGet();
                return Page();
            }
        }

        public IActionResult OnPostKick(string playerName)
        {
            try
            {
                // 3.0.0.147：断线会走 CleanUp 摘对象，必须在主线程做
                string failReason = null;
                bool kicked = false;

                SEnvir.RunOnMainThread(() =>
                {
                    var targetPlayer = _playerService.GetOnlinePlayer(playerName);
                    if (targetPlayer == null)
                    {
                        failReason = $"玩家 {playerName} 不在线";
                        return;
                    }

                    // 使用 AnotherUserAdmin 作为踢下线原因
                    targetPlayer.Connection?.TrySendDisconnect(new Disconnect
                    {
                        Reason = DisconnectReason.AnotherUserAdmin
                    });

                    kicked = true;
                }, 5000, $"Players.Kick {playerName}");

                if (kicked)
                {
                    var result = new { success = true, message = $"已将 {playerName} 踢下线" };
                    if (IsAjaxRequest()) return new JsonResult(result);

                    Message = result.message;
                    OnGet();
                    return Page();
                }

                var result2 = new { success = false, message = failReason ?? "服务器繁忙，踢人指令未在 5 秒内执行，请稍后重试" };
                if (IsAjaxRequest()) return new JsonResult(result2);

                Message = result2.message;
                OnGet();
                return Page();
            }
            catch (System.Exception ex)
            {
                var result = new { success = false, message = $"踢出失败: {ex.Message}" };
                if (IsAjaxRequest()) return new JsonResult(result);

                Message = result.message;
                OnGet();
                return Page();
            }
        }

        /// <summary>
        /// 提升玩家等级
        /// </summary>
        public IActionResult OnPostLevelUp(string playerName, int levels, int? rebirth)
        {
            // 检查权限
            if (!HasPermission(AccountIdentity.Admin))
            {
                return new JsonResult(new { success = false, message = "权限不足，需要 Admin 权限" });
            }

            try
            {
                var targetPlayer = _playerService.GetOnlinePlayer(playerName);
                if (targetPlayer == null)
                {
                    return new JsonResult(new { success = false, message = $"玩家 {playerName} 不在线" });
                }

                if (levels < 0)
                {
                    var result = new { success = false, message = "提升等级数不能为负数" };
                    if (IsAjaxRequest()) return new JsonResult(result);

                    Message = result.message;
                    OnGet();
                    return Page();
                }

                if (levels == 0 && !rebirth.HasValue)
                {
                    var result = new { success = false, message = "提升等级数和转生等级至少要填一项" };
                    if (IsAjaxRequest()) return new JsonResult(result);

                    Message = result.message;
                    OnGet();
                    return Page();
                }

                // 转生等级校验（0 = 取消转生）
                if (rebirth.HasValue && (rebirth.Value < 0 || rebirth.Value > Config.最高转生次数))
                {
                    var result = new { success = false, message = $"转生等级必须在 0-{Config.最高转生次数} 之间" };
                    if (IsAjaxRequest()) return new JsonResult(result);

                    Message = result.message;
                    OnGet();
                    return Page();
                }

                var cmd = new WebCommand
                {
                    Command = CommandType.LevelUpPlayer,
                    CharacterName = playerName,
                    Levels = levels,
                    Rebirth = rebirth ?? 0,
                    HasRebirth = rebirth.HasValue
                };

                // 3.0.0.107：必须交给主循环线程执行。
                // 直接在这里改 player 会与主循环的发包遍历并发，抛
                // InvalidOperationException（Collection was modified...），玩家当场掉线。
                var (ok, msg) = SEnvir.RunWebCommandOnMainThread(cmd, 5000);

                var payload = new
                {
                    success = ok,
                    message = msg,
                    newLevel = cmd.NewLevel,
                    newRebirth = cmd.NewRebirth
                };
                if (IsAjaxRequest()) return new JsonResult(payload);

                Message = msg;
                OnGet();
                return Page();
            }
            catch (System.Exception ex)
            {
                var result = new { success = false, message = $"提升等级失败: {ex.Message}" };
                if (IsAjaxRequest()) return new JsonResult(result);

                Message = result.message;
                OnGet();
                return Page();
            }
        }

        /// <summary>
        /// 检查权限
        /// </summary>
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
    }
}
