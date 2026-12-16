namespace AntennaLive.Core;

/// <summary>Dimensions d'une page du cart wall. Les cases sont repérées par (rangée, colonne), base zéro.</summary>
public sealed record CartGridLayout
{
    public const int MinSize = 1;
    public const int MaxSize = 8;
    public const int DefaultColumns = 6;
    public const int DefaultRows = 4;

    public CartGridLayout(int columns, int rows)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(columns, MinSize);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(columns, MaxSize);
        ArgumentOutOfRangeException.ThrowIfLessThan(rows, MinSize);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(rows, MaxSize);
        Columns = columns;
        Rows = rows;
    }

    public static CartGridLayout Default { get; } = new(DefaultColumns, DefaultRows);

    public int Columns { get; }
    public int Rows { get; }
    public int CellCount => Columns * Rows;

    public bool Contains(int row, int column) => row >= 0 && row < Rows && column >= 0 && column < Columns;

    /// <summary>Numéro affiché sur le bouton, à partir de 1, de gauche à droite puis de haut en bas.</summary>
    public int Number(int row, int column)
    {
        if (!Contains(row, column))
            throw new ArgumentOutOfRangeException(nameof(row));
        return row * Columns + column + 1;
    }
}
