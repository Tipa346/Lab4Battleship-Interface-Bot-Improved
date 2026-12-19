using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;

namespace Lab4Battleship.Network;

public sealed class NetMessage
{
    public string Type { get; set; } = "";
    public string Name { get; set; } = "";
    public string Text { get; set; } = "";
    public int X { get; set; }
    public int Y { get; set; }
    public string Result { get; set; } = "";
    public List<int[]> Blocked { get; set; } = new();
    public bool Ready { get; set; }
    public bool First { get; set; }
}

public sealed class Connection : IAsyncDisposable
{
    private TcpClient? _client;
    private TcpListener? _listener;
    private StreamReader? _reader;
    private StreamWriter? _writer;
    private readonly SemaphoreSlim _sendLock = new(1, 1);
    public async Task HostAsync(int port, CancellationToken token)
    {
        _listener = new TcpListener(IPAddress.Any, port);
        _listener.Start();
        try { _client = await _listener.AcceptTcpClientAsync(token); }
        finally { _listener.Stop(); _listener = null; }
        Init();
    }
    public async Task ConnectAsync(string host, int port, CancellationToken token)
    {
        _client = new TcpClient();
        await _client.ConnectAsync(host, port, token);
        Init();
    }
    private void Init()
    {
        var stream = _client!.GetStream();
        _reader = new StreamReader(stream, new UTF8Encoding(false));
        _writer = new StreamWriter(stream, new UTF8Encoding(false)) { AutoFlush = true };
    }
    public async Task SendAsync(NetMessage message, CancellationToken token = default)
    {
        if (_writer == null) throw new IOException("Нет подключения.");
        await _sendLock.WaitAsync(token);
        try { await _writer.WriteLineAsync(JsonSerializer.Serialize(message).AsMemory(), token); }
        finally { _sendLock.Release(); }
    }
    public async Task<NetMessage> ReceiveAsync(CancellationToken token)
    {
        if (_reader == null) throw new IOException("Нет подключения.");
        string? line = await _reader.ReadLineAsync(token);
        if (line == null) throw new IOException("Соперник отключился.");
        return JsonSerializer.Deserialize<NetMessage>(line) ?? throw new IOException("Некорректный пакет.");
    }
    public async ValueTask DisposeAsync()
    {
        _client?.Close(); _listener?.Stop(); _sendLock.Dispose();
        await Task.CompletedTask;
    }
}