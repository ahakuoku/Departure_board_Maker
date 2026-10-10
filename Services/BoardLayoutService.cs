using DepartureBoardSimulator.Models;

namespace DepartureBoardSimulator.Services;

public static class BoardLayoutService
{
    public static BoardTile? Merge(BoardScene scene, int row1, int column1, int row2, int column2, out string error)
    {
        ProjectStore.Normalize(scene);
        return Merge(scene.Frames[0], row1, column1, row2, column2, out error);
    }

    public static BoardTile? Merge(BoardFrame frame, int row1, int column1, int row2, int column2, out string error)
    {
        NormalizeBounds(ref row1, ref column1, ref row2, ref column2);
        error = "";
        if (row1 == row2 && column1 == column2)
        {
            error = "2つ以上のセルを選択してください。";
            return null;
        }
        var intersecting = frame.Tiles.Where(tile => Intersects(tile, row1, column1, row2, column2)).ToList();
        if (intersecting.Any(tile => !IsInside(tile, row1, column1, row2, column2)))
        {
            error = "選択範囲の外へまたがる結合セルがあります。先にそのセルを結合解除してください。";
            return null;
        }
        var anchor = intersecting.FirstOrDefault(tile => tile.Row == row1 && tile.Column == column1)
            ?? new BoardTile { Row = row1, Column = column1 };
        foreach (var tile in intersecting.Where(tile => !ReferenceEquals(tile, anchor))) frame.Tiles.Remove(tile);
        if (!frame.Tiles.Contains(anchor)) frame.Tiles.Add(anchor);
        anchor.RowSpan = row2 - row1 + 1;
        anchor.ColumnSpan = column2 - column1 + 1;
        return anchor;
    }

    public static bool Unmerge(BoardScene scene, int row, int column)
    {
        ProjectStore.Normalize(scene);
        return Unmerge(scene.Frames[0], row, column);
    }

    public static bool Unmerge(BoardFrame frame, int row, int column)
    {
        var tile = frame.Tiles.Where(item => Contains(item, row, column)).OrderByDescending(item => item.Layer).FirstOrDefault();
        if (tile is null) return false;
        tile.RowSpan = 1;
        tile.ColumnSpan = 1;
        return true;
    }

    public static void RemoveLastRow(BoardProject project)
        => RemoveRow(project, project.Rows - 1);

    public static void InsertRow(BoardProject project, int index)
    {
        index = Math.Clamp(index, 0, project.Rows);
        var template = project.RowHeights.ElementAtOrDefault(Math.Min(index, project.Rows - 1));
        project.RowHeights.Insert(index, template > 0 ? template : 96);
        project.Rows++;
        foreach (var frame in AllFrames(project))
        foreach (var tile in frame.Tiles)
        {
            if (tile.Row >= index) tile.Row++;
            else if (tile.Row + tile.RowSpan > index) tile.RowSpan++;
        }
    }

    public static void RemoveRow(BoardProject project, int index)
    {
        if (project.Rows <= 1 || index < 0 || index >= project.Rows) return;
        project.Rows--;
        if (index < project.RowHeights.Count) project.RowHeights.RemoveAt(index);
        foreach (var frame in AllFrames(project))
        {
            for (var tileIndex = frame.Tiles.Count - 1; tileIndex >= 0; tileIndex--)
            {
                var tile = frame.Tiles[tileIndex];
                if (tile.Row > index) tile.Row--;
                else if (tile.Row <= index && tile.Row + tile.RowSpan > index)
                {
                    if (tile.RowSpan == 1) frame.Tiles.RemoveAt(tileIndex);
                    else tile.RowSpan--;
                }
            }
        }
    }

    public static void RemoveLastColumn(BoardProject project)
        => RemoveColumn(project, project.Columns - 1);

    public static void InsertColumn(BoardProject project, int index)
    {
        index = Math.Clamp(index, 0, project.Columns);
        var template = project.ColumnWidths.ElementAtOrDefault(Math.Min(index, project.Columns - 1));
        project.ColumnWidths.Insert(index, template > 0 ? template : 180);
        project.Columns++;
        foreach (var frame in AllFrames(project))
        foreach (var tile in frame.Tiles)
        {
            if (tile.Column >= index) tile.Column++;
            else if (tile.Column + tile.ColumnSpan > index) tile.ColumnSpan++;
        }
    }

    public static void RemoveColumn(BoardProject project, int index)
    {
        if (project.Columns <= 1 || index < 0 || index >= project.Columns) return;
        project.Columns--;
        if (index < project.ColumnWidths.Count) project.ColumnWidths.RemoveAt(index);
        foreach (var frame in AllFrames(project))
        {
            for (var tileIndex = frame.Tiles.Count - 1; tileIndex >= 0; tileIndex--)
            {
                var tile = frame.Tiles[tileIndex];
                if (tile.Column > index) tile.Column--;
                else if (tile.Column <= index && tile.Column + tile.ColumnSpan > index)
                {
                    if (tile.ColumnSpan == 1) frame.Tiles.RemoveAt(tileIndex);
                    else tile.ColumnSpan--;
                }
            }
        }
    }

    private static IEnumerable<BoardFrame> AllFrames(BoardProject project)
    {
        foreach (var scene in project.Scenes)
        {
            ProjectStore.Normalize(scene);
            foreach (var frame in scene.Frames) yield return frame;
            foreach (var frame in scene.PeriodicFrames) yield return frame;
        }
    }

    private static bool Contains(BoardTile tile, int row, int column) =>
        row >= tile.Row && row < tile.Row + tile.RowSpan && column >= tile.Column && column < tile.Column + tile.ColumnSpan;

    private static bool Intersects(BoardTile tile, int row1, int column1, int row2, int column2) =>
        tile.Row <= row2 && tile.Row + tile.RowSpan - 1 >= row1 &&
        tile.Column <= column2 && tile.Column + tile.ColumnSpan - 1 >= column1;

    private static bool IsInside(BoardTile tile, int row1, int column1, int row2, int column2) =>
        tile.Row >= row1 && tile.Column >= column1 &&
        tile.Row + tile.RowSpan - 1 <= row2 && tile.Column + tile.ColumnSpan - 1 <= column2;

    private static void NormalizeBounds(ref int row1, ref int column1, ref int row2, ref int column2)
    {
        if (row1 > row2) (row1, row2) = (row2, row1);
        if (column1 > column2) (column1, column2) = (column2, column1);
    }
}
