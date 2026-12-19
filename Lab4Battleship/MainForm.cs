using Lab4Battleship.Model;
using Lab4Battleship.Network;

namespace Lab4Battleship;

public sealed class MainForm : Form
{
    private readonly Panel _root = new() { Dock = DockStyle.Fill };
    private readonly Board _myBoard = new();
    private readonly Board _enemyView = new();
    private readonly Board _botBoard = new();
    private readonly Random _rng = new();
    private readonly CancellationTokenSource _lifetime = new();
    private Connection? _connection;
    private CancellationTokenSource? _netCts;
    private bool _isHost, _localReady, _remoteReady, _myTurn, _online, _botMode;
    private bool _waitingResult, _botThinking;
    private int _difficulty = 10;
    private string _myName = "Игрок", _opponentName = "Соперник";
    private Label _status = new();
    private Label _readyEdge = new();
    private readonly Dictionary<int, List<Panel>> _pool = new();
    private Point _dragStart;
    private bool _dragStarted;
    private int _dragShipIndex = -1;
    private readonly Button[,] _myCells = new Button[10,10];
    private readonly Button[,] _enemyCells = new Button[10,10];
    private Control _screen = new Panel();

    // Игровой экран строится один раз; дальше обновляются только кнопки.
    private readonly Button[,] _playMyCells = new Button[10,10];
    private readonly Button[,] _playEnemyCells = new Button[10,10];
    private Control? _playPage;
    private int _previewKey = -1;

    /// <summary>Описание перетаскиваемого корабля: из списка слева ("new") или с поля ("placed").</summary>
    private sealed record DragInfo(bool IsNew, int Length, int Offset, int ShipIndex, int OffX, int OffY);

    /// <summary>Таблица с двойной буферизацией, чтобы перерисовка не мигала.</summary>
    private sealed class DoubleBufferedTable : TableLayoutPanel
    {
        public DoubleBufferedTable() { DoubleBuffered = true; ResizeRedraw = true; }
    }

    public MainForm()
    {
        Text = "Морской бой";
        MinimumSize = new Size(1080, 760);
        StartPosition = FormStartPosition.CenterScreen;
        BackColor = Color.FromArgb(20, 29, 43);
        DoubleBuffered = true;
        Controls.Add(_root);
        ShowMenu();
    }

    private Button MakeButton(string text, int width = 220)
    {
        var b = new Button { Text = text, Width = width, Height = 46, FlatStyle = FlatStyle.Flat,
            BackColor = Color.FromArgb(43, 112, 190), ForeColor = Color.White,
            Font = new Font("Segoe UI", 11, FontStyle.Bold), Margin = new Padding(8) };
        b.FlatAppearance.BorderSize = 0;
        return b;
    }
    private Label MakeLabel(string text, int size = 12)
        => new() { Text = text, ForeColor = Color.White, Font = new Font("Segoe UI", size, FontStyle.Regular), AutoSize = true, Margin = new Padding(8) };
    private TextBox MakeInput(string value, int width = 240)
        => new() { Text = value, Width = width, Font = new Font("Segoe UI", 12), Margin = new Padding(8) };

    private void SetScreen(Control view)
    {
        _root.Controls.Clear();
        view.Dock = DockStyle.Fill;
        _root.Controls.Add(view);
        _screen = view;
    }
    private Panel CenterPanel()
    {
        var p = new Panel { Dock = DockStyle.Fill, BackColor = BackColor };
        return p;
    }
    private void ShowMenu()
    {
        var p = CenterPanel();
        var layout = new FlowLayoutPanel { FlowDirection = FlowDirection.TopDown, WrapContents = false, AutoSize = true, Anchor = AnchorStyles.None };
        layout.Controls.Add(MakeLabel("МОРСКОЙ БОЙ", 28));
        layout.Controls.Add(MakeLabel("Выберите режим игры", 14));
        var online = MakeButton("Играть онлайн");
        var bot = MakeButton("Играть с ботом");
        online.Click += (_,_) => ShowConnectScreen();
        bot.Click += (_,_) => ShowDifficultyScreen();
        layout.Controls.Add(online); layout.Controls.Add(bot);
        p.Controls.Add(layout);
        p.Resize += (_,_) => layout.Location = new Point((p.Width-layout.Width)/2, (p.Height-layout.Height)/2);
        SetScreen(p);
    }

