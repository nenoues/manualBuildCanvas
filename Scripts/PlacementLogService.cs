// PlacementLogService.cs (UPDATED / 逻辑保持原样,仅整理无改动)
using UnityEngine;
using System.Collections.Generic;

public class PlacementLogService : MonoBehaviour
{
    private readonly Stack<PlacementItemData> undoStack = new();
    private readonly Stack<PlacementItemData> redoStack = new();
    private readonly List<PlacementItemData> placedItems = new();

    public int UndoCount => undoStack.Count;
    public int RedoCount => redoStack.Count;
    public IReadOnlyList<PlacementItemData> PlacedItems => placedItems;

    public void RecordConfirm(PlacementItemData data)
    {
        undoStack.Push(data);
        redoStack.Clear();
        placedItems.Add(data);
    }

    public bool TryUndo(out PlacementItemData data)
    {
        if (undoStack.Count > 0)
        {
            data = undoStack.Pop();
            redoStack.Push(data);

            // 从已归安列表移除(按 id)
            for (int i = placedItems.Count - 1; i >= 0; i--)
            {
                if (placedItems[i] != null && placedItems[i].id == data.id)
                {
                    placedItems.RemoveAt(i);
                    break;
                }
            }
            return true;
        }
        data = null;
        return false;
    }

    public bool TryRedo(out PlacementItemData data)
    {
        if (redoStack.Count > 0)
        {
            data = redoStack.Pop();
            undoStack.Push(data);
            placedItems.Add(data);
            return true;
        }
        data = null;
        return false;
    }

    public void SetPlacedItemsFromSnapshot(List<PlacementItemData> items)
    {
        undoStack.Clear();
        redoStack.Clear();
        placedItems.Clear();

        if (items == null) return;

        // 恢复后认为这些都在"已归安"状态,可撤销
        foreach (var it in items)
        {
            if (it == null) continue;
            placedItems.Add(it);
            undoStack.Push(it);
        }
    }
}
