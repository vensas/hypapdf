using System.Buffers.Binary;
using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using System.Text;

namespace Hypapdf.Security;

/// <summary>The standard security handler: RC4 (40 to 128 bit), AES-128 and AES-256 (revisions 2 to 6).</summary>
internal sealed class SecurityHandler
{
    private static readonly byte[] Padding =
    [
        0x28, 0xBF, 0x4E, 0x5E, 0x4E, 0x75, 0x8A, 0x41, 0x64, 0x00, 0x4E, 0x56, 0xFF, 0xFA, 0x01, 0x08,
        0x2E, 0x2E, 0x00, 0xB6, 0xD0, 0x68, 0x3E, 0x80, 0x2F, 0x0C, 0xA9, 0xFE, 0x64, 0x53, 0x69, 0x7A,
    ];

    private readonly byte[] _key;
    private readonly CryptMethod _stringMethod;
    private readonly CryptMethod _streamMethod;
    private readonly CryptMethod _embeddedFileMethod;
    private readonly bool _embeddedFilesLocked;
    private readonly Dictionary<string, CryptMethod> _filters;
    private readonly bool _encryptMetadata;

    private SecurityHandler(byte[] key, CryptMethod stringMethod, CryptMethod streamMethod, CryptMethod embeddedFileMethod, bool embeddedFilesLocked, Dictionary<string, CryptMethod> filters, bool encryptMetadata, int permissions)
    {
        _key = key;
        _stringMethod = stringMethod;
        _streamMethod = streamMethod;
        _embeddedFileMethod = embeddedFileMethod;
        _embeddedFilesLocked = embeddedFilesLocked;
        _filters = filters;
        _encryptMetadata = encryptMetadata;
        Permissions = permissions;
    }

    internal enum CryptMethod
    {
        None,
        Rc4,
        Aes128,
        Aes256,
    }

    public int Permissions { get; }

    public static SecurityHandler Create(PdfDictionary encrypt, byte[] id, string? password)
    {
        var filter = encrypt.GetName(PdfName.Filter);
        if (filter is not null && filter.Value != "Standard")
        {
            throw new PdfEncryptedException($"The document is encrypted with the '{filter.Value}' security handler; only the standard (password) handler is supported.");
        }

        var v = (int)encrypt.GetInteger(PdfName.V, 0);
        var r = (int)encrypt.GetInteger(PdfName.R, 2);
        var lengthBits = (int)encrypt.GetInteger(PdfName.Length, 40);
        var o = (encrypt.Get(PdfName.O) as PdfString)?.Bytes ?? [];
        var u = (encrypt.Get(PdfName.U) as PdfString)?.Bytes ?? [];
        var p = (int)encrypt.GetInteger(PdfName.P, 0);
        var encryptMetadata = encrypt.GetBoolean("EncryptMetadata", true);

        var filters = new Dictionary<string, CryptMethod>(StringComparer.Ordinal);
        var stringMethod = CryptMethod.Rc4;
        var streamMethod = CryptMethod.Rc4;
        if (v >= 4)
        {
            var cf = encrypt.GetDictionary(PdfName.CF);
            if (cf is not null)
            {
                foreach (var (name, _) in cf)
                {
                    var entry = cf.GetDictionary(name.Value);
                    var cfm = entry?.GetName(PdfName.CFM);
                    var method = cfm?.Value switch
                    {
                        "V2" => CryptMethod.Rc4,
                        "AESV2" => CryptMethod.Aes128,
                        "AESV3" => CryptMethod.Aes256,
                        _ => CryptMethod.None,
                    };
                    filters[name.Value] = method;
                    if (method == CryptMethod.Rc4 && entry!.Get(PdfName.Length) is { IsNumber: true } len)
                    {
                        var bits = (int)len.NumberValue;
                        lengthBits = bits <= 16 ? bits * 8 : bits;
                    }
                }
            }

            stringMethod = Lookup(filters, encrypt.GetName(PdfName.StrF));
            streamMethod = Lookup(filters, encrypt.GetName(PdfName.StmF));
        }

        var effName = v >= 4 ? encrypt.Get("EFF") as PdfName : null;
        byte[]? key;
        if (r >= 5)
        {
            var ue = (encrypt.Get(PdfName.UE) as PdfString)?.Bytes ?? [];
            var oe = (encrypt.Get(PdfName.OE) as PdfString)?.Bytes ?? [];
            key = AuthenticateV5(password ?? string.Empty, r, o, u, oe, ue);
            if (stringMethod == CryptMethod.Rc4 && v >= 5)
            {
                stringMethod = CryptMethod.Aes256;
                streamMethod = CryptMethod.Aes256;
            }
        }
        else
        {
            var keyLength = r == 2 ? 5 : Math.Clamp(lengthBits / 8, 5, 16);
            key = AuthenticateLegacy(password ?? string.Empty, r, keyLength, o, u, p, id, encryptMetadata);
        }

        var embeddedFileMethod = effName is null ? streamMethod : Lookup(filters, effName);
        var embeddedFilesLocked = false;
        if (key is null && stringMethod == CryptMethod.None && streamMethod == CryptMethod.None && v >= 4)
        {
            key = [];
            embeddedFilesLocked = embeddedFileMethod != CryptMethod.None;
        }

        if (key is null)
        {
            throw new PdfEncryptedException(password is null
                ? "The document is encrypted and needs a password (PdfReadOptions.Password)."
                : "The password is not correct for this document.");
        }

        return new SecurityHandler(key, stringMethod, streamMethod, embeddedFileMethod, embeddedFilesLocked, filters, encryptMetadata, p);
    }

