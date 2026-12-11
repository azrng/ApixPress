using System.Buffers.Binary;
using System.Security.Cryptography;

namespace ApixPress.App.Helpers;

/// <summary>
/// 快照加密容器读写（DES-T145 / CON-T145 §3）：PBKDF2-SHA256(600k) 派生数据密钥 +
/// 1 MiB 分块 AES-GCM 流式加解密。容器布局：
/// magic "AVXE"(4) | version(1) | salt(16，每文件随机) | 保留(3，置零) | schemaVersion(4，大端)，
/// 随后为分块区：每块独立 AES-GCM，块 = ciphertext || tag(16)，nonce = 8 字节文件级随机前缀 + 4 字节块序号大端。
/// 口令错误与文件损坏统一表现为首块/任一块认证失败，调用方不区分（隐私口径）。
/// </summary>
internal static class SnapshotCrypto
{
    private static readonly byte[] Magic = "AVXE"u8.ToArray();
    private const byte ContainerVersion = 1;
    private const int HeaderLength = 4 + 1 + 16 + 3 + 4;
    private const int NoncePrefixLength = 8;
    private const int BlockSize = 1024 * 1024;
    private const int TagSize = 16;
    private const int Pbkdf2Iterations = 600_000;
    private const int KeySize = 32;

    /// <summary>口令错误 / 容器损坏的统一消息（不区分具体原因）。</summary>
    public const string CorruptedMessage = "备份口令不正确或备份已损坏";

    /// <summary>加密明文文件到容器文件；salt 与 nonce 前缀每文件随机。</summary>
    public static async Task EncryptAsync(
        string plaintextPath,
        string containerPath,
        string backupKey,
        int schemaVersion,
        CancellationToken cancellationToken)
    {
        var salt = RandomNumberGenerator.GetBytes(16);
        // nonce 文件级前缀取盐前 8 字节：盐每文件随机且已存容器头，(密钥,nonce) 对全局唯一
        var key = DeriveKey(backupKey, salt);
        try
        {
            await using var input = File.OpenRead(plaintextPath);
            await using var output = File.Create(containerPath);
            WriteHeader(output, salt, schemaVersion);

            var plaintext = new byte[BlockSize];
            var ciphertext = new byte[BlockSize + TagSize];
            uint blockIndex = 0;
            while (true)
            {
                var read = await ReadFullAsync(input, plaintext, cancellationToken);
                if (read == 0)
                {
                    break;
                }

                var nonce = BuildNonce(salt, blockIndex);
                using var aes = new AesGcm(key, TagSize);
                aes.Encrypt(nonce, plaintext.AsSpan(0, read), ciphertext.AsSpan(0, read), ciphertext.AsSpan(read, TagSize));
                await output.WriteAsync(ciphertext.AsMemory(0, read + TagSize), cancellationToken);
                blockIndex++;
            }
        }
        finally
        {
            CryptographicOperations.ZeroMemory(key);
        }
    }