    private void ShowConnectScreen()
    {
        var p = CenterPanel();
        var f = new FlowLayoutPanel { FlowDirection = FlowDirection.TopDown, WrapContents = false, AutoSize = true };
        f.Controls.Add(MakeLabel("Подключение к игре", 22));
        var ip = MakeInput("127.0.0.1"); var port = MakeInput("5050", 100); var nick = MakeInput("Игрок");
        f.Controls.Add(MakeLabel("IP-адрес")); f.Controls.Add(ip);
        f.Controls.Add(MakeLabel("Порт")); f.Controls.Add(port);
        f.Controls.Add(MakeLabel("Никнейм")); f.Controls.Add(nick);
        var host = MakeButton("Создать игру");
        var join = MakeButton("Подключиться");
        var back = MakeButton("Назад", 120);
        host.Click += async (_,_) => await ConnectOnline(true, ip.Text, port.Text, nick.Text);
        join.Click += async (_,_) => await ConnectOnline(false, ip.Text, port.Text, nick.Text);
        back.Click += (_,_) => ShowMenu();
        f.Controls.Add(host); f.Controls.Add(join); f.Controls.Add(back);
        p.Controls.Add(f); p.Resize += (_,_) => f.Location = new Point((p.Width-f.Width)/2, (p.Height-f.Height)/2);
        SetScreen(p);
    }

    private async Task ConnectOnline(bool host, string ip, string portText, string nick)
    {
        if (!int.TryParse(portText, out int port) || port is < 1 or > 65535) { MessageBox.Show("Укажите корректный порт."); return; }
        _myName = string.IsNullOrWhiteSpace(nick) ? "Игрок" : nick.Trim();
        _isHost = host; _online = true; _botMode = false;
        _netCts = new CancellationTokenSource();
        _connection = new Connection();
        ShowWaiting("Ожидание подключения...");
        try
        {
            if (host) await _connection.HostAsync(port, _netCts.Token);
            else await _connection.ConnectAsync(ip.Trim(), port, _netCts.Token);
            await _connection.SendAsync(new NetMessage { Type = "HELLO", Name = _myName }, _netCts.Token);
            NetMessage hello = await _connection.ReceiveAsync(_netCts.Token);
            if (hello.Type != "HELLO") throw new IOException("Соперник не отправил приветствие.");
            _opponentName = string.IsNullOrWhiteSpace(hello.Name) ? "Соперник" : hello.Name;
            _myBoard.Clear();
            _enemyView.Clear();
            _localReady = _remoteReady = false;
            ShowLobby();
            _ = ReceiveLoop(_netCts.Token);
        }
        catch (Exception ex) { await CloseNetwork(); MessageBox.Show("Не удалось подключиться: " + ex.Message); ShowMenu(); }
    }

    private void ShowWaiting(string message)
    {
        var p = CenterPanel(); var l = MakeLabel(message, 18); p.Controls.Add(l);
        p.Resize += (_,_) => l.Location = new Point((p.Width-l.Width)/2,(p.Height-l.Height)/2);
        SetScreen(p);
    }

    private void ShowDifficultyScreen()
    {
        var p = CenterPanel();
        var f = new FlowLayoutPanel { FlowDirection = FlowDirection.TopDown, WrapContents = false, AutoSize = true };
        f.Controls.Add(MakeLabel("Сложность бота", 22));
        foreach (var item in new[] { ("Лёгкий", 10), ("Средний", 30), ("Сложный", 50) })
        {
            var b = MakeButton(item.Item1);
            b.Click += (_,_) => { _difficulty = item.Item2; StartBotSetup(); };
            f.Controls.Add(b);
        }
        var back = MakeButton("Назад"); back.Click += (_,_) => ShowMenu(); f.Controls.Add(back);
        p.Controls.Add(f); p.Resize += (_,_) => f.Location = new Point((p.Width-f.Width)/2,(p.Height-f.Height)/2);
        SetScreen(p);
    }

    private void StartBotSetup()
    {
        _online = false; _botMode = true; _myName = "Игрок"; _opponentName = "Компьютер";
        _myBoard.Clear(); _enemyView.Clear(); _botBoard.GenerateFleet();
        _localReady = false;
        ShowSetup(false);
    }

    private void ShowLobby() => ShowSetup(true);

