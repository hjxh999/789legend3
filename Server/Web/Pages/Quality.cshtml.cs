using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Server.Envir;
using Library;
using System;
using System.Collections.Generic;
using System.Linq;

namespace Server.Web.Pages
{
    /// <summary>
    /// 极品属性（掉落装备随机附加词条）的参数页。
    /// 规则保存在 datas/QualityRules.json，点“保存”会先按时间备份旧文件再写入，并立即生效（不用重启、不用重启服）。
    /// </summary>
    [Authorize]
    public class QualityModel : PageModel
    {
        public ItemQualityConfig Config { get; set; } = new();
        public string? Message { get; set; }
        public string? MessageType { get; set; } = "info";

        public int RuleCount => Config.Rules.Count;

        public static string StatName(Stat s) => Server.Web.Services.StatDisplay.StatName(s);

        // 属性下拉共用一份 JSON，避免每行渲染上百个 option
        public string StatsJson { get; } = System.Text.Json.JsonSerializer.Serialize(
            Enum.GetValues(typeof(Stat)).Cast<Stat>().Select(s => new { v = s.ToString(), t = Server.Web.Services.StatDisplay.StatName(s) }));

        public List<(string Value, string Name)> ItemTypes { get; } = new()
        {
            ("Weapon", "武器"),
            ("Shield", "盾牌"),
            ("Armour", "衣服"),
            ("Helmet", "头盔"),
            ("Necklace", "项链"),
            ("Bracelet", "手镯"),
            ("Ring", "戒指"),
            ("Shoes", "靴子"),
        };

        public List<(int Value, string Name)> Groups { get; } = new()
        {
            (0, "单个属性"),
            (1, "魔法 MC/SC"),
            (2, "元素攻击(+)"),
            (3, "元素抗性(+)"),
            (4, "元素抗性(-)"),
            (5, "魔法百分比"),
        };

        public static string TypeName(string type)
        {
            return type switch
            {
                "Weapon" => "武器",
                "Shield" => "盾牌",
                "Armour" => "衣服",
                "Helmet" => "头盔",
                "Necklace" => "项链",
                "Bracelet" => "手镯",
                "Ring" => "戒指",
                "Shoes" => "靴子",
                _ => type
            };
        }

        public static string GroupName(int group)
        {
            return group switch
            {
                0 => "单个属性",
                1 => "魔法 MC/SC",
                2 => "元素攻击(+)",
                3 => "元素抗性(+)",
                4 => "元素抗性(-)",
                5 => "魔法百分比",
                _ => $"未知({group})"
            };
        }

        /// <summary>一行词条在页面上的显示名：单个属性显示属性中文名，其它分组显示分组名</summary>
        public static string RuleName(QualityRule r)
        {
            if (r.Group == 0 && !string.IsNullOrEmpty(r.Stat))
            {
                if (Enum.TryParse(r.Stat, true, out Stat s)) return StatName(s);
                return r.Stat;
            }
            return GroupName(r.Group);
        }

        private bool HasPermission(AccountIdentity required)
        {

            var permissionClaim = User.FindFirst("Permission")?.Value;
            if (string.IsNullOrEmpty(permissionClaim)) return false;
            if (int.TryParse(permissionClaim, out int permValue)) return permValue >= (int)required;
            return false;
        }

        public void OnGet()
        {
            Config = ItemQuality.Current;
        }

        private int ToInt(string? v, int def)
        {
            return int.TryParse(v, out int i) ? i : def;
        }

