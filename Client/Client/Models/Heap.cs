using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace Client.Models
{
    /// <summary>
    /// 二叉最小堆。2026-12-02 修：
    /// 1) 容量按需增长，不再一上来就按 地图宽×高 预分配（大地图每次寻路要 new 出几 MB 的数组）；
    /// 2) Contains 改用 HeapIndex=-1 判定，旧版用 items[item.HeapIndex] 比较，
    ///    节点不在堆里时 HeapIndex 默认 0，会和堆顶误判，导致对不存在的项做 UpdateItem 把堆结构搅乱；
    /// 3) RemoveFirst / UpdateItem 会对已出堆的项做防护。
    /// </summary>
    public class Heap<T> where T : IHeapItem<T>
    {
        private T[] items;
        private int currentItemCount;

        public Heap(int maxHeapSize)
        {
            if (maxHeapSize < 4) maxHeapSize = 4;
            items = new T[Math.Min(maxHeapSize, 1024)];
        }

        public void Add(T item)
        {
            if (currentItemCount >= items.Length)
                Array.Resize(ref items, Math.Min(items.Length * 2, Math.Max(items.Length * 2, 4)));

            item.HeapIndex = currentItemCount;
            items[currentItemCount] = item;
            SortUp(item);
            ++currentItemCount;
        }

        public T RemoveFirst()
        {
            T obj = items[0];
            --currentItemCount;

            if (currentItemCount > 0)
            {
                items[0] = items[currentItemCount];
                items[0].HeapIndex = 0;
                SortDown(items[0]);
            }

            items[currentItemCount] = default(T);
            obj.HeapIndex = -1;   // 出堆
            return obj;
        }

        public void UpdateItem(T item)
        {
            if (item.HeapIndex < 0 || item.HeapIndex >= currentItemCount) return;
            if (!ReferenceEquals(items[item.HeapIndex], item)) return;

            SortUp(item);
        }

        public int Count
        {
            get { return currentItemCount; }
        }

        public bool Contains(T item)
        {
            if (item.HeapIndex < 0 || item.HeapIndex >= currentItemCount) return false;
            return ReferenceEquals(items[item.HeapIndex], item);
        }

        private void SortDown(T item)
        {
            while (true)
            {
                int index1 = item.HeapIndex * 2 + 1;
                int index2 = item.HeapIndex * 2 + 2;
                if (index1 >= currentItemCount) break;

                int index3 = index1;
                if (index2 < currentItemCount && items[index1].CompareTo(items[index2]) < 0)
                    index3 = index2;
                if (item.CompareTo(items[index3]) >= 0) break;

                Swap(item, items[index3]);
            }
        }

        private void SortUp(T item)
        {
            int index = (item.HeapIndex - 1) / 2;
            while (item.HeapIndex > 0)
            {
                T obj = items[index];
                if (item.CompareTo(obj) <= 0) break;

                Swap(item, obj);
                index = (item.HeapIndex - 1) / 2;
            }
        }

        private void Swap(T itemA, T itemB)
        {
            items[itemA.HeapIndex] = itemB;
            items[itemB.HeapIndex] = itemA;
            int heapIndex = itemA.HeapIndex;
            itemA.HeapIndex = itemB.HeapIndex;
            itemB.HeapIndex = heapIndex;
        }
    }
}
