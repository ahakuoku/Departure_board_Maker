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
    {
        if (project.Rows <= 1) return;
        project.Rows--;
        if (project.RowHeights.Count > project.Rows) project.RowHeights.RemoveAt(project.RowHeights.Count - 1);
        foreach (var scene in project.Scenes)
        {
            ProjectStore.Normalize(scene);
            foreach (var frame in scene.Frames)
            {
                frame.Tiles.RemoveAll(tile => tile.Row >= project.Rows);
                foreach (var tile in frame.Tiles) tile.RowSpan = Math.Max(1, Math.Min(tile.RowSpan, project.Rows - tile.Row));
            }
        }
    }

    public static void RemoveLastColumn(BoardProject project)
    {
        if (project.Columns <= 1) return;
        project.Columns--;
        if (project.ColumnWidths.Count > project.Columns) project.ColumnWidths.RemoveAt(project.ColumnWidths.Count - 1);
        foreach (var scene in project.Scenes)
        {
            ProjectStore.Normalize(scene);
            foreach (var frame in scene.Frames)
            {
                frame.Tiles.RemoveAll(tile => tile.Column >= project.Columns);
                foreach (var tile in frame.Tiles) tile.ColumnSpan = Math.Max(1, Math.Min(tile.ColumnSpan, project.Columns - tile.Column));
            }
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
