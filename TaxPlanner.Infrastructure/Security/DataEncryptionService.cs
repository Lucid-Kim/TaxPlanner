using System.Security.Cryptography;
using System.Text;
using TaxPlanner.Core.Models;

namespace TaxPlanner.Infrastructure.Security;

public sealed class DataEncryptionService
{
    private static ReadOnlySpan<byte> Magic => "TXPLBK01"u8;
    private const int SaltSize = 16;
    private const int NonceSize = 12;
    private const int TagSize = 16;
    private const int HeaderSize = 8 + SaltSize + NonceSize;
    private const int Iterations = 600_000;
    public const int MaxPayloadBytes = 128 * 1024 * 1024;
    public const int MaxEnvelopeBytes = MaxPayloadBytes + HeaderSize + TagSize;

    public byte[] Encrypt(ReadOnlySpan<byte> payload, string password)
    {
        if (password.Length is < 12 or > 1024) { throw new TaxDataException("백업 비밀번호는 12~1,024자로 설정해 주세요."); }
        if (payload.Length is 0 or > MaxPayloadBytes) { throw new TaxDataException("백업 자료가 허용 크기를 벗어납니다."); }
        var output = new byte[HeaderSize + TagSize + payload.Length];
        Magic.CopyTo(output);
        RandomNumberGenerator.Fill(output.AsSpan(8, SaltSize + NonceSize));
        Span<byte> key = stackalloc byte[32];
        try
        {
            Derive(password, output.AsSpan(8, SaltSize), key);
            using var aes = new AesGcm(key, TagSize);
            aes.Encrypt(output.AsSpan(8 + SaltSize, NonceSize), payload,
                output.AsSpan(HeaderSize + TagSize), output.AsSpan(HeaderSize, TagSize), output.AsSpan(0, HeaderSize));
            return output;
        }
        finally { CryptographicOperations.ZeroMemory(key); }
    }

    public byte[] Decrypt(ReadOnlySpan<byte> envelope, string password)
    {
        if (password.Length is 0 or > 1024 || envelope.Length <= HeaderSize + TagSize
            || envelope.Length > MaxEnvelopeBytes || !envelope.StartsWith(Magic))
            throw new TaxDataException("지원되는 TaxPlanner 백업 파일과 비밀번호를 확인해 주세요.");

        var plaintext = new byte[envelope.Length - HeaderSize - TagSize];
        Span<byte> key = stackalloc byte[32];
        try
        {
            Derive(password, envelope.Slice(8, SaltSize), key);
            using var aes = new AesGcm(key, TagSize);
            aes.Decrypt(envelope.Slice(8 + SaltSize, NonceSize), envelope[(HeaderSize + TagSize)..],
                envelope.Slice(HeaderSize, TagSize), plaintext, envelope[..HeaderSize]);
            return plaintext;
        }
        catch (AuthenticationTagMismatchException)
        {
            CryptographicOperations.ZeroMemory(plaintext);
            throw new TaxDataException("비밀번호가 일치하지 않거나 백업 파일이 손상됐습니다.");
        }
        finally { CryptographicOperations.ZeroMemory(key); }
    }

    private static void Derive(string password, ReadOnlySpan<byte> salt, Span<byte> key)
    {
        var secret = Encoding.UTF8.GetBytes(password);
        try { Rfc2898DeriveBytes.Pbkdf2(secret, salt, key, Iterations, HashAlgorithmName.SHA256); }
        finally { CryptographicOperations.ZeroMemory(secret); }
    }
}
