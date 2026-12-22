using System;
using System.Drawing;
using Library;
using Library.Network;
using Library.SystemModels;
using Server.DBModels;
using Server.Envir;
using S = Library.Network.ServerPackets;

namespace Zircon.Server.Models
{
    public class NPCObject : MapObject
    {
        public override ObjectType Race {get{return ObjectType.NPC;}}

        public NPCInfo NPCInfo;

        public override string Name {get{return NPCInfo.NPCName;}}

        public override bool Blocking { get { return Visible; } }


        /// <summary>C290：页面跳转次数上限。SuccessPage / FailPage 一旦成环（后台配错即可发生），
        /// 原实现的 while(true) 会把服务端主循环线程锁死（全场卡死，只能重启容器）。</summary>
        private const int MaxPageHops = 16;

        public void NPCCall(PlayerObject ob, NPCPage page)
        {
            for (int hops = 0; hops < MaxPageHops; hops++)
            {
                if (page == null) return;

                NPCPage failPage;
                if (!CheckPage(ob, page, out failPage))
                {
                    page = failPage;
                    continue;
                }

                DoActions(ob, page);

                if (page.SuccessPage != null)
                {
                    page = page.SuccessPage;
                    continue;
                }

                if (string.IsNullOrEmpty(page.Say))
                {
                    ob.NPC = null;
                    ob.NPCPage = null;
                    ob.Enqueue(new S.NPCClose());
                    return;
                }

                ob.NPC = this;
                ob.NPCPage = page;

                ob.Enqueue(new S.NPCResponse { ObjectID = ObjectID, Index = page.Index });

                // C289 师徒系统：打开拜师页时把当前师徒状态推给客户端
                if (page.DialogType == NPCDialogType.MasterApprentice)
                    ob.SendMasterInfo();

                if (GuideBook.IsGuidePage(page))
                    GuideBook.Open(ob);

                return;
            }

            // C290：跳转次数用尽 = SuccessPage / FailPage 成环。这里必须把会话关掉，
            // 否则客户端停在一个打不开的页面上，且服务端没有任何痕迹。
            SEnvir.Log($"[NPC] 页面跳转超过 {MaxPageHops} 次，疑似 SuccessPage/FailPage 成环，已强制关闭：NPC={Name}({NPCInfo?.Index}) 玩家={ob?.Name} 末页={page?.Description}({page?.Index})");

            if (ob != null)
            {
                ob.NPC = null;
                ob.NPCPage = null;
                ob.Enqueue(new S.NPCClose());
                ob.Connection?.ReceiveChat("【NPC】对话页出现死循环配置，已自动关闭，请联系GM。", MessageType.System);
            }
        }

