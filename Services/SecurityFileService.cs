using System.IO;
using System.Security.Cryptography;
using System.Text;

namespace FlowZip.Services;

/// <summary>
/// Picocrypt-inspired AES-256-GCM authenticated single-file vault (.fze) + DoD 5220.22-M secure file shredder.
/// </summary>
public static class SecurityFileService
{
    private static readonly byte[] MagicHeader = Encoding.ASCII.GetBytes("FZE1");

    public static string EncryptFile(string inputPath, string password)
    {
        byte[] plainBytes = File.ReadAllBytes(inputPath);
        byte[] nameBytes = Encoding.UTF8.GetBytes(Path.GetFileName(inputPath));

        // Pack: [2-byte nameLen][nameBytes][plainBytes]
        byte[] payload = new byte[2 + nameBytes.Length + plainBytes.Length];
        BitConverter.GetBytes((ushort)nameBytes.Length).CopyTo(payload, 0);
        Buffer.BlockCopy(nameBytes, 0, payload, 2, nameBytes.Length);
        Buffer.BlockCopy(plainBytes, 0, payload, 2 + nameBytes.Length, plainBytes.Length);

        byte[] salt = RandomNumberGenerator.GetBytes(16);
        byte[] nonce = RandomNumberGenerator.GetBytes(12);
        byte[] key = DeriveKey(password, salt);
        byte[] cipher = new byte[payload.Length];
        byte[] tag = new byte[16];

        using (var aes = new AesGcm(key))
            aes.Encrypt(nonce, payload, cipher, tag);

        string outPath = inputPath + ".fze";
        using var fs = File.Create(outPath);
        fs.Write(MagicHeader);
        fs.Write(salt);
        fs.Write(nonce);
        fs.Write(tag);
        fs.Write(cipher);
        return outPath;
    }

    public static string DecryptFile(string fzePath, string password, string? outputDir = null)
    {
        byte[] all = File.ReadAllBytes(fzePath);
        if (all.Length < 4 + 16 + 12 + 16 + 2 || !all.AsSpan(0, 4).SequenceEqual(MagicHeader))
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
        string origName = Encoding.UTF8.GetString(payload, 2, nameLen);
        string destDir = outputDir ?? Path.GetDirectoryName(fzePath) ?? Environment.CurrentDirectory;
        string outPath = Path.Combine(destDir, origName);
        if (File.Exists(outPath))
            outPath = Path.Combine(destDir, $"{Path.GetFileNameWithoutExtension(origName)}_decrypted{Path.GetExtension(origName)}");

        using var fs = File.Create(outPath);
        fs.Write(payload, 2 + nameLen, payload.Length - 2 - nameLen);
        return outPath;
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
