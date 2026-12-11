using ApixPress.App.Helpers;

namespace ApixPress.App.Tests.Helpers;

/// <summary>快照加密容器回路测试（CON-T145 §3/§5）：正确口令可还原原文与版本号；错误口令/损坏统一失败且不留明文半成品。</summary>
public sealed class SnapshotCryptoTests : IDisposable
{
    private readonly string _directory;

    public SnapshotCryptoTests()
    {
        _directory = Path.Combine(Path.GetTempPath(), "ApixPress.Tests", "crypto-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_directory);
    }

    public void Dispose()
    {
        try
        {
            Directory.Delete(_directory, recursive: true);
        }
        catch (IOException)
        {
        }
    }

    private string PathOf(string name) => Path.Combine(_directory, name);

    [Fact]
    public async Task EncryptDecrypt_Roundtrip_ShouldRestorePlaintextAndSchemaVersion()
    {
        // 跨两个 1MiB 块，覆盖分块边界
        var plaintext = new byte[1024 * 1024 * 2 + 777];
        Random.Shared.NextBytes(plaintext);
        File.WriteAllBytes(PathOf("plain.db"), plaintext);

        await SnapshotCrypto.EncryptAsync(PathOf("plain.db"), PathOf("box.ape"), "口令αβ", 10, CancellationToken.None);

        var version = await SnapshotCrypto.DecryptAsync(PathOf("box.ape"), PathOf("out.db"), "口令αβ", maxSchemaVersion: 10, CancellationToken.None);

        Assert.Equal(10, version);
        Assert.Equal(plaintext, File.ReadAllBytes(PathOf("out.db")));
    }

    [Fact]
    public async Task Decrypt_WrongKey_ShouldThrowUnifiedMessageAndLeaveNoPlaintext()
    {
        File.WriteAllBytes(PathOf("plain.db"), new byte[512]);
        await SnapshotCrypto.EncryptAsync(PathOf("plain.db"), PathOf("box.ape"), "right-key", 10, CancellationToken.None);

        var exception = await Assert.ThrowsAsync<SnapshotCryptoException>(
            () => SnapshotCrypto.DecryptAsync(PathOf("box.ape"), PathOf("out.db"), "wrong-key", 10, CancellationToken.None));

        Assert.Equal(SnapshotCrypto.CorruptedMessage, exception.Message);
        Assert.False(File.Exists(PathOf("out.db")));
    }

    [Fact]
    public async Task Decrypt_NewerSchemaVersionThanCurrent_ShouldRejectBeforeDecryption()
    {
        File.WriteAllBytes(PathOf("plain.db"), new byte[64]);
        await SnapshotCrypto.EncryptAsync(PathOf("plain.db"), PathOf("box.ape"), "key", 99, CancellationToken.None);

        var exception = await Assert.ThrowsAsync<SnapshotCryptoException>(
            () => SnapshotCrypto.DecryptAsync(PathOf("box.ape"), PathOf("out.db"), "key", maxSchemaVersion: 10, CancellationToken.None));

        Assert.Contains("请先升级应用", exception.Message);
        Assert.False(File.Exists(PathOf("out.db")));
    }

    [Fact]
    public async Task Decrypt_TamperedContainer_ShouldFailLikeWrongKey()
    {
        File.WriteAllBytes(PathOf("plain.db"), new byte[2048]);
        await SnapshotCrypto.EncryptAsync(PathOf("plain.db"), PathOf("box.ape"), "key", 10, CancellationToken.None);
        var bytes = File.ReadAllBytes(PathOf("box.ape"));
        bytes[^1] ^= 0xFF;
        File.WriteAllBytes(PathOf("box.ape"), bytes);

        await Assert.ThrowsAsync<SnapshotCryptoException>(
            () => SnapshotCrypto.DecryptAsync(PathOf("box.ape"), PathOf("out.db"), "key", 10, CancellationToken.None));

        Assert.False(File.Exists(PathOf("out.db")));
    }
}
