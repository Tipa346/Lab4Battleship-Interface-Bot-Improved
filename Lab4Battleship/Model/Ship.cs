namespace Lab4Battleship.Model;
public sealed class Ship(IEnumerable<(int X, int Y)> cells)
{
    private readonly HashSet<(int X, int Y)> _hits = new();
    public IReadOnlyList<(int X, int Y)> Cells { get; } = cells.ToArray();
    public int Length => Cells.Count;
    public bool IsSunk => _hits.Count == Cells.Count;
    public bool Contains(int x, int y) => Cells.Contains((x, y));
    public void Hit(int x, int y)
    {
        if (!Contains(x, y)) throw new RuleException("Клетка не принадлежит кораблю.");
        _hits.Add((x, y));
    }
}