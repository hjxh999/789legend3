using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Server.Envir;
using Zircon.Server.Models;
using Library;
using Library.SystemModels;
using System;
using System.Collections.Generic;
using System.Linq;

namespace Server.Web.Pages
{
    /// <summary>
    /// 任务管理：直接增删改 QuestInfo / QuestTask / QuestReward / QuestRequirement，
    /// 运行时由 NPC 的 StartQuests / FinishQuests 与玩家任务进度使用。
    /// </summary>
    [Authorize]
    public class QuestsModel : PageModel
    {
        public List<QuestInfo> Quests { get; set; } = new();

        [BindProperty(SupportsGet = true)]
        public string? Keyword { get; set; }

        public string? Message { get; set; }

        public List<QuestTaskType> TaskTypes => Enum.GetValues(typeof(QuestTaskType)).Cast<QuestTaskType>().ToList();
        public List<QuestRequirementType> RequirementTypes => Enum.GetValues(typeof(QuestRequirementType)).Cast<QuestRequirementType>().ToList();
        public List<RequiredClass> Classes => Enum.GetValues(typeof(RequiredClass)).Cast<RequiredClass>().ToList();

        public static string TaskTypeName(QuestTaskType t) => t switch
        {
            QuestTaskType.KillMonster => "击杀怪物",
            QuestTaskType.GainItem => "获得物品",
            _ => t.ToString(),
        };

        public static string ReqTypeName(QuestRequirementType r) => r switch
        {
            QuestRequirementType.MinLevel => "最低等级",
            QuestRequirementType.MaxLevel => "最高等级",
            QuestRequirementType.NotAccepted => "未接取过",
            QuestRequirementType.HaveCompleted => "已完成过",
            QuestRequirementType.HaveNotCompleted => "未完成过",
            QuestRequirementType.Class => "指定职业",
            _ => r.ToString(),
        };

        private bool HasPermission(AccountIdentity required)
        {
            var permissionClaim = User.FindFirst("Permission")?.Value;
            if (string.IsNullOrEmpty(permissionClaim)) return false;

            if (int.TryParse(permissionClaim, out int permValue))
                return permValue >= (int)required;

            return false;
        }

        public void OnGet()
        {
            LoadQuests();
        }

        private void LoadQuests()
        {
            Quests.Clear();

            if (SEnvir.QuestInfoList?.Binding == null) return;

            var query = SEnvir.QuestInfoList.Binding.AsEnumerable();

            if (!string.IsNullOrWhiteSpace(Keyword))
            {
                string kw = Keyword.Trim();
                query = query.Where(q =>
                    (q.QuestName?.Contains(kw, StringComparison.OrdinalIgnoreCase) ?? false) ||
                    q.Index.ToString().Contains(kw) ||
                    (q.StartNPC != null && (q.StartNPC.NPCName?.Contains(kw, StringComparison.OrdinalIgnoreCase) ?? false)));
            }

            Quests = query.OrderBy(q => q.Index).ToList();
        }

        private QuestInfo? FindQuest(int questIndex)
        {
            if (SEnvir.QuestInfoList?.Binding == null) return null;
            return SEnvir.QuestInfoList.Binding.FirstOrDefault(q => q.Index == questIndex);
        }

        private ItemInfo? FindItem(int itemIndex)
        {
            if (itemIndex <= 0 || SEnvir.ItemInfoList?.Binding == null) return null;
            return SEnvir.ItemInfoList.Binding.FirstOrDefault(i => i.Index == itemIndex);
        }

        private MonsterInfo? FindMonster(int monsterIndex)
        {
            if (monsterIndex <= 0 || SEnvir.MonsterInfoList?.Binding == null) return null;
            return SEnvir.MonsterInfoList.Binding.FirstOrDefault(m => m.Index == monsterIndex);
        }

        public IActionResult OnPostCreateQuest(string? questName)
        {
            if (!HasPermission(AccountIdentity.Admin))
            {
                Message = "权限不足，需要 Admin 权限";
                LoadQuests();
                return Page();
            }

            try
            {
                if (string.IsNullOrWhiteSpace(questName))
                {
                    Message = "任务名称不能为空";
                    LoadQuests();
                    return Page();
                }

                var quest = SEnvir.CreateOnMainThread(SEnvir.QuestInfoList, "Quests.CreateQuest");
                if (quest == null)
                {
                    Message = "创建任务失败";
                    LoadQuests();
                    return Page();
                }

                quest.QuestName = questName.Trim();
                Message = $"已创建任务“{quest.QuestName}”（ID {quest.Index}）。接着把开始/结束NPC、任务目标、奖励补上，最后点“保存并生效”。";
            }
            catch (Exception ex)
            {
                Message = $"创建任务失败: {ex.Message}";
            }

            LoadQuests();
            return Page();
        }