        private void DoActions(PlayerObject ob, NPCPage page)
        {
            // C272：进入 BOSS 天堂统一扣 10 万金币，先判定再执行动作，避免先传后扣或先扣银票。
            bool bossHeavenEntry = false;
            if (page.Actions != null)
            {
                foreach (NPCAction checkAction in page.Actions)
                {
                    if (checkAction == null || checkAction.ActionType != NPCActionType.Teleport) continue;
                    if (checkAction.MapParameter1 == null) continue;
                    if ((checkAction.MapParameter1.Description ?? "").Contains("BOSS天堂"))
                    {
                        bossHeavenEntry = true;
                        break;
                    }
                }
            }

            if (bossHeavenEntry)
            {
                const int bossHeavenGold = 100000;
                if (ob.Gold < bossHeavenGold)
                {
                    ob.Connection?.ReceiveChat("进入BOSS天堂需要10万金币，金币不足。", MessageType.System);
                    return;
                }

                ob.Gold -= bossHeavenGold;
                ob.GoldChanged();
            }

            foreach (NPCAction action in page.Actions)
            {
                if (action == null) continue;

                // C291（N-03）：单个动作出错不能把整段 NPC 交互打断（SConnection 的 NPC 入口没有 try/catch，
                // 异常会一路冒到主循环）。这里逐条隔离，出错只记日志并跳过这一条。
                try
                {
                switch (action.ActionType)
                {
                    case NPCActionType.Teleport:
                        if (action.MapParameter1 == null) return;

                        Map map = SEnvir.GetMap(action.MapParameter1);

                        if (map == null)
                        {
                            SEnvir.Log($"[NPC] 传送动作找不到地图，已跳过：NPC={Name} 玩家={ob?.Name} Map={action.MapParameter1.Index}");
                            ob.Connection?.ReceiveChat("【NPC】目标地图不存在，传送已取消。", MessageType.System);
                            break;
                        }

                        if (action.IntParameter1 == 0 && action.IntParameter2 == 0)
                            ob.Teleport(map, map.GetRandomLocation());
                        else
                            ob.Teleport(map, new Point(action.IntParameter1, action.IntParameter2));
                        break;
                    case NPCActionType.TakeGold:
                        // C291（N-03）：原来直接减，余额不够会扣成负数
                        if (action.IntParameter1 <= 0) break;
                        if (ob.Gold < action.IntParameter1)
                        {
                            ob.Connection?.ReceiveChat("金币不足，无法完成该项操作。", MessageType.System);
                            break;
                        }
                        ob.Gold -= action.IntParameter1;
                        ob.GoldChanged();
                        break;
                    case NPCActionType.TakeGamegold:
                        {
                            int cost = action.IntParameter1;
                            if (ob.Character.Account.GameGold < cost)
                            {
                                ob.Connection.ReceiveChat("元宝不足，无法购买。", MessageType.System);
                                break;
                            }
                            ob.Character.Account.GameGold -= cost;
                            ob.Enqueue(new S.GameGoldChanged { GameGold = ob.Character.Account.GameGold, ObserverPacket = false });
                        }
                        break;

                    case NPCActionType.RentPet:
                        ob.RentPet(action.IntParameter1);
                        break;
                    case NPCActionType.AutoUpgradeMaterials:
                        ob.AutoUpgradeMaterials();
                        break;
                    case NPCActionType.SuperAwaken:
                        {
                            UserItem awakenWeapon = ob.Equipment[(int)EquipmentSlot.Weapon];                            if (awakenWeapon == null || awakenWeapon.Info == null || awakenWeapon.Info.ItemType != ItemType.Weapon)
                            {
                                ob.Connection.ReceiveChat("请先把要开光的武器装备在手上。", MessageType.System);
                                break;
                            }
                            if (awakenWeapon.SuperAwakened)
                            {
                                ob.Connection.ReceiveChat("这把武器已经超级开光过了。", MessageType.System);
                                break;
                            }

                            int cost = action.IntParameter1 > 0 ? action.IntParameter1 : 10000;
                            if (ob.Character.Account.GameGold < cost)
                            {
                                ob.Connection.ReceiveChat($"超级开光需要 {cost} 元宝，元宝不足。", MessageType.System);
                                break;
                            }

                            ob.Character.Account.GameGold -= cost;
                            ob.Enqueue(new S.GameGoldChanged { GameGold = ob.Character.Account.GameGold, ObserverPacket = false });

                            // 清掉所有精炼来源属性，精炼等级/经验归零；基础属性与器魄等其它来源保留。
                            for (int i = awakenWeapon.AddedStats.Count - 1; i >= 0; i--)
                            {
                                UserItemStat stat = awakenWeapon.AddedStats[i];
                                if (stat.StatSource != StatSource.Refine) continue;
                                stat.Delete();
                            }

                            awakenWeapon.Level = 1;
                            awakenWeapon.Experience = 0;
                            awakenWeapon.SuperAwakened = true;
                            awakenWeapon.Flags |= UserItemFlags.Refinable;
                            awakenWeapon.StatsChanged();
                            ob.RefreshStats();

                            ob.Enqueue(new S.ItemStatsRefreshed
                            {
                                GridType = GridType.Equipment,
                                Slot = (int)EquipmentSlot.Weapon,
                                NewStats = new Stats(awakenWeapon.Stats)
                            });
                            ob.Enqueue(new S.ItemExperience
                            {
                                Target = new CellLinkInfo { GridType = GridType.Equipment, Slot = (int)EquipmentSlot.Weapon },
                                Experience = awakenWeapon.Experience,
                                Level = awakenWeapon.Level,
                                Flags = awakenWeapon.Flags,
                                SuperAwakened = awakenWeapon.SuperAwakened
                            });

                            ob.Connection.ReceiveChat($"【超级开光】{awakenWeapon.Info.ItemName} 开光成功，消耗 {cost} 元宝；精炼属性已清零，精炼上限提升为 80 级。", MessageType.System);
                        }
                        break;
                    case NPCActionType.ChangeElement:
                        UserItem weapon = ob.Equipment[(int) EquipmentSlot.Weapon];

                        // C291（N-03）：没装武器时取 weapon.Stats 会空引用，这里先拦
                        if (weapon == null || weapon.Info == null || weapon.Info.ItemType != ItemType.Weapon)
                        {
                            ob.Connection?.ReceiveChat("请先把要改属性的武器装备在手上。", MessageType.System);
                            break;
                        }

                        S.ItemStatsChanged result = new S.ItemStatsChanged { GridType = GridType.Equipment, Slot = (int)EquipmentSlot.Weapon, NewStats = new Stats() };
                        result.NewStats[Stat.WeaponElement] = action.IntParameter1 - weapon.Stats[Stat.WeaponElement];

                        weapon.AddStat(Stat.WeaponElement, action.IntParameter1 - weapon.Stats[Stat.WeaponElement], StatSource.Refine);
                        weapon.StatsChanged();
                        ob.RefreshStats();

                        ob.Enqueue(result);
                        break;
                    case NPCActionType.ChangeHorse:
                        ob.Character.Account.Horse = (HorseType) action.IntParameter1;

                        ob.RemoveMount();

                        ob.RefreshStats();

                        if (ob.Character.Account.Horse != HorseType.None) ob.Mount();
                        break;
                    case NPCActionType.GiveGold:

                        // C291（N-03）：负数给币会把金币扣成负值，统一按 0 兜底
                        long gold = Math.Max(0, ob.Gold + action.IntParameter1);
                        
                        ob.Gold = (long) gold;
                        ob.GoldChanged();

                        break;
                    case NPCActionType.Marriage:
                        ob.MarriageRequest();
                        break;
                    case NPCActionType.Divorce:
                        ob.MarriageLeave();
                        break;
                    case NPCActionType.RemoveWeddingRing:
                        ob.MarriageRemoveRing();
                        break;
                    case NPCActionType.GiveItem:
                        if (action.ItemParameter1 == null) continue;

                        ItemCheck check = new ItemCheck(action.ItemParameter1, action.IntParameter1, UserItemFlags.None, TimeSpan.Zero);

                        if (!ob.CanGainItems(false, check)) continue;

                        while (check.Count > 0)
                            ob.GainItem(SEnvir.CreateFreshItem(check));

                        break;
                    case NPCActionType.TakeItem:
                        if (action.ItemParameter1 == null) continue;

                        ob.TakeItem(action.ItemParameter1, action.IntParameter1);
                        break;
                    case NPCActionType.ResetWeapon:
                        ob.NPCResetWeapon();
                        break;
                    case NPCActionType.GiveItemExperience:
                        if (action.ItemParameter1 == null) continue;

                        check = new ItemCheck(action.ItemParameter1, action.IntParameter1, UserItemFlags.None, TimeSpan.Zero);

                        if (!ob.CanGainItems(false, check)) continue;
                        
                        while (check.Count > 0)
                        {
                            UserItem item = SEnvir.CreateFreshItem(check);

                            item.Experience = action.IntParameter2;

                            if (item.Experience >= Globals.AccessoryExperienceList[item.Level])
                            {
                                item.Experience -= Globals.AccessoryExperienceList[item.Level];
                                item.Level++;

                                item.Flags |= UserItemFlags.Refinable;
                            }

                            ob.GainItem(item);
                        }

                        break;
                    case NPCActionType.SpecialRefine:
                        ob.NPCSpecialRefine(action.StatParameter1, action.IntParameter1);
                        break;
                    case NPCActionType.Rebirth:
                        if (ob.Character.Rebirth >= Config.最高转生次数)
                        {
                            ob.Connection.ReceiveChat("你的转生次数已达上限，再重生恐怕就醒不过来了.", MessageType.System);
                            continue;
                        }

                        if (ob.Level < Config.转生基础等级 + ob.Character.Rebirth)
                        {
                            ob.Connection.ReceiveChat($"下次转生需要 {Config.转生基础等级 + ob.Character.Rebirth} 级，你目前实力还不够.", MessageType.System);
                            continue;
                        }

                        ob.NPCRebirth();
                        break;
                    case NPCActionType.GiveGamegold:
                        // C291（N-03）：负数兜底为 0，避免元宝被扣成负数
                        ob.Character.Account.GameGold = Math.Max(0, ob.Character.Account.GameGold + action.IntParameter1);
                        ob.Enqueue(new S.GameGoldChanged { GameGold = ob.Character.Account.GameGold });
                        break;
                    case NPCActionType.GiveHuntgold:
                        // C291（N-03）：同样的负数兜底
                        ob.Character.Account.HuntGold = Math.Max(0, ob.Character.Account.HuntGold + action.IntParameter1);
                        ob.Enqueue(new S.HuntGoldChanged { HuntGold = ob.Character.Account.HuntGold });
                        break;
                    case NPCActionType.ZuolianYunling:
                        if (action.StatParameter1 == Stat.None) continue;

                        if (ob.Character.ZuolianStats == null) ob.Character.ZuolianStats = new Stats();

                        ob.Character.ZuolianStats[action.StatParameter1] += action.IntParameter1;

                        ob.RefreshStats();
                        break;
                    case NPCActionType.SheildRefine:
                        ob.NPCShieldRefine(action.StatParameter1, action.IntParameter1);
                        break;
                    case NPCActionType.SoulRefine:
                        ob.NPCSoulRefine(action.StatParameter1, action.IntParameter1);
                        break;
                    case NPCActionType.SoulSet:
                        ob.NPCSoulSet();
                        break;
                    case NPCActionType.SoulSocket:
                        ob.NPCSoulSocket(action.IntParameter1);
                        break;
                    case NPCActionType.SoulRemove:
                        ob.NPCSoulRemove(action.IntParameter1);
                        break;
                    case NPCActionType.SoulStatus:
                        ob.NPCSoulStatus();
                        break;
                    case NPCActionType.GiveShengwang:
                        // 3.0 P5-0D 声望：按 IntParameter1 增减角色声望
                        ob.Character.ShengWang += action.IntParameter1;

                        ob.Connection.ReceiveChat($"声望 {(action.IntParameter1 >= 0 ? "+" : "")}{action.IntParameter1}，当前声望 {ob.Character.ShengWang}.", MessageType.System);

                        ob.RefreshStats();
                        break;
                }
                }
                catch (Exception ex)
                {
                    SEnvir.Log($"[NPC] 动作执行异常已隔离：NPC={Name} 玩家={ob?.Name} 页面={page.Description}({page.Index}) 动作={action.ActionType} 错误={ex.Message}");
                }
            }
        }
        private bool CheckPage(PlayerObject ob, NPCPage page, out NPCPage failPage)
        {
            failPage = null;
            foreach (NPCCheck check in page.Checks)
            {
                failPage = check.FailPage;
                UserItem weap;
                switch (check.CheckType)
                {
                    case NPCCheckType.Level:
                        if (!Compare(check.Operator, ob.Level, check.IntParameter1)) return false;
                        break;
                    case NPCCheckType.Class:
                        if (!Compare(check.Operator, (int)ob.Class, check.IntParameter1)) return false;
                        break;
                    case NPCCheckType.Gold:
                        if (!Compare(check.Operator, ob.Gold, check.IntParameter1)) return false;
                        break;
                    case NPCCheckType.GameGold:
                        if (!Compare(check.Operator, ob.Character.Account.GameGold, check.IntParameter1)) return false;
                        break;

                    case NPCCheckType.HasWeapon:
                        if (ob.Equipment[(int)EquipmentSlot.Weapon] != null != (check.Operator == Operator.Equal)) return false;
                        break;

                    case NPCCheckType.WeaponLevel:
                    {
                        var weapon = ob.Equipment[(int)EquipmentSlot.Weapon];
                        if (weapon == null) return false;
                        if (!Compare(check.Operator, weapon.Level, check.IntParameter1)) return false;
                        break;
                    }
                    case NPCCheckType.WeaponLevelFull:
                    {
                        var weapon = ob.Equipment[(int)EquipmentSlot.Weapon];
                        if (weapon == null || weapon.Info == null) return false;
                        bool full = SEnvir.GetWeaponLimitLevel(weapon) <= weapon.Level;
                        // 旧数据里 IntParameter1 常写成 4/5（本意是转生等级），这里统一归一化为 1=已满级、0=未满级。
                        int expected = check.IntParameter1 > 0 ? 1 : 0;
                        if (!Compare(check.Operator, full ? 1 : 0, expected)) return false;
                        break;
                    }
                    case NPCCheckType.WeaponCanRefine:
                        // C291（N-02）：原来直接取 Equipment[Weapon].Flags，没武器就 NullReference。
                        // 判空失败按“检查不通过”处理，交给 FailPage，不要抛异常。
                        if (ob.Equipment[(int)EquipmentSlot.Weapon] == null) return false;
                        if ((ob.Equipment[(int)EquipmentSlot.Weapon].Flags & UserItemFlags.Refinable) == UserItemFlags.Refinable != (check.Operator == Operator.Equal)) return false;
                        break;
                    case NPCCheckType.WeaponAddedStats:
                        if (ob.Equipment[(int)EquipmentSlot.Weapon] == null) return false;
                        if (!Compare(check.Operator, ob.Equipment[(int)EquipmentSlot.Weapon].Stats[check.StatParameter1], check.IntParameter1)) return false;
                        break;
                    case NPCCheckType.WeaponElement:
                        weap = ob.Equipment[(int)EquipmentSlot.Weapon];
                        if (weap == null || weap.Info == null) return false;

                        Stat element;
                        int value = 0;

                        switch ((Element)check.IntParameter1)
                        {
                            case Element.None:
                                value += weap.Stats.GetWeaponElementValue();
                                value += weap.Info.Stats.GetWeaponElementValue();
                                break;
                            case Element.Fire:
                                element = weap.Stats.GetWeaponElement();

                                if (element == Stat.None)
                                    element = weap.Info.Stats.GetWeaponElement();

                                if (element == Stat.FireAttack)
                                {
                                    value += weap.Stats.GetWeaponElementValue();
                                    value += weap.Info.Stats.GetWeaponElementValue();
                                }

                                break;
                            case Element.Ice:
                                element = weap.Stats.GetWeaponElement();

                                if (element == Stat.None)
                                    element = weap.Info.Stats.GetWeaponElement();

                                if (element == Stat.IceAttack)
                                {
                                    value += weap.Stats.GetWeaponElementValue();
                                    value += weap.Info.Stats.GetWeaponElementValue();
                                }

                                break;
                            case Element.Lightning:
                                element = weap.Stats.GetWeaponElement();

                                if (element == Stat.None)
                                    element = weap.Info.Stats.GetWeaponElement();

                                if (element == Stat.LightningAttack)
                                {
                                    value += weap.Stats.GetWeaponElementValue();
                                    value += weap.Info.Stats.GetWeaponElementValue();
                                }

                                break;
                            case Element.Wind:
                                element = weap.Stats.GetWeaponElement();

                                if (element == Stat.None)
                                    element = weap.Info.Stats.GetWeaponElement();

                                if (element == Stat.WindAttack)
                                {
                                    value += weap.Stats.GetWeaponElementValue();
                                    value += weap.Info.Stats.GetWeaponElementValue();
                                }

                                break;
                            case Element.Holy:
                                element = weap.Stats.GetWeaponElement();

                                if (element == Stat.None)
                                    element = weap.Info.Stats.GetWeaponElement();

                                if (element == Stat.HolyAttack)
                                {
                                    value += weap.Stats.GetWeaponElementValue();
                                    value += weap.Info.Stats.GetWeaponElementValue();
                                }

                                break;
                            case Element.Dark:
                                element = weap.Stats.GetWeaponElement();

                                if (element == Stat.None)
                                    element = weap.Info.Stats.GetWeaponElement();

                                if (element == Stat.DarkAttack)
                                {
                                    value += weap.Stats.GetWeaponElementValue();
                                    value += weap.Info.Stats.GetWeaponElementValue();
                                }

                                break;
                            case Element.Phantom:
                                element = weap.Stats.GetWeaponElement();

                                if (element == Stat.None)
                                    element = weap.Info.Stats.GetWeaponElement();

                                if (element == Stat.PhantomAttack)
                                {
                                    value += weap.Stats.GetWeaponElementValue();
                                    value += weap.Info.Stats.GetWeaponElementValue();
                                }
                                break;
                        }


                        if (!Compare(check.Operator, value, check.IntParameter2)) return false;
                        break;
                    case NPCCheckType.PKPoints:
                        if (!Compare(check.Operator, ob.Stats[Stat.PKPoint], check.IntParameter1 == 0 ? Config.RedPoint : check.IntParameter1) && ob.Stats[Stat.Redemption] == 0)
                            return false;
                        break;
                    case NPCCheckType.Horse:
                        if (!Compare(check.Operator, (int)ob.Character.Account.Horse, check.IntParameter1)) return false;
                        break;
                    case NPCCheckType.Marriage:
                        if (check.Operator == Operator.Equal)
                        {
                            if (ob.Character.Partner == null) return false;
                        }
                        else
                        {
                            if (ob.Character.Partner != null) return false;
                        }
                        break;
                    case NPCCheckType.WeddingRing:
                        if (check.Operator == Operator.Equal)
                        {
                            if (ob.Equipment[(int) EquipmentSlot.RingL] == null || (ob.Equipment[(int) EquipmentSlot.RingL].Flags & UserItemFlags.Marriage) != UserItemFlags.Marriage) return false;
                        }
                        else
                        {
                            if (ob.Equipment[(int)EquipmentSlot.RingL] != null && (ob.Equipment[(int)EquipmentSlot.RingL].Flags & UserItemFlags.Marriage) == UserItemFlags.Marriage) return false;
                        }
                        break;
                    case NPCCheckType.HasItem:
                        if (check.ItemParameter1 == null) continue;
                        if (!Compare(check.Operator, ob.GetItemCount(check.ItemParameter1), check.IntParameter1)) return false;
                        break;
                    case NPCCheckType.CanGainItem:
                        if (check.ItemParameter1 == null) continue;

                        ItemCheck itemCheck = new ItemCheck(check.ItemParameter1, check.IntParameter1, UserItemFlags.None, TimeSpan.Zero);

                        if (!ob.CanGainItems(false, itemCheck)) return false;
                        break;
                    case NPCCheckType.CanResetWeapon:
                        // C291（N-02）：没装备武器时判空，不能直接取 ResetCoolDown
                        if (ob.Equipment[(int)EquipmentSlot.Weapon] == null) return false;
                        if (check.Operator == Operator.Equal)
                        {
                            if (SEnvir.Now < ob.Equipment[(int)EquipmentSlot.Weapon].ResetCoolDown) return false;
                        }
                        else
                        {
                            if (SEnvir.Now >= ob.Equipment[(int)EquipmentSlot.Weapon].ResetCoolDown) return false;
                        }
                        break;
                    case NPCCheckType.Random:
                        if (!Compare(check.Operator, SEnvir.Random.Next(check.IntParameter1), check.IntParameter2)) return false;
                        break;
                    case NPCCheckType.Gender:
                        if (!Compare(check.Operator, (int)ob.Gender, check.IntParameter1)) return false;
                        break;
                    case NPCCheckType.Rebirth:
                        if (!Compare(check.Operator, ob.Character.Rebirth, check.IntParameter1)) return false;
                        break;
                    case NPCCheckType.HasZuolian:
                        {
                            // 3.0 P5-4c：按精修原始语义
                            // 带 StatParameter1（Yunling=蕴灵等级 / LingQi=灵气值）时比较座莲属性；未带（BaseHealth 占位）时退化为“是否有座莲”
                            if (check.ItemParameter1 != null)
                            {
                                if (!Compare(check.Operator, ob.GetItemCount(check.ItemParameter1), check.IntParameter1)) return false;
                                break;
                            }

                            Stat zStat = check.StatParameter1;

                            if (zStat != Stat.BaseHealth)
                            {
                                int zValue = ob.Character.ZuolianStats == null ? 0 : ob.Character.ZuolianStats[zStat];

                                if (!Compare(check.Operator, zValue, check.IntParameter1)) return false;
                                break;
                            }

                            if ((ZuolianCount(ob) > 0) != (check.Operator == Operator.Equal)) return false;
                            break;
                        }
                    case NPCCheckType.ZuolianAddedStats:
                        {
                            int zValue = ob.Character.ZuolianStats == null ? 0 : ob.Character.ZuolianStats[check.StatParameter1];
                            if (!Compare(check.Operator, zValue, check.IntParameter1)) return false;
                            break;
                        }
                    case NPCCheckType.HasZuolianItem:
                        {
                            // 3.0 P5-4b：背包里是否带“座莲”类物品（i1 默认 1，表示至少 1 株）
                            if (!Compare(check.Operator, ZuolianCount(ob), check.IntParameter1 == 0 ? 1 : check.IntParameter1)) return false;
                            break;
                        }
                    case NPCCheckType.HasShield:
                        // 3.0 P5-0C：是否装备盾牌（Equal=有盾，NotEqual=无盾）
                        if ((ob.Equipment[(int)EquipmentSlot.Shield] != null) != (check.Operator == Operator.Equal)) return false;
                        break;
                    case NPCCheckType.ShieldAddedStats:
                        {
                            UserItem shield = ob.Equipment[(int)EquipmentSlot.Shield];
                            if (shield == null) return false;
                            if (!Compare(check.Operator, shield.Stats[check.StatParameter1], check.IntParameter1)) return false;
                            break;
                        }
                    case NPCCheckType.ShengWang:
                        // 3.0 P5-0D：角色声望比对
                        if (!Compare(check.Operator, ob.Character.ShengWang, check.IntParameter1)) return false;
                        break;
                }
            }
            return true;
        }


