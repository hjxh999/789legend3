using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using Library;
using Library.Network;
using Server.DBModels;
using Server.Envir;
using S = Library.Network.ServerPackets;


namespace Zircon.Server.Models
{
    public sealed class SpellObject : MapObject
    {
        public override ObjectType Race {get{return ObjectType.Spell;}}

        public override bool Blocking { get { return false; } }

        public Point DisplayLocation;
        public SpellEffect Effect;
        public int TickCount;
        public TimeSpan TickFrequency;
        public DateTime TickTime;
        public MapObject Owner;
        public MapObject FollowTarget;
        public UserMagic Magic;
        public int Power;

        public List<MapObject> Targets = new List<MapObject>();

        public override bool CanBeSeenBy(PlayerObject ob)
        {
            return Visible && base.CanBeSeenBy(ob);
        }

        public override void Process()
        {
            base.Process();

            if (Owner != null && (Owner.Node == null || Owner.Dead))
            {
                Despawn();
                return;
            }

            // 七十二变化身跟随目标：目标每换一格，把幻影同步过去并让附近玩家重定位，
            // 避免怪走开以后幻影还留在原地（在 TickTime 判空之前处理，否则等待期不会同步）
            if (FollowTarget != null && FollowTarget.Node != null && FollowTarget.CurrentCell != null
                && FollowTarget.CurrentMap == CurrentMap && FollowTarget.CurrentLocation != CurrentLocation)
            {
                PreventSpellCheck = true;
                CurrentCell = FollowTarget.CurrentCell;
                PreventSpellCheck = false;

                RemoveAllObjects();
                AddAllObjects();

                DisplayLocation = CurrentLocation;

                Broadcast(new S.ObjectSpell
                {
                    ObjectID = ObjectID,
                    Location = DisplayLocation,
                    Effect = Effect,
                    Direction = Direction,
                    Power = Power,
                });
            }

            if (SEnvir.Now < TickTime) return;

            // 七十二变：真正结算之前先通知客户端把分身切成攻击动作（大圣挥棒），
            // 450ms 后再结算伤害并消失，让"砸下去"和伤害数字在同一瞬间出现
            if (Effect == SpellEffect.QierBian && TickCount > 0)
            {
                TickCount = 0;

                if (Visible)
                    Broadcast(new S.ObjectSpellChanged { ObjectID = ObjectID, Power = 1 });

                TickTime = SEnvir.Now.AddMilliseconds(750);
                return;
            }

            if (TickCount-- <= 0)
            {
                switch (Effect)
                {
                    case SpellEffect.MonsterDeathCloud:
                        MonsterObject monster = Owner as MonsterObject;
                        if (monster == null) break;

                        for (int i = CurrentCell.Objects.Count - 1; i >= 0; i--)
                        {
                            if (i >= CurrentCell.Objects.Count) continue;

                            MapObject ob = CurrentCell.Objects[i];

                            if (!monster.CanAttackTarget(ob)) continue;


                            monster.Attack(ob, 4000, Element.None);
                            monster.Attack(ob, 4000, Element.None);
                        }


                        break;
                    case SpellEffect.QierBian:
                        if (this.Owner is MonsterObject owner3)
                        {
                            for (int index = this.CurrentCell.Objects.Count - 1; index >= 0; --index)
                            {
                                if (index < this.CurrentCell.Objects.Count)
                                {
                                    MapObject ob = this.CurrentCell.Objects[index];
                                    if (owner3.CanAttackTarget(ob))
                                    {
                                        owner3.Attack(ob, 8000, Element.None);
                                        owner3.Attack(ob, 8000, Element.None);
                                    }
                                }
                            }
                        }
                        break;
                    case SpellEffect.SwordOfVengeance:
                        {
                            // 业火(442)：3x3 范围内对敌人结算两次伤害（精修 P6）
                            PlayerObject ownerPlayer = Owner as PlayerObject;

                            if (ownerPlayer == null) break;

                            List<Cell> cells = CurrentMap.GetCells(CurrentLocation, 0, 1);

                            foreach (Cell item in cells)
                            {
                                if (item.Objects == null) continue;

                                for (int i = item.Objects.Count - 1; i >= 0; i--)
                                {
                                    if (i >= item.Objects.Count) continue;

                                    MapObject target = item.Objects[i];

                                    if (!ownerPlayer.CanAttackTarget(target)) continue;

                                    ownerPlayer.MagicAttack(new List<UserMagic> { Magic }, target, true);
                                    ownerPlayer.MagicAttack(new List<UserMagic> { Magic }, target, true);
                                }
                            }
                            break;
                        }
                }

                Despawn();
                return;
            }

            TickTime = SEnvir.Now + TickFrequency;


            switch (Effect)
            {
                case SpellEffect.SwordOfVengeance:
                    {
                        // 业火(442)：落地后火海常驻，每 1 秒对 3×3 内敌人结算一次，直到 TickCount 用尽
                        PlayerObject vOwner = Owner as PlayerObject;

                        if (vOwner != null)
                        {
                            List<Cell> vCells = CurrentMap.GetCells(CurrentLocation, 0, 1);

                            foreach (Cell item in vCells)
                            {
                                if (item.Objects == null) continue;

                                for (int i = item.Objects.Count - 1; i >= 0; i--)
                                {
                                    if (i >= item.Objects.Count) continue;

                                    MapObject target = item.Objects[i];

                                    if (!vOwner.CanAttackTarget(target)) continue;

                                    vOwner.MagicAttack(new List<UserMagic> { Magic }, target, true);
                                }
                            }
                        }
                        break;
                    }
                case SpellEffect.TrapOctagon:
                    
                    for (int i = Targets.Count - 1; i >= 0; i--)
                    {
                        MapObject ob = Targets[i];

                        if (ob.Node != null && ob.ShockTime != DateTime.MinValue) continue;

                        Targets.Remove(ob);
                    }

                    if (Targets.Count == 0) Despawn();
                    break;
                default:

                    if (CurrentCell == null)
                    {
                        SEnvir.Log("[ERROR] {Effect} CurrentCell 空值.");
                        return;
                    }

                    if (CurrentCell.Objects == null)
                    {
                        SEnvir.Log("[ERROR] {Effect} CurrentCell.Objects 空值.");
                        return;
                    }

                    for (int i = CurrentCell.Objects.Count - 1; i >= 0; i--)
                    {
                        if (i >= CurrentCell.Objects.Count) continue;
                        if (CurrentCell.Objects[i] == this) continue;

                        ProcessSpell(CurrentCell.Objects[i]);

                        if (CurrentCell == null)
                        {
                            SEnvir.Log("[ERROR] {Effect} CurrentCell 空循环.");
                            return;
                        }

                        if (CurrentCell.Objects == null)
                        {
                            SEnvir.Log("[ERROR] {Effect} CurrentCell.Objects 空循环.");
                            return;
                        }


                    }
                    break;
            }
        }