    public byte[] DecryptString(byte[] data, int objectNumber, int generation) =>
        Decrypt(data, objectNumber, generation, _stringMethod);

    public byte[] DecryptStream(ReadOnlySpan<byte> data, int objectNumber, int generation, PdfName? cryptFilter, bool isMetadata, bool isEmbeddedFile = false)
    {
        if (isMetadata && !_encryptMetadata)
        {
            return data.ToArray();
        }

        var method = cryptFilter is not null ? Lookup(_filters, cryptFilter) : isEmbeddedFile ? _embeddedFileMethod : _streamMethod;
        if (isEmbeddedFile && _embeddedFilesLocked && method != CryptMethod.None)
        {
            throw new PdfEncryptedException("The embedded files are encrypted and need a password (PdfReadOptions.Password).");
        }

        return Decrypt(data, objectNumber, generation, method);
    }

    /// <summary>Decrypts a stream with the default stream method into a rented buffer; false if that is not possible.</summary>
    public bool TryDecryptStreamPooled(ReadOnlySpan<byte> data, int objectNumber, int generation, out byte[] rented, out int length)
    {
        rented = [];
        length = 0;
        if (_key.Length == 0)
        {
            return false;
        }

        switch (_streamMethod)
        {
            case CryptMethod.Rc4:
                rented = System.Buffers.ArrayPool<byte>.Shared.Rent(Math.Max(1, data.Length));
                Rc4.Apply(ObjectKey(objectNumber, generation, aes: false), data, rented);
                length = data.Length;
                return true;
            case CryptMethod.Aes128:
            case CryptMethod.Aes256:
                if (data.Length < 32 || data.Length % 16 != 0)
                {
                    return false;
                }

                var key = _streamMethod == CryptMethod.Aes256 ? _key : ObjectKey(objectNumber, generation, aes: true);
                return TryAesDecryptPooled(key, data, out rented, out length);
            default:
                return false;
        }
    }

    /// <summary>Kept out of the RC4 paths so that compiling them does not load the platform cryptography.</summary>
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static bool TryAesDecryptPooled(byte[] key, ReadOnlySpan<byte> data, out byte[] rented, out int length)
    {
        rented = System.Buffers.ArrayPool<byte>.Shared.Rent(data.Length);
        using (var aes = Aes.Create())
        {
            aes.Key = key;
            try
            {
                if (aes.TryDecryptCbc(data[16..], data[..16], rented, out length, PaddingMode.PKCS7))
                {
                    return true;
                }
            }
            catch (CryptographicException)
            {
            }

            if (aes.TryDecryptCbc(data[16..], data[..16], rented, out length, PaddingMode.None))
            {
                return true;
            }
        }

        System.Buffers.ArrayPool<byte>.Shared.Return(rented);
        rented = [];
        return false;
    }

    private static CryptMethod Lookup(Dictionary<string, CryptMethod> filters, PdfName? name)
    {
        if (name is null || name.Value == "Identity")
        {
            return CryptMethod.None;
        }

        return filters.TryGetValue(name.Value, out var method) ? method : CryptMethod.None;
    }

    private byte[] Decrypt(ReadOnlySpan<byte> data, int objectNumber, int generation, CryptMethod method)
    {
        if (_key.Length == 0)
        {
            return data.ToArray();
        }

        switch (method)
        {
            case CryptMethod.None:
                return data.ToArray();
            case CryptMethod.Aes256:
                return AesDecrypt(_key, data);
            default:
                var objectKey = ObjectKey(objectNumber, generation, method == CryptMethod.Aes128);
                return method == CryptMethod.Rc4 ? Rc4.Apply(objectKey, data) : AesDecrypt(objectKey, data);
        }
    }