        public IActionResult OnPostUpdateQuest(int questIndex, string? questName, string? acceptText, string? progressText,
            string? completedText, string? archiveText, int startNpcIndex, int finishNpcIndex)
        {
            if (!HasPermission(AccountIdentity.Admin))
            {
                Message = "权限不足，需要 Admin 权限";
                LoadQuests();
                return Page();
            }

            try
            {
                var quest = FindQuest(questIndex);
                if (quest == null)
                {
                    Message = $"任务 {questIndex} 不存在";
                    LoadQuests();
                    return Page();
                }

                if (!string.IsNullOrWhiteSpace(questName)) quest.QuestName = questName.Trim();

                quest.AcceptText = acceptText ?? "";
                quest.ProgressText = progressText ?? "";
                quest.CompletedText = completedText ?? "";
                quest.ArchiveText = archiveText ?? "";

                quest.StartNPC = startNpcIndex > 0
                    ? SEnvir.NPCInfoList?.Binding?.FirstOrDefault(n => n.Index == startNpcIndex)
                    : null;

                quest.FinishNPC = finishNpcIndex > 0
                    ? SEnvir.NPCInfoList?.Binding?.FirstOrDefault(n => n.Index == finishNpcIndex)
                    : null;

                Message = $"任务“{quest.QuestName}”已更新（内存），点“保存并生效”写库。";
            }
            catch (Exception ex)
            {
                Message = $"修改任务失败: {ex.Message}";
            }

            LoadQuests();
            return Page();
        }

        public IActionResult OnPostDeleteQuest(int questIndex)
        {
            if (!HasPermission(AccountIdentity.SuperAdmin))
            {
                Message = "权限不足，删除任务需要 SuperAdmin 权限";
                LoadQuests();
                return Page();
            }

            try
            {
                var quest = FindQuest(questIndex);
                if (quest == null)
                {
                    Message = $"任务 {questIndex} 不存在";
                    LoadQuests();
                    return Page();
                }

                string name = quest.QuestName ?? "(无名)";

                foreach (var task in quest.Tasks.ToList())
                {
                    foreach (var d in task.MonsterDetails.ToList()) SEnvir.DeleteOnMainThread(d, "Quests.DeleteMonsterDetail");
                    SEnvir.DeleteOnMainThread(task, "Quests.DeleteTask");
                }

                foreach (var reward in quest.Rewards.ToList()) SEnvir.DeleteOnMainThread(reward, "Quests.DeleteReward");
                foreach (var req in quest.Requirements.ToList()) SEnvir.DeleteOnMainThread(req, "Quests.DeleteRequirement");

                SEnvir.DeleteOnMainThread(quest, "Quests.DeleteQuest");

                Message = $"已删除任务“{name}”（含子任务/奖励/条件），记得点“保存并生效”。";
            }
            catch (Exception ex)
            {
                Message = $"删除任务失败: {ex.Message}";
            }

            LoadQuests();
            return Page();
        }

        public IActionResult OnPostAddTask(int questIndex, int taskType, int itemIndex, string? mobDescription, int amount)
        {
            if (!HasPermission(AccountIdentity.Admin))
            {
                Message = "权限不足，需要 Admin 权限";
                LoadQuests();
                return Page();
            }

            try
            {
                var quest = FindQuest(questIndex);
                if (quest == null)
                {
                    Message = $"任务 {questIndex} 不存在";
                    LoadQuests();
                    return Page();
                }

                var task = SEnvir.CreateOnMainThread(SEnvir.QuestTaskList, "Quests.CreateTask");
                if (task == null)
                {
                    Message = "创建任务目标失败";
                    LoadQuests();
                    return Page();
                }

                task.Quest = quest;
                task.Task = (QuestTaskType)taskType;
                task.ItemParameter = FindItem(itemIndex);
                task.MobDescription = mobDescription ?? "";
                task.Amount = amount <= 0 ? 1 : amount;

                Message = $"已给任务“{quest.QuestName}”增加目标：{task.Task}（ID {task.Index}）。击杀类目标还需在下面加“杀什么怪”。";
            }
            catch (Exception ex)
            {
                Message = $"增加任务目标失败: {ex.Message}";
            }

            LoadQuests();
            return Page();
        }

