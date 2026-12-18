using System.Buffers.Binary;
using System.Text;

namespace VoiceBar;

/// <summary>Discord local IPC frame: [opcode:int32 LE][length:int32 LE][UTF-8 JSON].</summary>
public static class IpcFrame
{
    public const int Handshake = 0, Frame = 1, Close = 2, Ping = 3, Pong = 4;

    /// <summary>Upper limit for an incoming frame, so a broken pipe cannot make us allocate huge buffers.</summary>
    public const int MaxPayload = 4 * 1024 * 1024;

    public static byte[] Encode(int opcode, string json)
    {
        var body = Encoding.UTF8.GetBytes(json);
        var buffer = new byte[8 + body.Length];
        BinaryPrimitives.WriteInt32LittleEndian(buffer.AsSpan(0, 4), opcode);
        BinaryPrimitives.WriteInt32LittleEndian(buffer.AsSpan(4, 4), body.Length);
        body.CopyTo(buffer, 8);
        return buffer;
    }

    public static async Task<(int Opcode, string Json)> ReadAsync(Stream stream, CancellationToken ct)
    {
        var header = new byte[8];
        await stream.ReadExactlyAsync(header, ct).ConfigureAwait(false);
        int opcode = BinaryPrimitives.ReadInt32LittleEndian(header.AsSpan(0, 4));
        int length = BinaryPrimitives.ReadInt32LittleEndian(header.AsSpan(4, 4));
        if (length < 0 || length > MaxPayload)
            throw new InvalidDataException($"Invalid frame length {length}");
        var body = new byte[length];
        await stream.ReadExactlyAsync(body, ct).ConfigureAwait(false);
        return (opcode, Encoding.UTF8.GetString(body));
    }
}
