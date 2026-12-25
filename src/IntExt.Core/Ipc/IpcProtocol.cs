using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace IntExt.Core.Ipc;

/// <summary>Formato sulla named pipe: un messaggio JSON per riga, UTF-8.</summary>
public static class IpcProtocol
{
    /// <summary>Limite di sicurezza per una riga ricevuta, contro client malformati.</summary>
    public const int MaxMessageChars = 16 * 1024 * 1024;

    public static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() },
    };

    public static string Serialize<T>(T message) => JsonSerializer.Serialize(message, Json);

    public static T Deserialize<T>(string line) =>
        JsonSerializer.Deserialize<T>(line, Json) ?? throw new JsonException("Messaggio vuoto.");

    public static async Task WriteAsync<T>(StreamWriter writer, T message, CancellationToken ct)
    {
        await writer.WriteLineAsync(Serialize(message).AsMemory(), ct);
        await writer.FlushAsync(ct);
    }

    public static async Task<T?> ReadAsync<T>(IpcLineReader reader, CancellationToken ct) where T : class =>
        await reader.ReadLineAsync(ct) is { } line ? Deserialize<T>(line) : null;

    public static readonly Encoding Utf8 = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);
}

/// <summary>
/// Legge una riga alla volta e si ferma appena supera il limite: con StreamReader.ReadLineAsync una riga senza fine riempirebbe
/// la memoria del servizio prima di poterne controllare la lunghezza. Non chiude il flusso da cui legge.
/// </summary>
public sealed class IpcLineReader(Stream stream, int maxChars = IpcProtocol.MaxMessageChars) : IDisposable
{
    private readonly StreamReader _reader = new(stream, IpcProtocol.Utf8, leaveOpen: true);
    private readonly char[] _buffer = new char[4096];
    private int _start, _end;

    /// <summary>La riga successiva senza l'a capo; null se il flusso è finito.</summary>
    public async Task<string?> ReadLineAsync(CancellationToken ct)
    {
        var line = new StringBuilder();
        while (true)
        {
            if (_start == _end)
            {
                _start = 0;
                _end = 0;
                _end = await _reader.ReadAsync(_buffer.AsMemory(), ct);
                if (_end == 0) return line.Length == 0 ? null : line.ToString();
            }
            var newline = _buffer.AsSpan(_start, _end - _start).IndexOf('\n');
            var take = newline < 0 ? _end - _start : newline;
            if (line.Length + take > maxChars) throw new InvalidDataException("Messaggio troppo lungo.");
            line.Append(_buffer, _start, take);
            _start += newline < 0 ? take : take + 1;
            if (newline < 0) continue;
            if (line.Length > 0 && line[^1] == '\r') line.Length--;
            return line.ToString();
        }
    }

    public void Dispose() => _reader.Dispose();
}

/// <summary>Che cosa dire all'app quando una richiesta fallisce nel servizio.</summary>
public static class IpcErrors
{
    /// <summary>
    /// Gli errori previsti (di Windows o scritti per l'utente) arrivano con il loro testo; gli altri solo come tipo di errore,
    /// senza dettagli interni come percorsi o contenuti: quelli restano nel registro eventi.
    /// </summary>
    public static string ForClient(Exception ex) => ex is System.ComponentModel.Win32Exception or InvalidOperationException
        or System.Runtime.InteropServices.COMException
        ? ex.Message
        : $"Operazione non riuscita nel servizio ({ex.GetType().Name}). Il dettaglio è nel registro eventi di Windows.";
}
