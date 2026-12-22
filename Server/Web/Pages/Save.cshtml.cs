using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Server.Envir;
using Zircon.Server.Models;
using Library;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace Server.Web.Pages
{
    /// <summary>
    /// 全局“保存并生效”按钮的处理页：
    /// 1) 立即把后台内存中的改动（商城/任务/套装/物品/怪物等 System 数据）写回 System.db；
    /// 2) 写回前 MirDB 会自动把旧库改名备份到 datas/Database/Backup/System/System 年月日 时分秒.db；
    /// 3) 刷新下发给客户端的 System.db 缓存，客户端下次登录即拿到新数据。
    /// </summary>
    [Authorize]
    [IgnoreAntiforgeryToken]
    public class SaveModel : PageModel
    {
        private readonly Server.Web.Services.AuditService _audit;

        public SaveModel(Server.Web.Services.AuditService audit)
        {
            _audit = audit;
        }

        private bool HasPermission(AccountIdentity required)
        {
            var permissionClaim = User.FindFirst("Permission")?.Value;
            if (string.IsNullOrEmpty(permissionClaim)) return false;

            if (int.TryParse(permissionClaim, out int permValue))
                return permValue >= (int)required;

            return false;
        }

        public IActionResult OnPost()
        {
            if (!HasPermission(AccountIdentity.Admin))
                return new JsonResult(new { success = false, message = "权限不足，需要 Admin 权限" });

            try
            {
                string dbDir = Path.Combine(Directory.GetCurrentDirectory(), "datas", "Database");
                string systemDb = Path.Combine(dbDir, "System.db");
                string backupDir = Path.Combine(dbDir, "Backup", "System");

                // 1) 先手动做一份“按时间命名”的备份（无论本次有没有改动都留一份）
                string? backupName = null;
                if (System.IO.File.Exists(systemDb))
                {
                    Directory.CreateDirectory(backupDir);

                    string stamp = DateTime.Now.ToString("yyyy-MM-dd HH-mm-ss");
                    string target = Path.Combine(backupDir, $"System {stamp}.db");

                    int idx = 1;
                    while (System.IO.File.Exists(target) && idx < 1000)
                    {
                        target = Path.Combine(backupDir, $"System {stamp} ({idx}).db");
                        idx++;
                    }

                    System.IO.File.Copy(systemDb, target);
                    backupName = Path.GetFileName(target);
                }

                // 2) 改动入队，由后台队列异步序列化写回数据库（System.db + Users.db）
                SEnvir.QueueSaveSystem("后台全量保存");

                SEnvir.Log("[Admin] 后台改动已入队保存" + (backupName == null ? "" : $"，备份：{backupName}"));

                _audit.Write(HttpContext, "全局-保存并生效", backupName ?? "无备份", "后台改动已入队写库");

                return new JsonResult(new
                {
                    success = true,
                    message = backupName == null
                        ? "已排队保存（后台异步落库，客户端重新登录即可同步新数据）"
                        : $"已排队保存，数据库已备份为：{backupName}",
                    backup = backupName,
                });
            }
            catch (Exception ex)
            {
                _audit.Write(HttpContext, "全局-保存并生效", "-", "失败：" + ex.Message);
                return new JsonResult(new { success = false, message = $"保存失败: {ex.Message}" });
            }
        }
    }
}

