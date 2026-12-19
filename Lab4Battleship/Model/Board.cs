namespace Lab4Battleship.Model;
public sealed class Board
{
    public const int Size = 10;
    public static readonly int[] Fleet = { 4, 3, 3, 2, 2, 2, 1, 1, 1, 1 };
    private readonly Cell[,] _cells = new Cell[Size, Size];
    private readonly List<Ship> _ships = new();
    public Cell[,] Cells => (Cell[,])_cells.Clone();
    public IReadOnlyList<Ship> Ships => _ships.AsReadOnly();
    public bool IsFleetComplete => _ships.Count == Fleet.Length;
    public bool AllShipsSunk => IsFleetComplete && _ships.All(s => s.IsSunk);
    private static bool Inside(int x, int y) => x >= 0 && x < Size && y >= 0 && y < Size;

    public bool CanPlaceShip(int x, int y, int length, bool horizontal)
    {
        for (int i = 0; i < length; i++)
        {
            int cx = x + (horizontal ? i : 0), cy = y + (horizontal ? 0 : i);
            if (!Inside(cx, cy)) return false;
            for (int dx = -1; dx <= 1; dx++)
                for (int dy = -1; dy <= 1; dy++)
                {
                    int nx = cx + dx, ny = cy + dy;
                    if (Inside(nx, ny) && _cells[nx, ny] == Cell.Ship) return false;
                }
        }
        return true;
    }

    public int Remaining(int length) => Fleet.Count(n => n == length) - _ships.Count(s => s.Length == length);

    public void PlaceShip(int x, int y, int length, bool horizontal)
    {
        if (!Fleet.Contains(length) || Remaining(length) <= 0)
            throw new RuleException("Кораблей такой длины больше не осталось.");
        if (!CanPlaceShip(x, y, length, horizontal))
            throw new RuleException("Здесь нельзя разместить корабль: проверьте границы и соседние клетки.");
        var positions = new List<(int X, int Y)>();
        for (int i = 0; i < length; i++)
        {
            int cx = x + (horizontal ? i : 0), cy = y + (horizontal ? 0 : i);
            _cells[cx, cy] = Cell.Ship;
            positions.Add((cx, cy));
        }
        _ships.Add(new Ship(positions));
    }

    public int ShipIndexAt(int x, int y)
    {
        for (int i = 0; i < _ships.Count; i++)
            if (_ships[i].Contains(x, y)) return i;
        return -1;
    }

    public void RemoveShip(int shipIndex)
    {
        if (shipIndex < 0 || shipIndex >= _ships.Count) return;
        foreach (var (x, y) in _ships[shipIndex].Cells)
            _cells[x, y] = Cell.Empty;
        _ships.RemoveAt(shipIndex);
    }

    public void MoveShip(int shipIndex, int x, int y, bool horizontal)
    {
        if (shipIndex < 0 || shipIndex >= _ships.Count)
            throw new RuleException("Корабль больше не существует.");

        Ship ship = _ships[shipIndex];
        int length = ship.Length;
        var oldCells = ship.Cells.ToArray();
        foreach (var (cx, cy) in oldCells) _cells[cx, cy] = Cell.Empty;

        if (!CanPlaceShip(x, y, length, horizontal))
        {
            foreach (var (cx, cy) in oldCells) _cells[cx, cy] = Cell.Ship;
            throw new RuleException("Нельзя переместить корабль: занятая клетка или выход за границы поля.");
        }

        var positions = new List<(int X, int Y)>();
        for (int i = 0; i < length; i++)
        {
            int cx = x + (horizontal ? i : 0), cy = y + (horizontal ? 0 : i);
            _cells[cx, cy] = Cell.Ship;
            positions.Add((cx, cy));
        }
        _ships[shipIndex] = new Ship(positions);
    }

    /// <summary>Можно ли поставить уже стоящий корабль в новую позицию (сам себе он не мешает).</summary>
    public bool CanMoveShip(int shipIndex, int x, int y, bool horizontal)
    {
        if (shipIndex < 0 || shipIndex >= _ships.Count) return false;
        Ship ship = _ships[shipIndex];
        foreach (var (cx, cy) in ship.Cells) _cells[cx, cy] = Cell.Empty;
        try { return CanPlaceShip(x, y, ship.Length, horizontal); }
        finally { foreach (var (cx, cy) in ship.Cells) _cells[cx, cy] = Cell.Ship; }
    }

