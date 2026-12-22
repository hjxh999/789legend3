using Client.Scenes.Views;
using System;
using System.Collections.Generic;
using System.Drawing;

namespace Client.Models
{
    /// <summary>
    /// 客户端 8 向 A*（2026-12-02 重写，3.0.0.61）。
    ///
    /// 相比旧版的四处硬伤：
    /// 1) 可走性只认地形（<see cref="MapControl.EmptyCellForPath"/>），不再把怪物/玩家当墙。
    ///    旧版 <see cref="Cell.Blocking"/> 把怪物也算障碍，而内挂寻路的目标点常常就是"怪物密集区中心"
    ///    或怪物脚下，目标格永远不可走 → FindPath 恒返回 null → 角色原地重算、来回徘徊。
    /// 2) 目标不可达时不再返回 null，而是退到"离目标最近的已展开点"，把角色尽量带过去。
    /// 3) 每次搜索用 SearchId 复位节点状态，杜绝上一次搜索残留的 G/H/Parent 串味。
    /// 4) 展开数设上限（MaxExpanded），扩展邻居不再逐个 new List，避免大图/不可达目标把客户端卡死。
    /// </summary>
    public class PathFinder
    {
        private Node[,] Grid;
        public MapControl Map;

        private int _searchId;

        /// <summary>攻击位集合，复用避免每次搜索分配。</summary>
        private readonly HashSet<Point> _goalSet = new HashSet<Point>();

        /// <summary>单次搜索最多展开的节点数。超过就按"最接近目标的点"收尾，避免搜穿整张图。</summary>
        private const int MaxExpanded = 30000;

        public int MaxSize
        {
            get { return Map.Width * Map.Height; }
        }

        public PathFinder(MapControl map)
        {
            Map = map;
            CreateGrid();
        }

        private void CreateGrid()
        {
            Grid = new Node[Map.Width, Map.Height];
            for (int x = 0; x < Map.Width; ++x)
            {
                for (int y = 0; y < Map.Height; ++y)
                    Grid[x, y] = new Node(Map, x, y);
            }
        }

        /// <summary>
        /// 一次 A* 搜到"任意一个攻击位"的最近路径（3.0.0.106-C03 新增）。
        /// goals 是目标周围的可站立格；reachedGoal=true 表示真的能走到其中一个攻击位。
        /// 返回 false 时列表为"最接近攻击位的点"（best-effort），调用方应据此判定"够不到"，
        /// 而不是照走——照走就是贴墙根来回蹭。
        /// 启发距离用目标中心格，最多高估 1 格，不影响可达性判定。
        /// </summary>
        public List<Node> FindPathToAnyOf(Point start, IList<Point> goals, Point center, out bool reachedGoal)
        {
            reachedGoal = false;
            if (goals == null || goals.Count == 0) return null;

            Node startNode = GetNode(start);

            var goalSet = _goalSet;
            goalSet.Clear();
            for (int i = 0; i < goals.Count; i++)
            {
                if (goals[i] == start)
                {
                    reachedGoal = true;
                    return new List<Node> { startNode };
                }
                goalSet.Add(goals[i]);
            }

            Node centerNode = GetNode(center);
            int searchId = ++_searchId;

            PrepareNode(startNode, searchId);
            startNode.GCost = 0;
            startNode.HCost = GetDistance(startNode, centerNode);

            Heap<Node> open = new Heap<Node>(Math.Min(MaxSize, 4096));
            HashSet<Node> closed = new HashSet<Node>();
            open.Add(startNode);

            Node best = startNode;
            int bestH = startNode.HCost;
            int expanded = 0;

            while (open.Count > 0)
            {
                Node current = open.RemoveFirst();
                if (!closed.Add(current)) continue;      // 堆里可能有重复项，已展开的跳过

                if (goalSet.Contains(current.Location))
                {
                    reachedGoal = true;
                    return RetracePath(startNode, current);
                }

                if (current.HCost < bestH)
                {
                    bestH = current.HCost;
                    best = current;
                }

                if (++expanded > MaxExpanded) break;

                for (int dx = -1; dx <= 1; dx++)
                {
                    for (int dy = -1; dy <= 1; dy++)
                    {
                        if (dx == 0 && dy == 0) continue;

                        int nx = current.Location.X + dx;
                        int ny = current.Location.Y + dy;
                        if (nx < 0 || ny < 0 || nx >= Grid.GetLength(0) || ny >= Grid.GetLength(1)) continue;

                        Node neighbour = Grid[nx, ny];
                        if (closed.Contains(neighbour)) continue;

                        if (!IsWalkable(neighbour)) continue;

                        if (dx != 0 && dy != 0)
                        {
                            if (!IsWalkable(Grid[current.Location.X + dx, current.Location.Y]) &&
                                !IsWalkable(Grid[current.Location.X, current.Location.Y + dy]))
                                continue;
                        }

                        PrepareNode(neighbour, searchId);

                        int newCost = current.GCost + GetDistance(current, neighbour);
                        if (newCost >= neighbour.GCost) continue;

                        neighbour.GCost = newCost;
                        neighbour.HCost = GetDistance(neighbour, centerNode);
                        neighbour.Parent = current;

                        if (!open.Contains(neighbour))
                            open.Add(neighbour);
                        else
                            open.UpdateItem(neighbour);
                    }
                }
            }

            if (best != startNode)
                return RetracePath(startNode, best);

            return null;
        }

