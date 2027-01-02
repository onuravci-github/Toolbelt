using System.Buffers.Binary;
using System.Numerics;
using System.Security.Cryptography;
using System.Text;

namespace Toolbelt;

/// <summary>
/// Seals what goes between this computer and the phone while the phone uses the computer. The page is plain http (a home network has no
/// certificates), where browsers offer no cryptography of their own, so both sides do it themselves: ChaCha20 (RFC 8439) and
/// HMAC-SHA256 over the sealed bytes. The secret is in the QR code, behind the # that browsers never send. Every connection
/// gets keys of its own, and each message its own number: nothing can be read, changed, repeated or left out on the way.
/// </summary>
internal sealed class RemoteSeal
{
    public const int Nonce = 16, Tag = 16;
    readonly byte[] _outKey, _outMac, _inKey, _inMac;
    ulong _out, _in;

    public RemoteSeal(byte[] secret, byte[] computer, byte[] phone, bool isComputer)
    {
        byte[] Key(string name) { byte[] all = [.. Encoding.ASCII.GetBytes(name), .. computer, .. phone]; return HMACSHA256.HashData(secret, all); }
        byte[] ck = Key("computer key"), cm = Key("computer mac"), pk = Key("phone key"), pm = Key("phone mac");
        (_outKey, _outMac, _inKey, _inMac) = isComputer ? (ck, cm, pk, pm) : (pk, pm, ck, cm);
    }

    public byte[] Close(ReadOnlySpan<byte> plain)
    {
        var o = new byte[plain.Length + Tag];
        ChaCha(_outKey, _out, plain, o);
        Mac(_outMac, _out++, o.AsSpan(0, plain.Length), o.AsSpan(plain.Length));
        return o;
    }

    /// <summary>null = not from the phone that has the code, or not the message that comes next.</summary>
    public byte[] Open(ReadOnlySpan<byte> closed)
    {
        if (closed.Length < Tag) return null;
        var body = closed[..^Tag];
        Span<byte> tag = stackalloc byte[Tag];
        Mac(_inMac, _in, body, tag);
        if (!CryptographicOperations.FixedTimeEquals(tag, closed[^Tag..])) return null;
        var o = new byte[body.Length];
        ChaCha(_inKey, _in++, body, o);
        return o;
    }

    static void Mac(byte[] key, ulong number, ReadOnlySpan<byte> body, Span<byte> tag)
    {
        using var h = IncrementalHash.CreateHMAC(HashAlgorithmName.SHA256, key);
        Span<byte> n = stackalloc byte[8], all = stackalloc byte[32];
        BinaryPrimitives.WriteUInt64LittleEndian(n, number);
        h.AppendData(n);
        h.AppendData(body);
        h.GetHashAndReset(all);
        all[..tag.Length].CopyTo(tag);
    }

    static void ChaCha(byte[] key, ulong number, ReadOnlySpan<byte> from, Span<byte> to)
    {
        Span<byte> nonce = stackalloc byte[12];
        nonce.Clear();
        BinaryPrimitives.WriteUInt64LittleEndian(nonce[4..], number);
        ChaCha(key, nonce, 0, from, to);
    }

    internal static void ChaCha(ReadOnlySpan<byte> key, ReadOnlySpan<byte> nonce, uint counter, ReadOnlySpan<byte> from, Span<byte> to)
    {
        Span<uint> s = stackalloc uint[16], x = stackalloc uint[16];
        (s[0], s[1], s[2], s[3]) = (0x61707865, 0x3320646e, 0x79622d32, 0x6b206574);
        for (int i = 0; i < 8; i++) s[4 + i] = BinaryPrimitives.ReadUInt32LittleEndian(key[(i * 4)..]);
        s[12] = counter;
        for (int i = 0; i < 3; i++) s[13 + i] = BinaryPrimitives.ReadUInt32LittleEndian(nonce[(i * 4)..]);
        Span<byte> block = stackalloc byte[64];
        for (int at = 0; at < from.Length; at += 64, s[12]++)
        {
            s.CopyTo(x);
            for (int r = 0; r < 10; r++)
            {
                Quarter(ref x[0], ref x[4], ref x[8], ref x[12]); Quarter(ref x[1], ref x[5], ref x[9], ref x[13]);
                Quarter(ref x[2], ref x[6], ref x[10], ref x[14]); Quarter(ref x[3], ref x[7], ref x[11], ref x[15]);
                Quarter(ref x[0], ref x[5], ref x[10], ref x[15]); Quarter(ref x[1], ref x[6], ref x[11], ref x[12]);
                Quarter(ref x[2], ref x[7], ref x[8], ref x[13]); Quarter(ref x[3], ref x[4], ref x[9], ref x[14]);
            }
            for (int i = 0; i < 16; i++) BinaryPrimitives.WriteUInt32LittleEndian(block[(i * 4)..], x[i] + s[i]);
            int n = Math.Min(64, from.Length - at);
            for (int i = 0; i < n; i++) to[at + i] = (byte)(from[at + i] ^ block[i]);
        }
    }

    static void Quarter(ref uint a, ref uint b, ref uint c, ref uint d)
    {
        a += b; d = BitOperations.RotateLeft(d ^ a, 16);
        c += d; b = BitOperations.RotateLeft(b ^ c, 12);
        a += b; d = BitOperations.RotateLeft(d ^ a, 8);
        c += d; b = BitOperations.RotateLeft(b ^ c, 7);
    }
}