        public void ProcessSpell(MapObject ob)
        {
            switch (Effect)
            {
                case SpellEffect.PoisonousCloud:
                    if (!Owner.CanHelpTarget(ob)) return;

                    BuffInfo buff = ob.Buffs.FirstOrDefault(x=> x.Type == BuffType.PoisonousCloud);
                    TimeSpan remaining = TickTime - SEnvir.Now;

                    if (buff != null)
                        if (buff.RemainingTime > remaining) return;

                    Library.Stats tmp = new Stats();
                    tmp.Values.Add(Stat.Agility, Power);
                    ob.BuffAdd(BuffType.PoisonousCloud, remaining, tmp, false, false, TimeSpan.Zero);
                    break;
                case SpellEffect.FireWall:
                case SpellEffect.Tempest:
                    PlayerObject player = Owner as PlayerObject;
                    if (player == null || !player.CanAttackTarget(ob)) return;

                    int damage = player.MagicAttack(new List<UserMagic> { Magic }, ob, true);

                    if (damage > 0 && ob.Race == ObjectType.Player)
                    {
                        foreach (SpellObject spell in player.SpellList)
                        {
                            if (spell.Effect != Effect) continue;

                            spell.TickCount--;
                        } 
                    }
                    break;
                case SpellEffect.MonsterFireWall:
                    MonsterObject monster = Owner as MonsterObject;
                    if (monster == null || !monster.CanAttackTarget(ob)) return;

                    monster.Attack(ob, monster.GetDC(), Element.Fire);
                    break;
                case SpellEffect.DarkSoulPrison:
                    {
                        // 黑暗囚笼(342)：每 2 秒对所在格敌人结算一次暗属性伤害（精修 P6）
                        PlayerObject prisonOwner = Owner as PlayerObject;

                        if (prisonOwner == null || !prisonOwner.CanAttackTarget(ob)) return;

                        int prisonDamage = prisonOwner.MagicAttack(new List<UserMagic> { Magic }, ob, true);

                        if (prisonDamage > 0 && ob.Race == ObjectType.Player)
                        {
                            foreach (SpellObject spell in prisonOwner.SpellList)
                            {
                                if (spell.Effect != Effect) continue;

                                spell.TickCount--;
                            }
                        }
                        break;
                    }
                case SpellEffect.SwordOfVengeance:
                    // 业火(442)：不再"有目标立即引爆"，改由 Process() 每 1 秒统一结算（见下）
                    break;
            }
        }
        protected override void OnSpawned()
        {
            base.OnSpawned();

            if (Owner != null )
                Owner.SpellList.Add(this);
            
            AddAllObjects();

            Activate();
        }
        public override void OnDespawned()
        {
            base.OnDespawned();

            Owner.SpellList.Remove(this);
        }
        public override void OnSafeDespawn()
        {
            base.OnSafeDespawn();

            Owner.SpellList.Remove(this);
        }

        public override void CleanUp()
        {
            base.CleanUp();
            
            Owner = null;
            Magic = null;

            Targets.Clear();
        }

        public override Packet GetInfoPacket(PlayerObject ob)
        {
            return new S.ObjectSpell
            {
                ObjectID = ObjectID,
                Location = DisplayLocation,
                Effect = Effect,
                Direction = Direction,
                Power = Power,
            };
        }
        public override Packet GetDataPacket(PlayerObject ob)
        {
            return null;
        }

        public override bool CanDataBeSeenBy(PlayerObject ob)
        {
            return false;
        }

        public override void Activate()
        {
            if (Activated) return;

            if (Effect == SpellEffect.SafeZone) return;

            Activated = true;
            SEnvir.ActiveObjects.Add(this);
        }
        public override void DeActivate()
        {
            return;
        }

        public override void ProcessHPMP()
        {
        }
        public override void ProcessNameColour()
        {
        }
        public override void ProcessBuff()
        {
        }
        public override void ProcessPoison()
        {
        }
    }
}
