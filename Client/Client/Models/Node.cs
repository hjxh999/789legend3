using Client.Scenes.Views;
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace Client.Models
{
    public class Node : IHeapItem<Node>, IComparable<Node>
    {
        public MapControl Map;
        public Point Location;
        public Node Parent;
        public int GCost;
        public int HCost;
        private int _heapIndex;

        /// <summary>
        /// 最后一次使用本节点的搜索编号（PathFinder 用）。
        /// 每次搜索换一个编号，第一次碰到时把上一轮残留的 G/H/Parent 清掉，
        /// 避免"上一次搜索的代价和父指针"污染本次路径。
        /// </summary>
        public int SearchId;

        public bool Walkable
        {
            get
            {
                return Map.EmptyCell(Location);
            }
        }

        public int FCost
        {
            get
            {
                return GCost + HCost;
            }
        }

        public int HeapIndex
        {
            get
            {
                return _heapIndex;
            }
            set
            {
                _heapIndex = value;
            }
        }

        public int CompareTo(Node nodeToCompare)
        {
            int num = FCost.CompareTo(nodeToCompare.FCost);
            if (num == 0)
                num = HCost.CompareTo(nodeToCompare.HCost);
            return -num;
        }

        public Node(MapControl map, int x, int y)
        {
            Map = map;
            Location = new Point(x, y);
            _heapIndex = -1;   // -1 = 不在堆里（旧版默认 0，Heap.Contains 会误判成"在堆里第 0 项"）
        }
    }
}
