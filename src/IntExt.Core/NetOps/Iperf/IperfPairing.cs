using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;

namespace IntExt.Core.NetOps.Iperf;

/// <summary>
/// Abbinamento tra due InteX con il codice di 6 cifre (1.2.8). Fino alla 1.2.7 il client firmava con il codice un testo scelto da
/// lui: chi vedeva passare quei byte poteva provare a casa sua il milione di codici possibili e trovarlo in un attimo. Ora:
///  1. i due PC concordano una chiave segreta usa e getta (ECDH su P-256): chi ascolta la rete non la può ricavare;
///  2. ognuno dimostra di conoscere il codice con una firma che dipende da quella chiave e da tutto ciò che si sono detti:
///     prima il client, poi chi riceve;
///  3. la firma richiede un calcolo lento (PBKDF2). Chi si fingesse «Ricevi test» avrebbe la firma del client e potrebbe provare
///     i codici su quella: con questo calcolo a un PC servono ore, mentre un codice vale pochi minuti. Con schede video potenti
///     resta possibile; il premio sarebbe solo poter fare un test di velocità.
/// Lo scambio avviene solo se il cookie comincia con <see cref="CookiePrefix"/>: iperf3 normale non se ne accorge.
/// </summary>
public static class IperfPairing
{
    /// <summary>Inizio del cookie di un InteX che ha un codice (lettere valide anche per iperf3).</summary>
    public const string CookiePrefix = "intexpair2";

    /// <summary>Risposta di chi riceve: «dimostra il codice» (numero che iperf3 non usa).</summary>
    public const sbyte PairState = 77;

    public static readonly TimeSpan Timeout = TimeSpan.FromSeconds(6);

    private const int Iterations = 600_000;
    private const int PublicKeySize = 64;
    private const int NonceSize = 16;
    private const int HelloSize = PublicKeySize + NonceSize;
    private const int ProofSize = 32;

    public static bool IsPairingCookie(ReadOnlySpan<byte> cookie) => cookie.StartsWith(Encoding.ASCII.GetBytes(CookiePrefix));

    /// <summary>Lato client, dopo aver ricevuto <see cref="PairState"/>.</summary>
    /// <exception cref="PairingRefusedException">L'altro PC ha rifiutato il codice.</exception>
    public static async Task ProveAsync(Socket s, byte[] cookie, string code, CancellationToken cancel = default)
    {
        using var key = ECDiffieHellman.Create(ECCurve.NamedCurves.nistP256);
        var theirs = new byte[HelloSize];
        await IperfClient.ReadExactlyAsync(s, theirs, Timeout, cancel);
        var mine = Hello(key);
        var secret = Secret(key, theirs, cookie, theirs, mine, code);
        await SendAsync(s, [.. mine, .. Proof(secret, "client")], cancel);
        var answer = new byte[1 + ProofSize];
        await IperfClient.ReadExactlyAsync(s, answer.AsMemory(0, 1), Timeout, cancel);
        if (unchecked((sbyte)answer[0]) != PairState) throw new PairingRefusedException();
        await IperfClient.ReadExactlyAsync(s, answer.AsMemory(1), Timeout, cancel);
        if (!CryptographicOperations.FixedTimeEquals(answer.AsSpan(1), Proof(secret, "server"))) throw new PairingRefusedException();
    }

    /// <summary>Lato «Ricevi test». True se il client ha dimostrato di conoscere il codice (e a lui si è risposto allo stesso modo).</summary>
    public static async Task<bool> VerifyAsync(Socket s, byte[] cookie, string code, CancellationToken cancel = default)
    {
        using var key = ECDiffieHellman.Create(ECCurve.NamedCurves.nistP256);
        var mine = Hello(key);
        await SendAsync(s, [unchecked((byte)PairState), .. mine], cancel);
        var answer = new byte[HelloSize + ProofSize];
        await IperfClient.ReadExactlyAsync(s, answer, Timeout, cancel);
        var theirs = answer[..HelloSize];
        byte[] secret;
        try
        {
            secret = Secret(key, theirs, cookie, mine, theirs, code);
        }
        catch (CryptographicException)
        {
            return false; // chiave non valida
        }
        if (!CryptographicOperations.FixedTimeEquals(answer.AsSpan(HelloSize), Proof(secret, "client"))) return false;
        await SendAsync(s, [unchecked((byte)PairState), .. Proof(secret, "server")], cancel);
        return true;
    }

    private static byte[] Hello(ECDiffieHellman key)
    {
        var q = key.ExportParameters(false).Q;
        return [.. q.X!, .. q.Y!, .. RandomNumberGenerator.GetBytes(NonceSize)];
    }

    /// <summary>Chiave comune legata al codice e a tutto lo scambio (cookie, chiave e numero casuale dei due PC).</summary>
    private static byte[] Secret(ECDiffieHellman key, byte[] peerHello, byte[] cookie, byte[] serverHello, byte[] clientHello, string code)
    {
        using var peer = ECDiffieHellman.Create(new ECParameters
        {
            Curve = ECCurve.NamedCurves.nistP256, // un punto fuori dalla curva viene rifiutato qui
            Q = new ECPoint { X = peerHello[..32], Y = peerHello[32..PublicKeySize] },
        });
        var shared = key.DeriveRawSecretAgreement(peer.PublicKey);
        var salt = SHA256.HashData([.. "intex-pair-2"u8, .. cookie, .. serverHello, .. clientHello, .. shared]);
        return Rfc2898DeriveBytes.Pbkdf2(Encoding.ASCII.GetBytes(IperfWire.NormalizeCode(code)), salt, Iterations, HashAlgorithmName.SHA256, 32);
    }

    private static byte[] Proof(byte[] secret, string role) => HMACSHA256.HashData(secret, Encoding.ASCII.GetBytes(role));

    private static async Task SendAsync(Socket s, byte[] data, CancellationToken cancel)
    {
        for (var sent = 0; sent < data.Length;) sent += await s.SendAsync(data.AsMemory(sent), SocketFlags.None, cancel);
    }
}

/// <summary>Codice sbagliato, oppure l'altro PC non è quello che mostra il codice.</summary>
public sealed class PairingRefusedException() : Exception(L.T("iperf-pairing.pairing-code-refused"));