        public IActionResult OnPostUpdateTask(int taskIndex, int questIndex, int taskType, int itemIndex, string? mobDescription, int amount)
        {
            if (!HasPermission(AccountIdentity.Admin))
            {
                Message = "权限不足，需要 Admin 权限";
                LoadQuests();
                return Page();
            }

            try
            {
                var task = SEnvir.QuestTaskList?.Binding?.FirstOrDefault(t => t.Index == taskIndex);
                var quest = FindQuest(questIndex);

                if (task == null || quest == null)
                {
                    Message = "任务目标或所属任务不存在";
                    LoadQuests();
                    return Page();
                }

                task.Quest = quest;
                task.Task = (QuestTaskType)taskType;
                task.ItemParameter = FindItem(itemIndex);
                task.MobDescription = mobDescription ?? "";
                task.Amount = amount <= 0 ? 1 : amount;

                Message = $"任务目标 {taskIndex} 已更新。";
            }
            catch (Exception ex)
            {
                Message = $"修改任务目标失败: {ex.Message}";
            }

            LoadQuests();
            return Page();
        }

        public IActionResult OnPostDeleteTask(int taskIndex)
        {
            if (!HasPermission(AccountIdentity.Admin))
            {
                Message = "权限不足，需要 Admin 权限";
                LoadQuests();
                return Page();
            }

            try
            {
                var task = SEnvir.QuestTaskList?.Binding?.FirstOrDefault(t => t.Index == taskIndex);
                if (task == null)
                {
                    Message = $"任务目标 {taskIndex} 不存在";
                    LoadQuests();
                    return Page();
                }

                foreach (var d in task.MonsterDetails.ToList()) SEnvir.DeleteOnMainThread(d, "Quests.DeleteMonsterDetail");
                SEnvir.DeleteOnMainThread(task, "Quests.DeleteTask");
                Message = $"已删除任务目标 {taskIndex}。";
            }
            catch (Exception ex)
            {
                Message = $"删除任务目标失败: {ex.Message}";
            }

            LoadQuests();
            return Page();
        }

        public IActionResult OnPostAddReward(int questIndex, int itemIndex, int amount, bool choice, bool bound, int duration, int reqClass)
        {
            if (!HasPermission(AccountIdentity.Admin))
            {
                Message = "权限不足，需要 Admin 权限";
                LoadQuests();
                return Page();
            }

            try
            {
                var quest = FindQuest(questIndex);
                var item = FindItem(itemIndex);

                if (quest == null)
                {
                    Message = $"任务 {questIndex} 不存在";
                    LoadQuests();
                    return Page();
                }

                if (item == null)
                {
                    Message = $"物品ID {itemIndex} 不存在，请先查物品ID";
                    LoadQuests();
                    return Page();
                }

                var reward = SEnvir.CreateOnMainThread(SEnvir.QuestRewardList, "Quests.CreateReward");
                if (reward == null)
                {
                    Message = "创建任务奖励失败";
                    LoadQuests();
                    return Page();
                }

                reward.Quest = quest;
                reward.Item = item;
                reward.Amount = amount <= 0 ? 1 : amount;
                reward.Choice = choice;
                reward.Bound = bound;
                reward.Duration = duration < 0 ? 0 : duration;
                reward.Class = (RequiredClass)reqClass;

                Message = $"已给任务“{quest.QuestName}”增加奖励：{item.ItemName} x{reward.Amount}（ID {reward.Index}）。";
            }
            catch (Exception ex)
            {
                Message = $"增加任务奖励失败: {ex.Message}";
            }

            LoadQuests();
            return Page();
        }

        public IActionResult OnPostUpdateReward(int rewardIndex, int questIndex, int itemIndex, int amount, bool choice, bool bound, int duration, int reqClass)
        {
            if (!HasPermission(AccountIdentity.Admin))
            {
                Message = "权限不足，需要 Admin 权限";
                LoadQuests();
                return Page();
            }

            try
            {
                var reward = SEnvir.QuestRewardList?.Binding?.FirstOrDefault(r => r.Index == rewardIndex);
                var quest = FindQuest(questIndex);
                var item = FindItem(itemIndex);

                if (reward == null || quest == null || item == null)
                {
                    Message = "任务奖励/所属任务/物品不存在";
                    LoadQuests();
                    return Page();
                }

                reward.Quest = quest;
                reward.Item = item;
                reward.Amount = amount <= 0 ? 1 : amount;
                reward.Choice = choice;
                reward.Bound = bound;
                reward.Duration = duration < 0 ? 0 : duration;
                reward.Class = (RequiredClass)reqClass;

                Message = $"任务奖励 {rewardIndex} 已更新。";
            }
            catch (Exception ex)
            {
                Message = $"修改任务奖励失败: {ex.Message}";
            }

            LoadQuests();
            return Page();
        }

        public IActionResult OnPostDeleteReward(int rewardIndex)
        {
            if (!HasPermission(AccountIdentity.Admin))
            {
                Message = "权限不足，需要 Admin 权限";
                LoadQuests();
                return Page();
            }

            try
            {
                var reward = SEnvir.QuestRewardList?.Binding?.FirstOrDefault(r => r.Index == rewardIndex);
                if (reward == null)
                {
                    Message = $"任务奖励 {rewardIndex} 不存在";
                }
                else
                {
                    SEnvir.DeleteOnMainThread(reward, "Quests.DeleteReward");
                    Message = $"已删除任务奖励 {rewardIndex}。";
                }
            }
            catch (Exception ex)
            {
                Message = $"删除任务奖励失败: {ex.Message}";
            }

            LoadQuests();
            return Page();
        }