    private byte[] ObjectKey(int objectNumber, int generation, bool aes)
    {
        Span<byte> input = stackalloc byte[_key.Length + 9];
        _key.CopyTo(input);
        var n = _key.Length;
        input[n++] = (byte)objectNumber;
        input[n++] = (byte)(objectNumber >> 8);
        input[n++] = (byte)(objectNumber >> 16);
        input[n++] = (byte)generation;
        input[n++] = (byte)(generation >> 8);
        if (aes)
        {
            "sAlT"u8.CopyTo(input[n..]);
            n += 4;
        }

        Span<byte> hash = stackalloc byte[16];
        Md5.HashData(input[..n], hash);
        return hash[..Math.Min(_key.Length + 5, 16)].ToArray();
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static byte[] AesDecrypt(byte[] key, ReadOnlySpan<byte> data)
    {
        if (data.Length < 32 || data.Length % 16 != 0)
        {
            return data.Length <= 16 ? [] : DecryptUnaligned(key, data);
        }

        using var aes = Aes.Create();
        aes.Key = key;
        var iv = data[..16];
        try
        {
            return aes.DecryptCbc(data[16..], iv, PaddingMode.PKCS7);
        }
        catch (CryptographicException)
        {
            return aes.DecryptCbc(data[16..], iv, PaddingMode.None);
        }
    }

    private static byte[] DecryptUnaligned(byte[] key, ReadOnlySpan<byte> data)
    {
        var length = (data.Length - 16) / 16 * 16;
        if (length == 0)
        {
            return [];
        }

        using var aes = Aes.Create();
        aes.Key = key;
        return aes.DecryptCbc(data.Slice(16, length), data[..16], PaddingMode.None);
    }

    private static byte[] PadPassword(string password)
    {
        var bytes = Encoding.Latin1.GetBytes(password);
        var padded = new byte[32];
        var n = Math.Min(32, bytes.Length);
        bytes.AsSpan(0, n).CopyTo(padded);
        Padding.AsSpan(0, 32 - n).CopyTo(padded.AsSpan(n));
        return padded;
    }

    private static byte[]? AuthenticateLegacy(string password, int r, int keyLength, byte[] o, byte[] u, int p, byte[] id, bool encryptMetadata)
    {
        var key = ComputeLegacyKey(PadPassword(password), r, keyLength, o, p, id, encryptMetadata);
        if (CheckUserKey(key, r, u, id))
        {
            return key;
        }

        if (r >= 4 && !encryptMetadata)
        {
            key = ComputeLegacyKey(PadPassword(password), r, keyLength, o, p, id, encryptMetadata: true);
            if (CheckUserKey(key, r, u, id))
            {
                return key;
            }
        }

        var ownerKey = OwnerRc4Key(PadPassword(password), r, keyLength);
        byte[] userPassword;
        if (r == 2)
        {
            userPassword = Rc4.Apply(ownerKey, o);
        }
        else
        {
            userPassword = o.ToArray();
            var k = new byte[ownerKey.Length];
            for (var i = 19; i >= 0; i--)
            {
                for (var j = 0; j < k.Length; j++)
                {
                    k[j] = (byte)(ownerKey[j] ^ i);
                }

                userPassword = Rc4.Apply(k, userPassword);
            }
        }

        var padded = new byte[32];
        userPassword.AsSpan(0, Math.Min(32, userPassword.Length)).CopyTo(padded);
        key = ComputeLegacyKey(padded, r, keyLength, o, p, id, encryptMetadata);
        return CheckUserKey(key, r, u, id) ? key : null;
    }

    private static byte[] OwnerRc4Key(byte[] paddedOwner, int r, int keyLength)
    {
        var hash = Md5.HashData(paddedOwner);
        if (r >= 3)
        {
            for (var i = 0; i < 50; i++)
            {
                hash = Md5.HashData(hash);
            }
        }

        return hash[..keyLength];
    }

    private static byte[] ComputeLegacyKey(byte[] paddedPassword, int r, int keyLength, byte[] o, int p, byte[] id, bool encryptMetadata)
    {
        var owner = o.AsSpan(0, Math.Min(32, o.Length));
        var noMetadata = r >= 4 && !encryptMetadata;
        var input = new byte[paddedPassword.Length + owner.Length + 4 + id.Length + (noMetadata ? 4 : 0)];
        var at = 0;
        paddedPassword.CopyTo(input, at);
        at += paddedPassword.Length;
        owner.CopyTo(input.AsSpan(at));
        at += owner.Length;
        BinaryPrimitives.WriteInt32LittleEndian(input.AsSpan(at), p);
        at += 4;
        id.CopyTo(input, at);
        at += id.Length;
        if (noMetadata)
        {
            input.AsSpan(at, 4).Fill(0xFF);
        }

        var hash = Md5.HashData(input);
        if (r >= 3)
        {
            for (var i = 0; i < 50; i++)
            {
                hash = Md5.HashData(hash.AsSpan(0, keyLength));
            }
        }

        return hash[..keyLength];
    }

    private static bool CheckUserKey(byte[] key, int r, byte[] u, byte[] id)
    {
        if (r == 2)
        {
            var expected = Rc4.Apply(key, Padding);
            return u.Length >= 32 && expected.AsSpan().SequenceEqual(u.AsSpan(0, 32));
        }

        var value = Rc4.Apply(key, Md5.HashData([.. Padding, .. id]));
        var k = new byte[key.Length];
        for (var i = 1; i <= 19; i++)
        {
            for (var j = 0; j < k.Length; j++)
            {
                k[j] = (byte)(key[j] ^ i);
            }

            value = Rc4.Apply(k, value);
        }

        return u.Length >= 16 && value.AsSpan(0, 16).SequenceEqual(u.AsSpan(0, 16));
    }

    private static byte[]? AuthenticateV5(string password, int r, byte[] o, byte[] u, byte[] oe, byte[] ue)
    {
        if (o.Length < 48 || u.Length < 48)
        {
            return null;
        }

        var pwd = Encoding.UTF8.GetBytes(password);
        if (pwd.Length > 127)
        {
            pwd = pwd[..127];
        }

        var u48 = u.AsSpan(0, 48).ToArray();
        if (Hash2B(pwd, o.AsSpan(32, 8), u48, r).AsSpan().SequenceEqual(o.AsSpan(0, 32)) && oe.Length >= 32)
        {
            return AesNoPadding(Hash2B(pwd, o.AsSpan(40, 8), u48, r), oe.AsSpan(0, 32));
        }

        if (Hash2B(pwd, u.AsSpan(32, 8), [], r).AsSpan().SequenceEqual(u.AsSpan(0, 32)) && ue.Length >= 32)
        {
            return AesNoPadding(Hash2B(pwd, u.AsSpan(40, 8), [], r), ue.AsSpan(0, 32));
        }

        return null;
    }

    private static byte[] AesNoPadding(byte[] key, ReadOnlySpan<byte> data)
    {
        using var aes = Aes.Create();
        aes.Key = key;
        return aes.DecryptCbc(data, new byte[16], PaddingMode.None);
    }

    private static byte[] Hash2B(byte[] password, ReadOnlySpan<byte> salt, byte[] userData, int r)
    {
        var input = new byte[password.Length + salt.Length + userData.Length];
        password.CopyTo(input, 0);
        salt.CopyTo(input.AsSpan(password.Length));
        userData.CopyTo(input, password.Length + salt.Length);
        var k = SHA256.HashData(input);
        if (r == 5)
        {
            return k;
        }

        using var aes = Aes.Create();
        for (var round = 0; ; round++)
        {
            var blockLength = password.Length + k.Length + userData.Length;
            var k1 = new byte[blockLength * 64];
            for (var i = 0; i < 64; i++)
            {
                var at = i * blockLength;
                password.CopyTo(k1, at);
                k.CopyTo(k1, at + password.Length);
                userData.CopyTo(k1, at + password.Length + k.Length);
            }

            aes.Key = k.AsSpan(0, 16).ToArray();
            var e = aes.EncryptCbc(k1, k.AsSpan(16, 16), PaddingMode.None);
            var sum = 0;
            for (var i = 0; i < 16; i++)
            {
                sum += e[i];
            }

            k = (sum % 3) switch
            {
                0 => SHA256.HashData(e),
                1 => SHA384.HashData(e),
                _ => SHA512.HashData(e),
            };
            if (round >= 63 && e[^1] <= round - 31)
            {
                break;
            }
        }

        return k[..32];
    }
}

internal static class Rc4
{
    public static byte[] Apply(ReadOnlySpan<byte> key, ReadOnlySpan<byte> data)
    {
        var output = new byte[data.Length];
        Apply(key, data, output);
        return output;
    }

    public static void Apply(ReadOnlySpan<byte> key, ReadOnlySpan<byte> data, Span<byte> output)
    {
        Span<byte> s = stackalloc byte[256];
        for (var i = 0; i < 256; i++)
        {
            s[i] = (byte)i;
        }

        for (int i = 0, j = 0; i < 256; i++)
        {
            j = (j + s[i] + key[i % key.Length]) & 0xFF;
            (s[i], s[j]) = (s[j], s[i]);
        }

        for (int n = 0, i = 0, j = 0; n < data.Length; n++)
        {
            i = (i + 1) & 0xFF;
            j = (j + s[i]) & 0xFF;
            (s[i], s[j]) = (s[j], s[i]);
            output[n] = (byte)(data[n] ^ s[(s[i] + s[j]) & 0xFF]);
        }

    }
}
