using System.IO;
using System.Security.Cryptography;
using System.Text;

namespace FlowZip.Services;

/// <summary>
/// Picocrypt-inspired AES-256-GCM authenticated single-file vault (.fze) + DoD 5220.22-M secure file shredder.
/// FZE2 uses 1MB streaming chunks with per-chunk derived nonces (constant ~3MB RAM even for 20GB+ files)
/// while remaining 100% backward-compatible with legacy FZE1 files.
/// </summary>
public static class SecurityFileService
{
    private static readonly byte[] MagicV1 = Encoding.ASCII.GetBytes("FZE1");
    private static readonly byte[] MagicV2 = Encoding.ASCII.GetBytes("FZE2");
    private const int ChunkSize = 1024 * 1024; // 1 MB streaming chunks

    public static string EncryptFile(string inputPath, string password, CancellationToken ct = default)
    {
        var fi = new FileInfo(inputPath);
        FlowScheduler.EnsureEnoughDiskSpace(inputPath, fi.Length + 65536);

        byte[] salt = RandomNumberGenerator.GetBytes(16);
        byte[] baseNonce = RandomNumberGenerator.GetBytes(12);
        byte[] key = DeriveKey(password, salt);
        byte[] nameBytes = Encoding.UTF8.GetBytes(Path.GetFileName(inputPath));

        string outPath = inputPath + ".fze";
        FlowScheduler.AtomicWriteFile(outPath, tmpPath =>
        {
            using var aes = new AesGcm(key);
            using var src = new FileStream(inputPath, FileMode.Open, FileAccess.Read, FileShare.Read, 65536);
            using var dst = new FileStream(tmpPath, FileMode.Create, FileAccess.Write, FileShare.None, 65536);

            // Header: [4B MagicV2][16B salt][12B baseNonce][4B chunkSize][2B nameLen][encryptedName][16B nameTag]
            dst.Write(MagicV2);
            dst.Write(salt);
            dst.Write(baseNonce);
            dst.Write(BitConverter.GetBytes(ChunkSize));
            dst.Write(BitConverter.GetBytes((ushort)nameBytes.Length));

            byte[] encName = new byte[nameBytes.Length];
            byte[] nameTag = new byte[16];
            aes.Encrypt(DeriveChunkNonce(baseNonce, 0), nameBytes, encName, nameTag);
            dst.Write(encName);
            dst.Write(nameTag);

            byte[] plainBuf = new byte[ChunkSize];
            byte[] cipherBuf = new byte[ChunkSize];
            byte[] tagBuf = new byte[16];
            ulong chunkIdx = 1;

            int read;
            while ((read = src.Read(plainBuf, 0, ChunkSize)) > 0)
            {
                ct.ThrowIfCancellationRequested();
                var nonce = DeriveChunkNonce(baseNonce, chunkIdx++);
                aes.Encrypt(nonce, plainBuf.AsSpan(0, read), cipherBuf.AsSpan(0, read), tagBuf);
                dst.Write(BitConverter.GetBytes(read));
                dst.Write(tagBuf);
                dst.Write(cipherBuf, 0, read);
            }
        });

        return outPath;
    }

    public static string DecryptFile(string fzePath, string password, string? outputDir = null, CancellationToken ct = default)
    {
        using var src = new FileStream(fzePath, FileMode.Open, FileAccess.Read, FileShare.Read, 65536);
        byte[] magic = new byte[4];
        if (src.Read(magic, 0, 4) < 4)
            throw new InvalidDataException("不是有效的顺压加密文件 (.fze)。");

        if (magic.AsSpan().SequenceEqual(MagicV1))
        {
            src.Dispose();
            return DecryptLegacyV1(fzePath, password, outputDir);
        }
        if (!magic.AsSpan().SequenceEqual(MagicV2))
            throw new InvalidDataException("不是有效的顺压加密文件 (.fze)。");

        byte[] salt = ReadExact(src, 16);
        byte[] baseNonce = ReadExact(src, 12);
        int maxChunk = BitConverter.ToInt32(ReadExact(src, 4), 0);
        if (maxChunk <= 0 || maxChunk > 16 * 1024 * 1024)
            throw new InvalidDataException("加密文件头损坏。");

        ushort nameLen = BitConverter.ToUInt16(ReadExact(src, 2), 0);
        byte[] encName = ReadExact(src, nameLen);
        byte[] nameTag = ReadExact(src, 16);

        byte[] key = DeriveKey(password, salt);
        using var aes = new AesGcm(key);
        byte[] plainName = new byte[nameLen];
        try
        {
            aes.Decrypt(DeriveChunkNonce(baseNonce, 0), encName, nameTag, plainName);
        }
        catch (CryptographicException)
        {
            throw new UnauthorizedAccessException("密码错误或文件已被篡改！");
        }

        string origName = Path.GetFileName(Encoding.UTF8.GetString(plainName));
        string destDir = outputDir ?? Path.GetDirectoryName(fzePath) ?? Environment.CurrentDirectory;
        string outPath = Path.Combine(destDir, origName);
        if (File.Exists(outPath))
            outPath = Path.Combine(destDir, $"{Path.GetFileNameWithoutExtension(origName)}_decrypted{Path.GetExtension(origName)}");

        FlowScheduler.EnsureEnoughDiskSpace(outPath, src.Length);
        FlowScheduler.AtomicWriteFile(outPath, tmpPath =>
        {
            using var dst = new FileStream(tmpPath, FileMode.Create, FileAccess.Write, FileShare.None, 65536);
            byte[] lenBytes = new byte[4];
            byte[] tagBuf = new byte[16];
            byte[] cipherBuf = new byte[maxChunk];
            byte[] plainBuf = new byte[maxChunk];
            ulong chunkIdx = 1;

            while (true)
            {
                ct.ThrowIfCancellationRequested();
                int got = src.Read(lenBytes, 0, 4);
                if (got == 0) break;
                if (got < 4) throw new InvalidDataException("加密数据被截断。");

                int chunkLen = BitConverter.ToInt32(lenBytes, 0);
                if (chunkLen <= 0 || chunkLen > maxChunk) throw new InvalidDataException("加密块长度异常。");

                ReadExactInto(src, tagBuf, 16);
                ReadExactInto(src, cipherBuf, chunkLen);
                try
                {
                    aes.Decrypt(DeriveChunkNonce(baseNonce, chunkIdx++), cipherBuf.AsSpan(0, chunkLen), tagBuf, plainBuf.AsSpan(0, chunkLen));
                }
                catch (CryptographicException)
                {
                    throw new UnauthorizedAccessException("密码错误或文件内容已被篡改！");
                }
                dst.Write(plainBuf, 0, chunkLen);
            }
        });

        return outPath;
    }

