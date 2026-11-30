using System.IO;
using System.Runtime.InteropServices;
using System.Text;

namespace ChmYeJiang.Services;

/// <summary>读写工作区里的文本文件，尽量保持原编码（UTF-8 / UTF-8 BOM / UTF-16 / GBK）。</summary>
public static class TextFile
{
    public sealed record Loaded(string Text, TextEncodingKind Kind, string EncodingName);

    public enum TextEncodingKind { Utf8, Utf8Bom, Utf16Le, Utf16Be, Gbk }

    private static Encoding? _gbk;
    private static bool _gbkFailed;

    /// <summary>GBK(936)：优先用 CodePages 提供程序，失败则退回 Win32 API。</summary>
    private static Encoding GbkOrLatin1
    {
        get
        {
            if (_gbk is not null) return _gbk;
            if (_gbkFailed) return Encoding.Latin1;
            try
            {
                Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
                _gbk = Encoding.GetEncoding(936);
            }
            catch
            {
                _gbkFailed = true;
                return Encoding.Latin1;
            }
            return _gbk;
        }
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    private static extern int MultiByteToWideChar(uint codePage, uint flags,
        byte[] bytes, int cbBytes, [Out] char[]? chars, int cchChars);

    /// <summary>直接用 Win32 解码 GBK，绕开 .NET 的代码页依赖。</summary>
    private static string DecodeGbkNative(byte[] bytes)
    {
        const uint CP_ACP = 0, CP_GBK = 936;
        try
        {
            if (bytes.Length == 0) return "";
            var need = MultiByteToWideChar(CP_GBK, 0, bytes, bytes.Length, null, 0);
            if (need <= 0) return GbkOrLatin1.GetString(bytes);
            var chars = new char[need];
            var got = MultiByteToWideChar(CP_GBK, 0, bytes, bytes.Length, chars, need);
            return got <= 0 ? GbkOrLatin1.GetString(bytes) : new string(chars, 0, got);
        }
        catch
        {
            return GbkOrLatin1.GetString(bytes);
        }
    }

    public static Loaded Read(string path)
    {
        var bytes = File.ReadAllBytes(path);

        if (bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF)
            return new Loaded(Encoding.UTF8.GetString(bytes, 3, bytes.Length - 3),
                TextEncodingKind.Utf8Bom, "UTF-8 BOM");

        if (bytes.Length >= 2 && bytes[0] == 0xFF && bytes[1] == 0xFE)
            return new Loaded(Encoding.Unicode.GetString(bytes, 2, bytes.Length - 2),
                TextEncodingKind.Utf16Le, "UTF-16 LE");

        if (bytes.Length >= 2 && bytes[0] == 0xFE && bytes[1] == 0xFF)
            return new Loaded(Encoding.BigEndianUnicode.GetString(bytes, 2, bytes.Length - 2),
                TextEncodingKind.Utf16Be, "UTF-16 BE");

        try
        {
            var strict = new UTF8Encoding(false, throwOnInvalidBytes: true);
            return new Loaded(strict.GetString(bytes), TextEncodingKind.Utf8, "UTF-8");
        }
        catch (DecoderFallbackException)
        {
            return new Loaded(DecodeGbkNative(bytes), TextEncodingKind.Gbk, "GBK");
        }
    }

    public static void Write(string path, string text, TextEncodingKind kind)
    {
        switch (kind)
        {
            case TextEncodingKind.Utf8Bom:
                File.WriteAllText(path, text, new UTF8Encoding(true));
                break;
            case TextEncodingKind.Utf16Le:
                File.WriteAllText(path, text, Encoding.Unicode);
                break;
            case TextEncodingKind.Utf16Be:
                File.WriteAllText(path, text, Encoding.BigEndianUnicode);
                break;
            case TextEncodingKind.Gbk:
                File.WriteAllBytes(path, EncodeGbk(text));
                break;
            default:
                File.WriteAllText(path, text, new UTF8Encoding(false));
                break;
        }
    }

    private static byte[] EncodeGbk(string text)
    {
        try
        {
            var enc = GbkOrLatin1;
            if (!ReferenceEquals(enc, Encoding.Latin1))
                return enc.GetBytes(text);
        }
        catch { }
        return Encoding.Latin1.GetBytes(text);
    }
}