    /// <summary>
    /// 解密容器文件到明文文件。先读明文段校验 magic/版本与 schemaVersion 上限
    /// （<paramref name="maxSchemaVersion"/> 传 null 表示跳过版本比较，仅读版本号），
    /// 再逐块解密认证；任何失败抛 <see cref="SnapshotCryptoException"/>（统一消息），
    /// 失败时删除已写出的明文临时文件，不留半成品。
    /// </summary>
    public static async Task<int> DecryptAsync(
        string containerPath,
        string plaintextPath,
        string backupKey,
        int? maxSchemaVersion,
        CancellationToken cancellationToken)
    {
        try
        {
            byte[] salt;
            int schemaVersion;
            {
                using var headerStream = File.OpenRead(containerPath);
                var header = new byte[HeaderLength];
                if (await ReadFullAsync(headerStream, header, cancellationToken) != HeaderLength
                    || !header.AsSpan(0, 4).SequenceEqual(Magic)
                    || header[4] != ContainerVersion)
                {
                    throw new SnapshotCryptoException(CorruptedMessage);
                }

                salt = header[5..21];
                schemaVersion = BinaryPrimitives.ReadInt32BigEndian(header.AsSpan(24, 4));
            }

            if (maxSchemaVersion is int limit && schemaVersion > limit)
            {
                throw new SnapshotCryptoException(
                    $"快照来自更新版本的应用（数据版本 {schemaVersion} > 当前 {limit}），请先升级应用再拉取。");
            }

            var key = DeriveKey(backupKey, salt);
            try
            {
                await using var input = File.OpenRead(containerPath);
                input.Position = HeaderLength;
                await using var output = File.Create(plaintextPath);

                var ciphertext = new byte[BlockSize + TagSize];
                var plaintext = new byte[BlockSize];
                uint blockIndex = 0;
                while (true)
                {
                    var read = await ReadFullAsync(input, ciphertext, cancellationToken);
                    if (read == 0)
                    {
                        break;
                    }

                    if (read <= TagSize)
                    {
                        // 残块不足一个 GCM tag：必然截断，无需再认证
                        throw new SnapshotCryptoException(CorruptedMessage);
                    }

                    var plainLength = read - TagSize;
                    var nonce = BuildNonce(salt, blockIndex);
                    try
                    {
                        using var aes = new AesGcm(key, TagSize);
                        aes.Decrypt(nonce, ciphertext.AsSpan(0, plainLength), ciphertext.AsSpan(plainLength, TagSize), plaintext.AsSpan(0, plainLength));
                    }
                    catch (CryptographicException)
                    {
                        throw new SnapshotCryptoException(CorruptedMessage);
                    }

                    await output.WriteAsync(plaintext.AsMemory(0, plainLength), cancellationToken);
                    blockIndex++;
                }
            }
            finally
            {
                CryptographicOperations.ZeroMemory(key);
            }

            return schemaVersion;
        }
        catch (SnapshotCryptoException)
        {
            TryDelete(plaintextPath);
            throw;
        }
        catch (EndOfStreamException)
        {
            TryDelete(plaintextPath);
            throw new SnapshotCryptoException(CorruptedMessage);
        }
    }

    private static void WriteHeader(Stream output, byte[] salt, int schemaVersion)
    {
        var header = new byte[HeaderLength];
        Magic.CopyTo(header, 0);
        header[4] = ContainerVersion;
        salt.CopyTo(header, 5);
        BinaryPrimitives.WriteInt32BigEndian(header.AsSpan(24, 4), schemaVersion);
        output.Write(header);
    }

    private static byte[] DeriveKey(string backupKey, byte[] salt) =>
        Rfc2898DeriveBytes.Pbkdf2(
            System.Text.Encoding.UTF8.GetBytes(backupKey),
            salt,
            Pbkdf2Iterations,
            HashAlgorithmName.SHA256,
            KeySize);

    private static byte[] BuildNonce(byte[] prefix, uint blockIndex)
    {
        // CON-T145 §3：nonce = 文件级随机前缀 + 块序号大端（GCM 标准 12 字节：8 前缀 + 4 序号）
        var nonce = new byte[12];
        prefix.AsSpan(0, NoncePrefixLength).CopyTo(nonce);
        BinaryPrimitives.WriteUInt32BigEndian(nonce.AsSpan(NoncePrefixLength, 4), blockIndex);
        return nonce;
    }

    /// <summary>读满 buffer（或到文件尾返回实际读取数，对齐分块边界判断）。</summary>
    private static async Task<int> ReadFullAsync(Stream stream, Memory<byte> buffer, CancellationToken cancellationToken)
    {
        var total = 0;
        while (total < buffer.Length)
        {
            var read = await stream.ReadAsync(buffer[total..], cancellationToken);
            if (read == 0)
            {
                break;
            }

            total += read;
        }

        return total;
    }

    private static void TryDelete(string path)
    {
        try
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
        catch (IOException)
        {
        }
    }
}

/// <summary>加密容器读写的领域失败（口令/损坏/版本），消息可直接呈现给用户。</summary>
internal sealed class SnapshotCryptoException(string message) : Exception(message);