        /// <summary>整表保存：改动写 datas/QualityRules.json（旧文件按时间备份），并立即生效。
        /// 控件按行编号（ruleType_0、ruleChance_0…），逐行按名字读取，不依赖并行数组对齐。</summary>
        public IActionResult OnPostSaveAll(int chanceDenominator, int rarityMultiplier, int rowCount)
        {
            if (!HasPermission(AccountIdentity.Admin))
            {
                Config = ItemQuality.Current;
                Message = "权限不足，需要 Admin 权限";
                MessageType = "danger";
                return Page();
            }

            try
            {
                if (rowCount < 0 || rowCount > 5000)
                {
                    Config = ItemQuality.Current;
                    Message = $"提交的行数异常（{rowCount}），请刷新本页重试。";
                    MessageType = "danger";
                    return Page();
                }

                var form = Request.Form;

                if (chanceDenominator <= 0) chanceDenominator = 15;
                if (rarityMultiplier <= 0) rarityMultiplier = 2;

                var cfg = new ItemQualityConfig
                {
                    ChanceDenominator = chanceDenominator,
                    RarityMultiplier = rarityMultiplier
                };

                int kept = 0, deleted = 0, disabled = 0, skipped = 0;

                for (int i = 0; i < rowCount; i++)
                {
                    string del = form[$"ruleDel_{i}"].ToString();
                    if (del == "1")
                    {
                        deleted++;
                        continue;
                    }

                    string type = form[$"ruleType_{i}"].ToString().Trim();
                    string stat = form[$"ruleStat_{i}"].ToString().Trim();
                    int group = ToInt(form[$"ruleGroup_{i}"].ToString(), 0);

                    var rule = new QualityRule
                    {
                        ItemType = string.IsNullOrWhiteSpace(type) ? "Weapon" : type,
                        Group = group,
                        Stat = stat,
                        Chance = ToInt(form[$"ruleChance_{i}"].ToString(), 0),
                        Value = ToInt(form[$"ruleValue_{i}"].ToString(), 1),
                        Bonus1Chance = ToInt(form[$"ruleB1C_{i}"].ToString(), 0),
                        Bonus1Value = ToInt(form[$"ruleB1V_{i}"].ToString(), 0),
                        Bonus2Chance = ToInt(form[$"ruleB2C_{i}"].ToString(), 0),
                        Bonus2Value = ToInt(form[$"ruleB2V_{i}"].ToString(), 0),
                        Enabled = form[$"ruleEnabled_{i}"].ToString() == "1"
                    };

                    if (rule.Group == 0 && string.IsNullOrWhiteSpace(rule.Stat))
                    {
                        skipped++;
                        continue;
                    }

                    if (!rule.Enabled) disabled++;

                    cfg.Rules.Add(rule);
                    kept++;
                }

                string backup = ItemQuality.Save(cfg);

                Config = ItemQuality.Current;

                Message = $"已保存 {kept} 条规则（停用 {disabled} 条、删除 {deleted} 条、跳过无效 {skipped} 条），立即生效；" +
                          (string.IsNullOrEmpty(backup) ? "旧文件没有备份（首次生成）。" : $"旧文件已备份为 {System.IO.Path.GetFileName(backup)}。");
                MessageType = "success";
            }
            catch (Exception ex)
            {
                Config = ItemQuality.Current;
                Message = $"保存极品规则失败：{ex.Message}";
                MessageType = "danger";
            }

            return Page();
        }

        /// <summary>恢复成原版硬编码数值（覆盖前同样按时间备份）</summary>
        public IActionResult OnPostResetDefault()
        {
            if (!HasPermission(AccountIdentity.Admin))
            {
                Config = ItemQuality.Current;
                Message = "权限不足，需要 Admin 权限";
                MessageType = "danger";
                return Page();
            }

            try
            {
                string backup = ItemQuality.Save(ItemQuality.CreateDefault());
                Config = ItemQuality.Current;
                Message = "已恢复默认规则（原版数值），立即生效；" +
                          (string.IsNullOrEmpty(backup) ? "旧文件没有备份（首次生成）。" : $"旧文件已备份为 {System.IO.Path.GetFileName(backup)}。");
                MessageType = "success";
            }
            catch (Exception ex)
            {
                Config = ItemQuality.Current;
                Message = $"恢复默认失败：{ex.Message}";
                MessageType = "danger";
            }

            return Page();
        }

        /// <summary>新增一条规则（追加到列表末尾，落盘后就生效）</summary>
        public IActionResult OnPostAddRule(string itemType, int group, string stat, int chance, int value,
            int b1c, int b1v, int b2c, int b2v)
        {
            if (!HasPermission(AccountIdentity.Admin))
            {
                Config = ItemQuality.Current;
                Message = "权限不足，需要 Admin 权限";
                MessageType = "danger";
                return Page();
            }

            try
            {
                if (group == 0 && string.IsNullOrWhiteSpace(stat))
                {
                    Config = ItemQuality.Current;
                    Message = "分组选“单个属性”时必须选一个属性。";
                    MessageType = "warning";
                    return Page();
                }

                var cfg = ItemQuality.Current.Clone();

                cfg.Rules.Add(new QualityRule
                {
                    ItemType = string.IsNullOrWhiteSpace(itemType) ? "Weapon" : itemType,
                    Group = group,
                    Stat = (stat ?? "").Trim(),
                    Chance = chance,
                    Value = value,
                    Bonus1Chance = b1c,
                    Bonus1Value = b1v,
                    Bonus2Chance = b2c,
                    Bonus2Value = b2v,
                    Enabled = true
                });

                ItemQuality.Save(cfg);
                Config = ItemQuality.Current;

                Message = $"已新增规则：{TypeName(itemType)} / {GroupName(group)}，立即生效。";
                MessageType = "success";
            }
            catch (Exception ex)
            {
                Config = ItemQuality.Current;
                Message = $"新增规则失败：{ex.Message}";
                MessageType = "danger";
            }

            return Page();
        }
    }
}