        public IActionResult OnPostAddRequirement(int questIndex, int reqType, int intParam, int reqClass, int questParam)
        {
            if (!HasPermission(AccountIdentity.Admin))
            {
                Message = "权限不足，需要 Admin 权限";
                LoadQuests();
                return Page();
            }

            try
            {
                var quest = FindQuest(questIndex);
                if (quest == null)
                {
                    Message = $"任务 {questIndex} 不存在";
                    LoadQuests();
                    return Page();
                }

                var req = SEnvir.CreateOnMainThread(SEnvir.QuestRequirementList, "Quests.CreateRequirement");
                if (req == null)
                {
                    Message = "创建任务条件失败";
                    LoadQuests();
                    return Page();
                }

                req.Quest = quest;
                req.Requirement = (QuestRequirementType)reqType;
                req.IntParameter1 = intParam;
                req.Class = (RequiredClass)reqClass;
                req.QuestParameter = FindQuest(questParam);

                Message = $"已给任务“{quest.QuestName}”增加条件：{req.Requirement}。";
            }
            catch (Exception ex)
            {
                Message = $"增加任务条件失败: {ex.Message}";
            }

            LoadQuests();
            return Page();
        }

        public IActionResult OnPostDeleteRequirement(int requirementIndex)
        {
            if (!HasPermission(AccountIdentity.Admin))
            {
                Message = "权限不足，需要 Admin 权限";
                LoadQuests();
                return Page();
            }

            try
            {
                var req = SEnvir.QuestRequirementList?.Binding?.FirstOrDefault(r => r.Index == requirementIndex);
                if (req == null)
                {
                    Message = $"任务条件 {requirementIndex} 不存在";
                }
                else
                {
                    SEnvir.DeleteOnMainThread(req, "Quests.DeleteRequirement");
                    Message = $"已删除任务条件 {requirementIndex}。";
                }
            }
            catch (Exception ex)
            {
                Message = $"删除任务条件失败: {ex.Message}";
            }

            LoadQuests();
            return Page();
        }

        public IActionResult OnPostAddMonsterDetail(int taskIndex, int monsterIndex, int chance, int amount, int dropSet)
        {
            if (!HasPermission(AccountIdentity.Admin))
            {
                Message = "权限不足，需要 Admin 权限";
                LoadQuests();
                return Page();
            }

            try
            {
                var task = SEnvir.QuestTaskList?.Binding?.FirstOrDefault(t => t.Index == taskIndex);
                var monster = FindMonster(monsterIndex);

                if (task == null)
                {
                    Message = $"任务目标 {taskIndex} 不存在";
                    LoadQuests();
                    return Page();
                }

                if (monster == null)
                {
                    Message = $"怪物ID {monsterIndex} 不存在";
                    LoadQuests();
                    return Page();
                }

                var detail = SEnvir.CreateOnMainThread(SEnvir.QuestTaskMonsterDetailsList, "Quests.CreateMonsterDetail");
                if (detail == null)
                {
                    Message = "创建击杀怪条件失败";
                    LoadQuests();
                    return Page();
                }

                detail.Task = task;
                detail.Monster = monster;
                detail.Chance = chance <= 0 ? 1 : chance;
                detail.Amount = amount <= 0 ? 1 : amount;
                detail.DropSet = dropSet < 0 ? 0 : dropSet;

                Message = $"任务目标 {taskIndex} 已加入击杀怪：{monster.MonsterName}。";
            }
            catch (Exception ex)
            {
                Message = $"增加击杀怪条件失败: {ex.Message}";
            }

            LoadQuests();
            return Page();
        }

        public IActionResult OnPostDeleteMonsterDetail(int detailIndex)
        {
            if (!HasPermission(AccountIdentity.Admin))
            {
                Message = "权限不足，需要 Admin 权限";
                LoadQuests();
                return Page();
            }

            try
            {
                var detail = SEnvir.QuestTaskMonsterDetailsList?.Binding?.FirstOrDefault(d => d.Index == detailIndex);
                if (detail == null)
                {
                    Message = $"击杀怪条件 {detailIndex} 不存在";
                }
                else
                {
                    SEnvir.DeleteOnMainThread(detail, "Quests.DeleteMonsterDetail");
                    Message = $"已删除击杀怪条件 {detailIndex}。";
                }
            }
            catch (Exception ex)
            {
                Message = $"删除击杀怪条件失败: {ex.Message}";
            }

            LoadQuests();
            return Page();
        }
    }
}

