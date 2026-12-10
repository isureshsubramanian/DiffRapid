using System;
using System.Collections.Generic;

namespace DiffRapid.Core.Folders;

/// <summary>Finds the next or previous file that has a difference in an ordered list of folder items.</summary>
public static class FolderChangeNavigator
{
    /// <summary>True for a file that differs: changed, present on one side only, renamed or moved, or unreadable.</summary>
    public static bool IsChangedFile(FolderCompareItem item)
    {
        if (item is null)
        {
            throw new ArgumentNullException(nameof(item));
        }

        return item.Kind != FolderItemKind.Folder && item.Status is
            FolderCompareStatus.Different or FolderCompareStatus.LeftOnly or FolderCompareStatus.RightOnly
            or FolderCompareStatus.TypeConflict or FolderCompareStatus.Renamed or FolderCompareStatus.Moved
            or FolderCompareStatus.Error;
    }

    /// <summary>
    /// The index of the closest changed file after (<paramref name="direction"/> &gt; 0) or before the item at
    /// <paramref name="current"/>, wrapping round the ends when <paramref name="wrap"/> is set. A
    /// <paramref name="current"/> of -1 starts from the top (forward) or the bottom (backward). Returns -1 when there
    /// is no changed file to go to; the current item itself is only returned after a full wrap.
    /// </summary>
    public static int Find(IReadOnlyList<FolderCompareItem> items, int current, int direction, bool wrap = true,
        Func<FolderCompareItem, bool>? isTarget = null)
    {
        if (items is null)
        {
            throw new ArgumentNullException(nameof(items));
        }

        if (direction == 0)
        {
            throw new ArgumentOutOfRangeException(nameof(direction), "The direction must be positive or negative.");
        }

        isTarget ??= IsChangedFile;
        var count = items.Count;
        if (count == 0)
        {
            return -1;
        }

        var step = direction > 0 ? 1 : -1;
        var start = current < 0 || current >= count ? (step > 0 ? -1 : count) : current;
        for (var visited = 0; visited < count; visited++)
        {
            var next = start + step * (visited + 1);
            if (next < 0 || next >= count)
            {
                if (!wrap)
                {
                    return -1;
                }

                next = ((next % count) + count) % count;
            }

            if (isTarget(items[next]))
            {
                return next;
            }
        }

        return -1;
    }
}