        private static long ZuolianCount(PlayerObject ob)
        {
            long count = 0;

            if (ob == null || ob.Inventory == null) return 0;

            foreach (UserItem item in ob.Inventory)
            {
                if (item == null || item.Info == null) continue;
                if (item.Info.ItemType != ItemType.Zuolian) continue;

                count += item.Count;
            }

            return count;
        }

        private bool Compare(Operator op, long pValue, long cValue)
        {
            switch (op)
            {
                case Operator.Equal:
                    return pValue == cValue;
                case Operator.NotEqual:
                    return pValue != cValue;
                case Operator.LessThan:
                    return pValue < cValue;
                case Operator.LessThanOrEqual:
                    return pValue <= cValue;
                case Operator.GreaterThan:
                    return pValue > cValue;
                case Operator.GreaterThanOrEqual:
                    return pValue >= cValue;
                default: return false;
            }
        }

        public override Packet GetInfoPacket(PlayerObject ob)
        {
            return new S.ObjectNPC
            {
                ObjectID = ObjectID,

                NPCIndex = NPCInfo.Index,

                CurrentLocation =  CurrentLocation,

                Direction = Direction,
            };
        }

        public override bool CanBeSeenBy(PlayerObject ob)
        {
            return Visible && base.CanBeSeenBy(ob);
        }

        public override bool CanDataBeSeenBy(PlayerObject ob)
        {
            return false;
        }

        public override Packet GetDataPacket(PlayerObject ob)
        {
            return null;
        }
    }
}



