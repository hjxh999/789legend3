using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Library;
using Library.SystemModels;
using Server.DBModels;
using Server.Envir;
using Server.Web.Services;
using System;
using System.Collections.Generic;
using System.Linq;

namespace Server.Web.Pages
{
    /// <summary>
    /// C289 师徒系统后台：5 项设置 + 按师傅名查询名下徒弟
    /// </summary>
    [Authorize]
    public class MasterModel : PageModel
    {
        private readonly ConfigService _configService;

        public MasterModel(ConfigService configService)
        {
            _configService = configService;
        }

        public string? Message { get; set; }
        public string? MessageType { get; set; } = "info";

        /// <summary>师徒设置分组（Config 的 Master 段）</summary>
        public ConfigService.ConfigSectionInfo? Section { get; set; }

        /// <summary>查询用的师傅名</summary>
        [BindProperty(SupportsGet = true)]
        public string? MasterName { get; set; }

        public List<PupilRow> Pupils { get; set; } = new();

        public class PupilRow
        {
            public string Name { get; set; } = "";
            public int Level { get; set; }
            public int Rebirth { get; set; }
            public string ClassName { get; set; } = "";
            public int ShengWang { get; set; }
            public string Skills { get; set; } = "未选择";
            public bool SkillSet { get; set; }
            public DateTime LastLogin { get; set; }
        }

        public void OnGet()
        {
            if (!HasPermission(AccountIdentity.Admin))
            {
                Message = "权限不足，需要 Admin 或更高权限才能访问师徒系统";
                MessageType = "danger";
                return;
            }

            LoadSection();

            if (!string.IsNullOrWhiteSpace(MasterName))
                LoadPupils(MasterName.Trim());
        }

        public IActionResult OnPostSave()
        {
            if (!HasPermission(AccountIdentity.SuperAdmin))
            {
                Message = "权限不足，需要 SuperAdmin 权限才能修改师徒设置";
                MessageType = "danger";
                LoadSection();
                return Page();
            }

            try
            {
                LoadSection();

                if (Section == null)
                {
                    Message = "找不到 Master 配置分组";
                    MessageType = "danger";
                    return Page();
                }

                var configs = new Dictionary<string, string>();

                foreach (var item in Section.Items)
                {
                    string? value = Request.Form[$"config_{item.Key}"].FirstOrDefault();
                    if (value != null) configs[item.Key] = value;
                }

                var (success, message, count) = _configService.UpdateConfigs(configs);

                if (!success)
                {
                    Message = message;
                    MessageType = "danger";
                    LoadSection();
                    return Page();
                }

                var (saveSuccess, saveMessage) = _configService.SaveToFile();

                if (saveSuccess)
                {
                    Message = $"已保存 {count} 项师徒设置到 Server.ini";
                    MessageType = "success";
                    SEnvir.Log($"[Admin] {User.Identity?.Name ?? "Unknown"} 更新了师徒系统设置（{count} 项）");
                }
                else
                {
                    Message = $"设置已更新，但写入 Server.ini 失败：{saveMessage}";
                    MessageType = "warning";
                }
            }
            catch (Exception ex)
            {
                Message = $"保存师徒设置出错：{ex.Message}";
                MessageType = "danger";
                SEnvir.Log($"[Admin] 保存师徒设置异常: {ex}");
            }

            LoadSection();
            return Page();
        }

        private void LoadSection()
        {
            Section = _configService.GetAllConfigSections().FirstOrDefault(s => s.Name == "Master");
        }

        private void LoadPupils(string masterName)
        {
            var list = SEnvir.CharacterInfoList?.Binding;

            if (list == null) return;

            foreach (CharacterInfo info in list.Where(x => x != null && !x.Deleted &&
                         string.Equals(x.MasterName, masterName, StringComparison.OrdinalIgnoreCase))
                     .OrderByDescending(x => x.Level))
            {
                List<int> indexes = new List<int>();

                if (info.PupilSkill1 > 0) indexes.Add(info.PupilSkill1);
                if (info.PupilSkill2 > 0) indexes.Add(info.PupilSkill2);
                if (info.PupilSkill3 > 0) indexes.Add(info.PupilSkill3);

                List<string> names = new List<string>();

                foreach (int index in indexes)
                {
                    MagicInfo magic = SEnvir.MagicInfoList?.Binding?.FirstOrDefault(m => m.Index == index);
                    names.Add(magic?.Name ?? $"技能{index}");
                }

                Pupils.Add(new PupilRow
                {
                    Name = info.CharacterName ?? "",
                    Level = info.Level,
                    Rebirth = info.Rebirth,
                    ClassName = info.Class.ToString(),
                    ShengWang = info.ShengWang,
                    Skills = names.Count == 0 ? "未选择" : string.Join("、", names),
                    SkillSet = info.PupilSkillSet,
                    LastLogin = info.LastLogin,
                });
            }
        }

        private bool HasPermission(AccountIdentity required)
        {
            var permissionClaim = User.FindFirst("Permission")?.Value;
            if (string.IsNullOrEmpty(permissionClaim)) return false;

            if (int.TryParse(permissionClaim, out int permValue))
                return permValue >= (int)required;

            return false;
        }
    }
}