    public void RotateShip(int shipIndex)
    {
        if (shipIndex < 0 || shipIndex >= _ships.Count)
            throw new RuleException("Корабль больше не существует.");
        var cells = _ships[shipIndex].Cells;
        int x = cells.Min(p => p.X), y = cells.Min(p => p.Y);
        bool horizontal = cells.Count == 1 || cells.All(p => p.Y == y);
        MoveShip(shipIndex, x, y, !horizontal);
    }

    public void GenerateFleet()
    {
        Clear();
        var rng = Random.Shared;
        foreach (int length in Fleet)
        {
            bool placed = false;
            for (int attempt = 0; attempt < 20000 && !placed; attempt++)
            {
                int x = rng.Next(Size), y = rng.Next(Size);
                bool horizontal = rng.Next(2) == 0;
                if (CanPlaceShip(x, y, length, horizontal))
                {
                    PlaceShip(x, y, length, horizontal);
                    placed = true;
                }
            }
            if (!placed) { GenerateFleet(); return; }
        }
    }

    public void Clear()
    {
        Array.Clear(_cells);
        _ships.Clear();
    }

    public ShotResult Shoot(int x, int y)
    {
        if (!Inside(x, y)) throw new RuleException("Выстрел за пределами поля.");
        if (_cells[x, y] is Cell.Miss or Cell.Hit) throw new RuleException("В эту клетку уже стреляли.");
        if (_cells[x, y] == Cell.Empty) { _cells[x, y] = Cell.Miss; return ShotResult.Miss; }
        Ship ship = _ships.Single(s => s.Contains(x, y));
        ship.Hit(x, y);
        _cells[x, y] = Cell.Hit;
        if (!ship.IsSunk) return ShotResult.Hit;
        MarkAround(ship);
        return ShotResult.Sunk;
    }

    private void MarkAround(Ship ship)
    {
        foreach (var (x, y) in ship.Cells)
            for (int dx = -1; dx <= 1; dx++)
                for (int dy = -1; dy <= 1; dy++)
                {
                    int nx = x + dx, ny = y + dy;
                    if (Inside(nx, ny) && _cells[nx, ny] == Cell.Empty) _cells[nx, ny] = Cell.Miss;
                }
    }

    public IReadOnlyList<(int X, int Y)> GetBlockedAroundSunkShip(int x, int y)
    {
        Ship ship = _ships.Single(s => s.Contains(x, y));
        if (!ship.IsSunk) return Array.Empty<(int, int)>();
        var blocked = new HashSet<(int, int)>();
        foreach (var (sx, sy) in ship.Cells)
            for (int dx = -1; dx <= 1; dx++)
                for (int dy = -1; dy <= 1; dy++)
                {
                    int nx = sx + dx, ny = sy + dy;
                    if (Inside(nx, ny) && _cells[nx, ny] == Cell.Miss) blocked.Add((nx, ny));
                }
        return blocked.ToArray();
    }

    public void RecordOpponentShot(int x, int y, ShotResult result, IEnumerable<int[]>? blocked = null)
    {
        if (!Inside(x, y) || _cells[x, y] != Cell.Empty) throw new RuleException("Некорректный или повторный выстрел.");
        _cells[x, y] = result == ShotResult.Miss ? Cell.Miss : Cell.Hit;
        if (blocked != null)
            foreach (var p in blocked)
                if (p.Length == 2 && Inside(p[0], p[1]) && _cells[p[0], p[1]] == Cell.Empty)
                    _cells[p[0], p[1]] = Cell.Miss;
    }

    public (int X, int Y) RandomUnshot(bool preferShip, Random rng)
    {
        var candidates = new List<(int X, int Y)>();
        for (int x = 0; x < Size; x++)
            for (int y = 0; y < Size; y++)
                if (_cells[x, y] == (preferShip ? Cell.Ship : Cell.Empty))
                    candidates.Add((x, y));
        if (candidates.Count == 0)
        {
            for (int x = 0; x < Size; x++)
                for (int y = 0; y < Size; y++)
                    if (_cells[x, y] is Cell.Empty or Cell.Ship) candidates.Add((x, y));
        }
        if (candidates.Count == 0) throw new RuleException("Нет доступных клеток для выстрела.");
        return candidates[rng.Next(candidates.Count)];
    }
}