    private static string DecryptLegacyV1(string fzePath, string password, string? outputDir)
    {
        byte[] all = File.ReadAllBytes(fzePath);
        if (all.Length < 4 + 16 + 12 + 16 + 2)
            throw new InvalidDataException("不是有效的顺压加密文件 (.fze)。");

        byte[] salt = all[4..20];
        byte[] nonce = all[20..32];
        byte[] tag = all[32..48];
        byte[] cipher = all[48..];

        byte[] key = DeriveKey(password, salt);
        byte[] payload = new byte[cipher.Length];
        try
        {
            using var aes = new AesGcm(key);
            aes.Decrypt(nonce, cipher, tag, payload);
        }
        catch (CryptographicException)
        {
            throw new UnauthorizedAccessException("密码错误或文件已被篡改！");
        }

        ushort nameLen = BitConverter.ToUInt16(payload, 0);
        string origName = Path.GetFileName(Encoding.UTF8.GetString(payload, 2, nameLen));
        string destDir = outputDir ?? Path.GetDirectoryName(fzePath) ?? Environment.CurrentDirectory;
        string outPath = Path.Combine(destDir, origName);
        if (File.Exists(outPath))
            outPath = Path.Combine(destDir, $"{Path.GetFileNameWithoutExtension(origName)}_decrypted{Path.GetExtension(origName)}");

        FlowScheduler.AtomicWriteFile(outPath, tmpPath =>
        {
            using var fs = File.Create(tmpPath);
            fs.Write(payload, 2 + nameLen, payload.Length - 2 - nameLen);
        });
        return outPath;
    }

    private static byte[] DeriveChunkNonce(byte[] baseNonce, ulong chunkIndex)
    {
        byte[] nonce = new byte[12];
        Buffer.BlockCopy(baseNonce, 0, nonce, 0, 12);
        byte[] idxBytes = BitConverter.GetBytes(chunkIndex);
        for (int i = 0; i < 8; i++)
            nonce[4 + i] ^= idxBytes[i];
        return nonce;
    }

    private static byte[] ReadExact(Stream s, int count)
    {
        byte[] buf = new byte[count];
        ReadExactInto(s, buf, count);
        return buf;
    }

    private static void ReadExactInto(Stream s, byte[] buf, int count)
    {
        int offset = 0;
        while (offset < count)
        {
            int n = s.Read(buf, offset, count - offset);
            if (n <= 0) throw new InvalidDataException("加密文件不完整。");
            offset += n;
        }
    }

    private static byte[] DeriveKey(string password, byte[] salt)
    {
        using var kdf = new Rfc2898DeriveBytes(password, salt, 100_000, HashAlgorithmName.SHA256);
        return kdf.GetBytes(32); // 256-bit key
    }

    /// <summary>
    /// Overwrites file bytes with random data / zeros (DoD style), renames randomly, then permanently deletes.
    /// </summary>
    public static void ShredFile(string filePath, int passes = 3)
    {
        if (!File.Exists(filePath)) return;

        File.SetAttributes(filePath, FileAttributes.Normal);
        long len = new FileInfo(filePath).Length;
        byte[] buffer = new byte[65536];

        using (var fs = new FileStream(filePath, FileMode.Open, FileAccess.Write, FileShare.None))
        {
            for (int pass = 0; pass < passes; pass++)
            {
                fs.Position = 0;
                long remaining = len;
                while (remaining > 0)
                {
                    int chunk = (int)Math.Min(buffer.Length, remaining);
                    if (pass == 1)
                        Array.Clear(buffer, 0, chunk);
                    else
                        RandomNumberGenerator.Fill(buffer.AsSpan(0, chunk));

                    fs.Write(buffer, 0, chunk);
                    remaining -= chunk;
                }
                fs.Flush(true);
            }
        }

        string dir = Path.GetDirectoryName(filePath) ?? Environment.CurrentDirectory;
        string randomName = Path.Combine(dir, Guid.NewGuid().ToString("N") + ".tmp");
        File.Move(filePath, randomName);
        File.Delete(randomName);
    }
}