    private void ShowSetup(bool online)
    {
        var page = new Panel { Dock = DockStyle.Fill, AutoScroll = true, BackColor = BackColor };
        var content = new TableLayoutPanel
        {
            AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink,
            ColumnCount = online ? 3 : 2, RowCount = 2, Padding = new Padding(12),
            BackColor = BackColor, Location = new Point(0, 0)
        };
        content.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 275));
        content.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 455));
        if (online) content.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 455));

        var poolPanel = new Panel { Width = 260, Height = 560, BackColor = Color.FromArgb(29,42,60), Margin = new Padding(6), Padding = new Padding(10) };
        var poolHeader = MakeLabel("Доступные корабли", 15);
        poolHeader.Location = new Point(8, 8);
        poolPanel.Controls.Add(poolHeader);
        var poolFlow = new FlowLayoutPanel
        {
            Location = new Point(6, 42), Width = 248, Height = 475,
            FlowDirection = FlowDirection.TopDown, WrapContents = false,
            AutoScroll = false, BackColor = Color.FromArgb(29,42,60)
        };
        poolPanel.Controls.Add(poolFlow);
        _pool.Clear();

        foreach (int length in Board.Fleet.Distinct().OrderByDescending(x => x))
        {
            var list = new List<Panel>();
            _pool[length] = list;
            for (int i = 0; i < Board.Fleet.Count(n => n == length); i++)
            {
                // В пуле модели всегда горизонтальные и не реагируют на одиночный клик.
                var sprite = CreateShipSprite(length, 27, false);
                sprite.Tag = length;
                sprite.Width = 150;
                sprite.Height = 30;
                sprite.Margin = new Padding(2);
                sprite.Cursor = Cursors.Hand;
                sprite.MouseDown += (_, e) =>
                {
                    if (e.Button != MouseButtons.Left) return;
                    _dragStart = e.Location;
                    _dragStarted = false;
                };
                sprite.MouseMove += (_, e) =>
                {
                    if (e.Button != MouseButtons.Left || _dragStarted) return;
                    if (Math.Abs(e.X - _dragStart.X) + Math.Abs(e.Y - _dragStart.Y) < 5) return;
                    _dragStarted = true;
                    // Запоминаем, за какую палубу взяли корабль: она окажется под курсором.
                    int offset = Math.Clamp((_dragStart.X - 6) / 27, 0, length - 1);
                    var data = new DataObject();
                    data.SetData(DataFormats.Text, "new:" + length + ":" + offset);
                    sprite.DoDragDrop(data, DragDropEffects.Copy);
                    RefreshSetupGrids();
                };
                list.Add(sprite);
                poolFlow.Controls.Add(sprite);
            }
        }

        // Корабль с поля можно перетащить обратно в список слева.
        EnableReturnDrop(poolPanel);

        var ownPanel = new Panel { Width = 440, Height = 560, BackColor = Color.FromArgb(29,42,60), Margin = new Padding(6), Padding = new Padding(8) };
        var ownTitle = MakeLabel(_myName + " — ваше поле", 16);
        ownTitle.Location = new Point(8, 8); ownPanel.Controls.Add(ownTitle);
        var myGrid = CreateGrid(_myCells, false);
        myGrid.Location = new Point(6, 42); ownPanel.Controls.Add(myGrid);

        var rightPanel = new Panel { Width = 440, Height = 560, BackColor = Color.FromArgb(29,42,60), Margin = new Padding(6), Padding = new Padding(8) };
        var rightTitle = MakeLabel(_opponentName + " — поле скрыто", 16);
        rightTitle.Location = new Point(8, 8); rightPanel.Controls.Add(rightTitle);
        var enemyGrid = CreateGrid(_enemyCells, true);
        enemyGrid.Location = new Point(6, 42); rightPanel.Controls.Add(enemyGrid);
        if (!online)
        {
            rightTitle.Text = "Компьютер — поле скрыто";
            var hint = MakeLabel("Поле компьютера скрыто до конца игры", 10);
            hint.Location = new Point(12, 482); rightPanel.Controls.Add(hint);
        }

        content.Controls.Add(poolPanel, 0, 0);
        content.Controls.Add(ownPanel, 1, 0);
        if (online) content.Controls.Add(rightPanel, 2, 0);
        else rightPanel.Dispose();

        var bottom = new FlowLayoutPanel
        {
            Location = new Point(12, 580), Width = online ? 1120 : 660, Height = 62,
            WrapContents = false, FlowDirection = FlowDirection.LeftToRight,
            BackColor = BackColor, Anchor = AnchorStyles.Top | AnchorStyles.Left
        };
        var random = MakeButton("Случайная расстановка", 240);
        random.Click += (_, _) => { _myBoard.GenerateFleet(); RefreshSetupGrids(); };
        var ready = MakeButton(online ? "Готов" : "Начать игру", 180);
        var cancel = MakeButton("Отменить готовность", 120);
        cancel.Height = 30; cancel.Font = new Font("Segoe UI", 8); cancel.Visible = false;
        var back = MakeButton("В меню", 440);
        _readyEdge = MakeLabel("", 10);
        ready.Click += async (_, _) =>
        {
            if (!_myBoard.IsFleetComplete) { MessageBox.Show("Сначала разместите весь флот."); return; }
            _localReady = true; ready.Enabled = false; cancel.Visible = online;
            poolPanel.Enabled = false; ownPanel.Enabled = false; random.Enabled = false;
            ownPanel.BackColor = Color.FromArgb(35, 90, 58);
            _readyEdge.Text = "Вы готовы";
            if (online && _connection != null)
                await _connection.SendAsync(new NetMessage { Type = "READY", Ready = true });
            else if (!online) BeginLocalBotGame();
            TryStartOnlineGame();
        };
        cancel.Click += async (_, _) =>
        {
            _localReady = false; ready.Enabled = true; cancel.Visible = false;
            poolPanel.Enabled = true; ownPanel.Enabled = true; random.Enabled = true;
            ownPanel.BackColor = Color.FromArgb(29, 42, 60);
            _readyEdge.Text = "Готовность отменена";
            if (online && _connection != null)
                await _connection.SendAsync(new NetMessage { Type = "READY", Ready = false });
        };
        back.Click += async (_, _) => { if (online) await CloseNetwork(); ShowMenu(); };
        back.Location = new Point(6, 496);
        back.Width = 424;
        back.Height = 46;
        ownPanel.Controls.Add(back);
        bottom.Controls.Add(random); bottom.Controls.Add(ready); bottom.Controls.Add(cancel);
        bottom.Controls.Add(_readyEdge);

        content.Controls.Add(bottom, 0, 1);
        content.SetColumnSpan(bottom, online ? 3 : 2);
        content.RowCount = 2;
        content.RowStyles.Add(new RowStyle(SizeType.Absolute, 570));
        content.RowStyles.Add(new RowStyle(SizeType.Absolute, 70));
        page.Controls.Add(content);
        page.Resize += (_, _) => { content.Location = new Point(Math.Max(0, (page.ClientSize.Width - content.Width) / 2), 0); };
        SetScreen(page);
        RefreshSetupGrids();
    }

    private Panel CreateShipSprite(int length, int cellSize, bool vertical)
    {
        var sprite = new Panel
        {
            BackColor = Color.Transparent,
            Width = vertical ? cellSize + 12 : length * cellSize + 12,
            Height = vertical ? length * cellSize + 12 : cellSize + 12
        };
        sprite.AccessibleDescription = vertical ? "V" : "H";
        sprite.Paint += (_, e) =>
        {
            e.Graphics.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            int w = cellSize - 3;
            bool drawVertical = sprite.AccessibleDescription == "V";
            using var brush = new SolidBrush(Color.FromArgb(113, 157, 190));
            using var pen = new Pen(Color.FromArgb(28, 54, 76), 2);
            for (int i = 0; i < length; i++)
            {
                var rect = drawVertical
                    ? new Rectangle(6, 6 + i * cellSize, w, w)
                    : new Rectangle(6 + i * cellSize, 6, w, w);
                e.Graphics.FillRectangle(brush, rect);
                e.Graphics.DrawRectangle(pen, rect);
            }
        };
        return sprite;
    }

    private Control CreateGrid(Button[,] storage, bool enemy)
    {
        var grid = new TableLayoutPanel { Width = 430, Height = 430, RowCount = 11, ColumnCount = 11, BackColor = Color.FromArgb(17,26,39), Padding = new Padding(2) };
        for (int i=0;i<11;i++) { grid.RowStyles.Add(new RowStyle(SizeType.Percent,100f/11)); grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100f/11)); }
        grid.Controls.Add(new Label { Text="", Dock=DockStyle.Fill },0,0);
        for (int i=0;i<10;i++)
        {
            grid.Controls.Add(new Label { Text=((char)('А'+i)).ToString(), ForeColor=Color.White, TextAlign=ContentAlignment.MiddleCenter, Dock=DockStyle.Fill },i+1,0);
            grid.Controls.Add(new Label { Text=(i+1).ToString(), ForeColor=Color.White, TextAlign=ContentAlignment.MiddleCenter, Dock=DockStyle.Fill },0,i+1);
        }
        for (int y=0;y<10;y++) for (int x=0;x<10;x++)
        {
            int cx=x, cy=y;
            var b = new Button { Dock=DockStyle.Fill, Margin=new Padding(1), FlatStyle=FlatStyle.Flat, BackColor=Color.White, Tag=(x,y) };
            b.FlatAppearance.BorderColor=Color.LightGray;
            if (!enemy)
            {
                b.AllowDrop=true;
                b.DragEnter += (_,e) => OnCellDrag(e, cx, cy);
                b.DragOver += (_,e) => OnCellDrag(e, cx, cy);
                b.DragDrop += (_,e) =>
                {
                    try
                    {
                        if (TryParseDrag(e, out var drag))
                        {
                            var target = EvaluateDrop(drag, cx, cy);
                            if (drag.IsNew) _myBoard.PlaceShip(target.X, target.Y, drag.Length, target.Horizontal);
                            else _myBoard.MoveShip(drag.ShipIndex, target.X, target.Y, target.Horizontal);
                        }
                    }
                    catch (Exception ex) { MessageBox.Show(ex.Message); }
                    finally { RefreshSetupGrids(); }
                };
                b.MouseDown += (_, e) =>
                {
                    if (e.Button == MouseButtons.Right)
                    {
                        int index = _myBoard.ShipIndexAt(cx, cy);
                        if (index >= 0) { _myBoard.RemoveShip(index); RefreshSetupGrids(); }
                    }
                    else if (e.Button == MouseButtons.Left)
                    {
                        int index = _myBoard.ShipIndexAt(cx, cy);
                        if (index >= 0) { _dragShipIndex = index; _dragStart = e.Location; _dragStarted = false; }
                    }
                };
                b.MouseMove += (_, e) =>
                {
                    if (e.Button != MouseButtons.Left || _dragShipIndex < 0 || _dragStarted) return;
                    if (Math.Abs(e.X - _dragStart.X) + Math.Abs(e.Y - _dragStart.Y) < 5) return;
                    _dragStarted = true;
                    var ship = _myBoard.Ships[_dragShipIndex];
                    var anchor = ship.Cells.MinBy(p => p.X + p.Y * 10);
                    int ox = cx - anchor.X, oy = cy - anchor.Y;

                    var data = new DataObject();
                    data.SetData(DataFormats.Text, "placed:" + _dragShipIndex + ":" + ox + ":" + oy);
                    _dragShipIndex = -1;
                    b.DoDragDrop(data, DragDropEffects.Move);
                    RefreshSetupGrids();
                };
                b.MouseClick += (_, e) =>
                {
                    if (e.Button == MouseButtons.Left && !_dragStarted)
                    {
                        int index = _myBoard.ShipIndexAt(cx, cy);
                        if (index >= 0)
                        {
                            try { _myBoard.RotateShip(index); RefreshSetupGrids(); }
                            catch (Exception ex) { MessageBox.Show(ex.Message); }
                        }
                    }
                    _dragShipIndex = -1;
                };
            }
            storage[x,y]=b; grid.Controls.Add(b,x+1,y+1);
        }
        return grid;
    }

    private static bool TryParseDrag(DragEventArgs e, out DragInfo info)
    {
        info = new DragInfo(false, 0, 0, -1, 0, 0);
        string? payload = e.Data?.GetData(DataFormats.Text) as string
                          ?? e.Data?.GetData(DataFormats.StringFormat) as string;
        if (string.IsNullOrEmpty(payload)) return false;
        var parts = payload.Split(':');
        try
        {
            if (parts[0] == "new" && parts.Length == 3)
            {
                info = new DragInfo(true, int.Parse(parts[1]), int.Parse(parts[2]), -1, 0, 0);
                return true;
            }
            if (parts[0] == "placed" && parts.Length == 4)
            {
                info = new DragInfo(false, 0, 0, int.Parse(parts[1]), int.Parse(parts[2]), int.Parse(parts[3]));
                return true;
            }
        }
        catch (FormatException) { }
        return false;
    }

    /// <summary>Куда встанет корабль, если отпустить его над клеткой (cx, cy), и допустима ли позиция.</summary>
    private (int X, int Y, bool Horizontal, bool Valid) EvaluateDrop(DragInfo drag, int cx, int cy)
    {
        if (drag.IsNew)
        {
            int ax = cx - drag.Offset;
            return (ax, cy, true, _myBoard.Remaining(drag.Length) > 0 && _myBoard.CanPlaceShip(ax, cy, drag.Length, true));
        }
        if (drag.ShipIndex < 0 || drag.ShipIndex >= _myBoard.Ships.Count) return (cx, cy, true, false);
        var ship = _myBoard.Ships[drag.ShipIndex];
        bool horizontal = ship.Length == 1 || ship.Cells.All(p => p.Y == ship.Cells[0].Y);
        int x = cx - drag.OffX, y = cy - drag.OffY;
        return (x, y, horizontal, _myBoard.CanMoveShip(drag.ShipIndex, x, y, horizontal));
    }

    private void OnCellDrag(DragEventArgs e, int cx, int cy)
    {
        if (!TryParseDrag(e, out var drag)) { e.Effect = DragDropEffects.None; return; }
        ShowDropPreview(drag, cx, cy);
        bool valid = EvaluateDrop(drag, cx, cy).Valid;
        e.Effect = !valid ? DragDropEffects.None : drag.IsNew ? DragDropEffects.Copy : DragDropEffects.Move;
    }

    /// <summary>Подсвечивает клетки будущей позиции: зелёным, если можно, красным, если нельзя.</summary>
    private void ShowDropPreview(DragInfo drag, int cx, int cy)
    {
        int key = cy * 10 + cx;
        if (_previewKey == key) return;
        RefreshSetupGrids();
        _previewKey = key;

        var target = EvaluateDrop(drag, cx, cy);
        int length = drag.IsNew ? drag.Length : _myBoard.Ships[drag.ShipIndex].Length;
        Color color = target.Valid ? Color.LightGreen : Color.LightCoral;
        for (int i = 0; i < length; i++)
        {
            int px = target.X + (target.Horizontal ? i : 0), py = target.Y + (target.Horizontal ? 0 : i);
            if (px >= 0 && px < 10 && py >= 0 && py < 10) _myCells[px, py].BackColor = color;
        }
    }

    private void EnableReturnDrop(Control control)
    {
        control.AllowDrop = true;
        control.DragEnter += OnPoolDrag;
        control.DragOver += OnPoolDrag;
        control.DragDrop += OnPoolDrop;
        foreach (Control child in control.Controls) EnableReturnDrop(child);
    }

    private void OnPoolDrag(object? sender, DragEventArgs e)
    {
        bool fromField = TryParseDrag(e, out var drag) && !drag.IsNew;
        e.Effect = fromField ? DragDropEffects.Move : DragDropEffects.None;
        if (_previewKey != -1) RefreshSetupGrids();
    }

    private void OnPoolDrop(object? sender, DragEventArgs e)
    {
        if (TryParseDrag(e, out var drag) && !drag.IsNew) _myBoard.RemoveShip(drag.ShipIndex);
        RefreshSetupGrids();
    }

    private void RefreshSetupGrids()
    {
        _previewKey = -1;
        var cells = _myBoard.Cells;
        for(int x=0;x<10;x++) for(int y=0;y<10;y++)
        {
            _myCells[x,y].Text = "";
            _myCells[x,y].BackColor = cells[x,y]==Cell.Ship ? Color.LightSteelBlue : Color.White;
        }

        foreach (var kv in _pool)
        {
            int remaining = _myBoard.Remaining(kv.Key);
            for (int i = 0; i < kv.Value.Count; i++)
            {
                var sprite = kv.Value[i];
                bool available = i < remaining;
                sprite.Visible = available;
                sprite.Enabled = available;
                sprite.BackColor = available ? Color.Transparent : Color.Transparent;
            }
        }

        for (int index = 0; index < _myBoard.Ships.Count; index++)
        {
            var ship = _myBoard.Ships[index];
            bool horizontal = ship.Length == 1 || ship.Cells.All(p => p.Y == ship.Cells[0].Y);
            foreach (var (x, y) in ship.Cells)
            {
                var button = _myCells[x, y];
                button.BackColor = Color.LightSteelBlue;
                button.Text = "";
                button.Tag = index;
            }
        }
    }

    private void BeginLocalBotGame()
    {
        _botThinking = false;
        _waitingResult = false;
        _myTurn = true;
        ShowPlaying();
    }

    private void TryStartOnlineGame()
    {
        if (!_online || !_localReady || !_remoteReady) return;
        _myTurn = _isHost;
        if (_isHost)
            _ = _connection!.SendAsync(new NetMessage { Type="START", First=true });
        ShowPlaying();
    }

    private async Task ReceiveLoop(CancellationToken token)
    {
        try
        {
            while(!token.IsCancellationRequested && _connection!=null)
            {
                var msg=await _connection.ReceiveAsync(token);
                if(IsDisposed) return;
                BeginInvoke(new Action(async () => await HandleMessage(msg)));
            }
        }
        catch(OperationCanceledException) { }
        catch(Exception ex)
        {
            if(!IsDisposed) BeginInvoke(new Action(async () => { MessageBox.Show("Соединение закрыто: "+ex.Message); await CloseNetwork(); ShowMenu(); }));
        }
    }

    private async Task HandleMessage(NetMessage msg)
    {
        try
        {
            switch(msg.Type)
            {
                case "READY":
                    _remoteReady=msg.Ready;
                    if(_screen.Controls.Count>0) { /* состояние готовности отображается статусом */ }
                    if(_remoteReady) _status.Text="Соперник готов.";
                    else _status.Text="Соперник отменил готовность.";
                    _readyEdge.Text = _remoteReady ? "Соперник готов" : "Соперник ещё не готов";
                    TryStartOnlineGame();
                    break;
                case "START":
                    _myTurn=!msg.First;
                    ShowPlaying();
                    break;
                case "SHOT":
                    var result=_myBoard.Shoot(msg.X,msg.Y);
                    var blocked=result==ShotResult.Sunk ? _myBoard.GetBlockedAroundSunkShip(msg.X,msg.Y).Select(p=>new[]{p.X,p.Y}).ToList() : new List<int[]>();
                    await _connection!.SendAsync(new NetMessage { Type="RESULT", X=msg.X,Y=msg.Y,Result=result.ToString(),Blocked=blocked });
                    if(_myBoard.AllShipsSunk) { await _connection.SendAsync(new NetMessage{Type="GAME_OVER"}); ShowEnd(false); }
                    else if(result==ShotResult.Miss) _myTurn=true;
                    RefreshPlaying();
                    break;
                case "RESULT":
                    _waitingResult=false;
                    var sr=Enum.Parse<ShotResult>(msg.Result);
                    _enemyView.RecordOpponentShot(msg.X,msg.Y,sr,msg.Blocked);
                    if(sr==ShotResult.Miss) _myTurn=false;
                    if(_enemyView.Ships.Count==0 && false) { }
                    RefreshPlaying();
                    break;
                case "GAME_OVER": ShowEnd(true); break;
                case "RESTART": _myBoard.Clear(); _enemyView.Clear(); _localReady=false;_remoteReady=false;ShowLobby();break;
            }
        }
        catch(Exception ex) { MessageBox.Show(ex.Message,"Сетевая ошибка"); }
    }

    private void ShowPlaying()
    {
        var page = new DoubleBufferedTable { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 2, Padding = new Padding(16), BackColor = BackColor };
        page.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50)); page.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
        page.RowStyles.Add(new RowStyle(SizeType.Percent, 100)); page.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        var own = MakePlayBoard("Ваше поле", false, _playMyCells);
        var enemy = MakePlayBoard(_opponentName + " — поле противника", true, _playEnemyCells);
        page.Controls.Add(own, 0, 0); page.Controls.Add(enemy, 1, 0);
        _status = MakeLabel(_myTurn ? "Ваш ход" : "Ход соперника", 14);
        page.Controls.Add(_status, 0, 1); page.SetColumnSpan(_status, 2);
        SetScreen(page);
        _playPage = page;
        RefreshPlaying();
    }

    /// <summary>Создаёт поле один раз. Дальше его клетки только перекрашиваются в RefreshPlaying.</summary>
    private Control MakePlayBoard(string title, bool target, Button[,] storage)
    {
        var panel = new Panel { Dock = DockStyle.Fill, BackColor = Color.FromArgb(29,42,60), Padding = new Padding(10) };
        var label = MakeLabel(title, 16); label.Location = new Point(8, 5); panel.Controls.Add(label);
        var grid = new DoubleBufferedTable { Location = new Point(8, 40), Width = 470, Height = 470, RowCount = 11, ColumnCount = 11, BackColor = Color.FromArgb(17,26,39), Padding = new Padding(2) };
        for (int i = 0; i < 11; i++) { grid.RowStyles.Add(new RowStyle(SizeType.Percent, 100f / 11)); grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f / 11)); }
        grid.Controls.Add(new Label { Text = "", Dock = DockStyle.Fill }, 0, 0);
        for (int i = 0; i < 10; i++)
        {
            grid.Controls.Add(new Label { Text = ((char)('А' + i)).ToString(), ForeColor = Color.White, TextAlign = ContentAlignment.MiddleCenter, Dock = DockStyle.Fill }, i + 1, 0);
            grid.Controls.Add(new Label { Text = (i + 1).ToString(), ForeColor = Color.White, TextAlign = ContentAlignment.MiddleCenter, Dock = DockStyle.Fill }, 0, i + 1);
        }
        for (int y = 0; y < 10; y++) for (int x = 0; x < 10; x++)
        {
            int cx = x, cy = y;
            var b = new Button
            {
                Dock = DockStyle.Fill, Margin = new Padding(1), FlatStyle = FlatStyle.Flat,
                BackColor = Color.White, UseVisualStyleBackColor = false, TabStop = false,
                Font = new Font("Segoe UI", 13, FontStyle.Bold)
            };
            b.FlatAppearance.BorderColor = Color.LightGray;
            if (target) b.Click += async (_, _) => await Fire(cx, cy);
            storage[x, y] = b;
            grid.Controls.Add(b, x + 1, y + 1);
        }
        panel.Controls.Add(grid);
        return panel;
    }

    /// <summary>Меняет вид клетки, только если её состояние действительно изменилось.</summary>
    private static void UpdatePlayCell(Button b, Cell cell, bool target, bool canShoot)
    {
        int key = (int)cell * 2 + (canShoot ? 1 : 0);
        if (b.Tag is int old && old == key) return;
        b.Tag = key;
        Color back = cell switch
        {
            Cell.Ship when !target => Color.LightSteelBlue,
            Cell.Hit => Color.LightCoral,
            Cell.Miss => Color.Gainsboro,
            _ => Color.White
        };
        b.Text = cell switch
        {
            Cell.Ship when !target => "■",
            Cell.Hit => "✕",
            Cell.Miss => "•",
            _ => ""
        };
        b.BackColor = back;
        b.FlatAppearance.MouseOverBackColor = canShoot ? Color.FromArgb(214, 232, 250) : back;
        b.FlatAppearance.MouseDownBackColor = canShoot ? Color.FromArgb(180, 210, 240) : back;
        b.Cursor = canShoot ? Cursors.Hand : Cursors.Default;
    }

    private async Task Fire(int x, int y)
    {
        if (!_myTurn || _waitingResult || _botThinking) return;
        if (_enemyView.Cells[x, y] != Cell.Empty) return;

        try
        {
            if (_online)
            {
                _waitingResult = true;
                await _connection!.SendAsync(new NetMessage { Type = "SHOT", X = x, Y = y }, _netCts!.Token);
                _status.Text = "Выстрел отправлен. Ожидание...";
                RefreshPlaying();
            }
            else if (_botMode)
            {
                var result = _botBoard.Shoot(x, y);
                var blocked = result == ShotResult.Sunk
                    ? _botBoard.GetBlockedAroundSunkShip(x, y).Select(point => new[] { point.X, point.Y })
                    : Enumerable.Empty<int[]>();
                _enemyView.RecordOpponentShot(x, y, result, blocked);

                if (_botBoard.AllShipsSunk)
                {
                    RefreshPlaying();
                    ShowEnd(true);
                    return;
                }

                // По правилам морского боя попадание сохраняет ход,
                // промах передаёт очередь компьютеру.
                if (result == ShotResult.Miss)
                {
                    _myTurn = false;
                    RefreshPlaying();
                    await BotTurn();
                }
                else
                {
                    RefreshPlaying();
                }
            }
        }
        catch (Exception ex)
        {
            _waitingResult = false;
            MessageBox.Show(ex.Message);
            RefreshPlaying();
        }
    }

    private async Task BotTurn()
    {
        if (!_botMode || _botThinking || _myTurn) return;
        _botThinking = true;

        try
        {
            await Task.Delay(450);
            while (!_myTurn && _botMode && !IsDisposed)
            {
                // На каждом ходе бот выбирает ещё не обстрелянную клетку.
                bool preferHit = _rng.Next(100) < _difficulty;
                var (x, y) = _myBoard.RandomUnshot(preferHit, _rng);
                var result = _myBoard.Shoot(x, y);

                // Обновляем поле сразу после каждого выстрела бота,
                // а не только после завершения всей серии попаданий.
                RefreshPlaying();

                if (_myBoard.AllShipsSunk)
                {
                    ShowEnd(false);
                    return;
                }

                if (result == ShotResult.Miss)
                {
                    _myTurn = true;
                    RefreshPlaying();
                    break;
                }

                // При попадании бот сохраняет ход и стреляет ещё раз.
                await Task.Delay(450);
            }
        }
        catch (Exception ex)
        {
            if (!IsDisposed) MessageBox.Show("Ошибка хода компьютера: " + ex.Message);
            _myTurn = true;
            RefreshPlaying();
        }
        finally
        {
            _botThinking = false;
        }
    }

    private void RefreshPlaying()
    {
        // Экран не пересоздаётся: обновляем текст статуса и цвета уже существующих клеток.
        if (_playPage == null || !ReferenceEquals(_screen, _playPage)) return;

        if (!_waitingResult)
        {
            string text = _myTurn ? "Ваш ход" : "Ход соперника";
            if (_status.Text != text) _status.Text = text;
        }

        var mine = _myBoard.Cells;
        var enemy = _enemyView.Cells;
        bool myMove = _myTurn && !_waitingResult && !_botThinking;
        for (int y = 0; y < 10; y++)
            for (int x = 0; x < 10; x++)
            {
                UpdatePlayCell(_playMyCells[x, y], mine[x, y], false, false);
                UpdatePlayCell(_playEnemyCells[x, y], enemy[x, y], true, myMove && enemy[x, y] == Cell.Empty);
            }
    }

    private void ShowEnd(bool won)
    {
        var p=CenterPanel();var f=new FlowLayoutPanel{FlowDirection=FlowDirection.TopDown,WrapContents=false,AutoSize=true};
        f.Controls.Add(MakeLabel(won?"ПОБЕДА!":"ПОРАЖЕНИЕ",30));
        if(_online)
        {
            var restart=MakeButton("Начать заново");
            restart.Click+=async(_,_)=>{await _connection!.SendAsync(new NetMessage{Type="RESTART"});_myBoard.Clear();_enemyView.Clear();_localReady=false;_remoteReady=false;ShowLobby();};
            f.Controls.Add(restart);
        }
        else
        {
            var restart=MakeButton("Начать заново с ботом");
            restart.Click+=(_,_)=>StartBotSetup();
            var difficulty=MakeButton("Поменять сложность");
            difficulty.Click+=(_,_)=>ShowDifficultyScreen();
            f.Controls.Add(restart);f.Controls.Add(difficulty);
        }
        p.Controls.Add(f);p.Resize+=(_,_)=>f.Location=new Point((p.Width-f.Width)/2,(p.Height-f.Height)/2);SetScreen(p);
    }

    private async Task CloseNetwork()
    {
        _netCts?.Cancel();_netCts?.Dispose();_netCts=null;
        if(_connection!=null){await _connection.DisposeAsync();_connection=null;}
        _online=false;
    }

    protected override async void OnFormClosing(FormClosingEventArgs e)
    {
        _lifetime.Cancel();
        await CloseNetwork();
        base.OnFormClosing(e);
    }
}