        /// <summary>目标不可达时返回"能走到的最接近目标的点"，仍不可达才返回 null。</summary>
        public List<Node> FindPath(Point start, Point target)
        {
            return FindPath(start, target, null);
        }

        /// <summary>
        /// 带额外阻挡的 A*。extraBlocked 用来把怪/人当临时障碍（鼠标点地绕行用），
        /// 目标格本身不参与阻挡，避免点到的格子正好有人站着就整条路都找不到。
        /// </summary>
        public List<Node> FindPath(Point start, Point target, Func<Point, bool> extraBlocked)
        {
            Node startNode = GetNode(start);
            Node targetNode = GetNode(target);

            int searchId = ++_searchId;

            // 起点强制参与本次搜索
            PrepareNode(startNode, searchId);
            startNode.GCost = 0;
            startNode.HCost = GetDistance(startNode, targetNode);

            if (startNode == targetNode)
                return new List<Node> { startNode };

            Heap<Node> open = new Heap<Node>(Math.Min(MaxSize, 4096));
            HashSet<Node> closed = new HashSet<Node>();
            open.Add(startNode);

            Node best = startNode;          // 已展开节点里离目标最近的那个（兜底用）
            int bestH = startNode.HCost;
            int expanded = 0;

            while (open.Count > 0)
            {
                Node current = open.RemoveFirst();
                if (!closed.Add(current)) continue;      // 堆里可能有重复项，已展开的跳过

                if (current == targetNode)
                    return RetracePath(startNode, targetNode);

                if (current.HCost < bestH)
                {
                    bestH = current.HCost;
                    best = current;
                }

                if (++expanded > MaxExpanded) break;      // 目标太远/被围死：按最接近点收尾

                for (int dx = -1; dx <= 1; dx++)
                {
                    for (int dy = -1; dy <= 1; dy++)
                    {
                        if (dx == 0 && dy == 0) continue;

                        int nx = current.Location.X + dx;
                        int ny = current.Location.Y + dy;
                        if (nx < 0 || ny < 0 || nx >= Grid.GetLength(0) || ny >= Grid.GetLength(1)) continue;

                        Node neighbour = Grid[nx, ny];
                        if (closed.Contains(neighbour)) continue;

                        // 目标格允许"地形可走即可"，怪站上面也算可达（走过去会由战斗逻辑接管）
                        if (!IsWalkable(neighbour)) continue;

                        // 点地绕行：怪/人当临时障碍，但终点格不挡，避免点到人脚下直接无路
                        if (extraBlocked != null && neighbour != targetNode && extraBlocked(neighbour.Location)) continue;

                        // 斜向不许贴墙缝（两侧正交格至少有一边通），和肉眼看到的走法一致
                        if (dx != 0 && dy != 0)
                        {
                            Point sideX = new Point(current.Location.X + dx, current.Location.Y);
                            Point sideY = new Point(current.Location.X, current.Location.Y + dy);

                            // 斜向只拦地形墙缝；怪物/玩家只占自己那一格，不能连斜向绕行也一起封死。
                            // 否则正面站一只怪时，左右两个前斜格都会被“侧面被怪占”判掉，角色只能原地停住。
                            if (!IsWalkable(Grid[sideX.X, sideX.Y]) &&
                                !IsWalkable(Grid[sideY.X, sideY.Y]))
                                continue;
                        }

                        PrepareNode(neighbour, searchId);

                        int newCost = current.GCost + GetDistance(current, neighbour);
                        if (newCost >= neighbour.GCost) continue;

                        neighbour.GCost = newCost;
                        neighbour.HCost = GetDistance(neighbour, targetNode);
                        neighbour.Parent = current;

                        if (!open.Contains(neighbour))
                            open.Add(neighbour);
                        else
                            open.UpdateItem(neighbour);
                    }
                }
            }

            // 目标不可达 / 搜到上限：走"最接近目标的点"，绝不原地干等
            if (best != startNode)
                return RetracePath(startNode, best);

            return null;
        }

        /// <summary>本次搜索第一次碰到这个节点时，把上一次搜索留下的状态清干净。</summary>
        private static void PrepareNode(Node node, int searchId)
        {
            if (node.SearchId == searchId) return;

            node.SearchId = searchId;
            node.GCost = int.MaxValue;
            node.HCost = 0;
            node.Parent = null;
        }

        private bool IsWalkable(Node node)
        {
            return Map.EmptyCellForPath(node.Location);
        }

        public List<Node> RetracePath(Node startNode, Node endNode)
        {
            List<Node> nodeList = new List<Node>();

            Node node = endNode;
            int guard = 0;
            while (node != null && node != startNode && guard++ < MaxSize)
            {
                nodeList.Add(node);
                node = node.Parent;
            }

            nodeList.Add(startNode);
            nodeList.Reverse();
            return nodeList;
        }

        private int GetDistance(Node nodeA, Node nodeB)
        {
            int num1 = Math.Abs(nodeA.Location.X - nodeB.Location.X);
            int num2 = Math.Abs(nodeA.Location.Y - nodeB.Location.Y);
            if (num1 > num2)
                return 14 * num2 + 10 * (num1 - num2);
            return 14 * num1 + 10 * (num2 - num1);
        }

        private Node GetNode(Point location)
        {
            var x = location.X >= Map.Width ? Map.Width - 1 : location.X;
            var y = location.Y >= Map.Height ? Map.Height - 1 : location.Y;

            if (x < 0) x = 0;
            if (y < 0) y = 0;

            return Grid[x, y];
        }
    }
}
