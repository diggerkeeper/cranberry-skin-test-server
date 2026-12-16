using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace Cranberry.Launcher;

/// <summary>
/// "Keep me signed in on this PC": the server's device token (never the password), encrypted with
/// Windows DPAPI for the current Windows user and kept next to the launcher settings. It is tied to
/// the server URL, so another server never receives it.
/// </summary>
internal static class RememberedSignIn
{
    private sealed record Stored(string Server, string Name, string Token);
    private static readonly byte[] Entropy = Encoding.UTF8.GetBytes("Cranberry.Launcher.RememberedSignIn.v1");

    internal static string PathFor(string settingsPath) => settingsPath + ".signin";

    internal static (string Name, string Token)? Load(string settingsPath, string server)
    {
        try
        {
            string path = PathFor(settingsPath);
            if (!File.Exists(path)) return null;
            var stored = JsonSerializer.Deserialize<Stored>(Unprotect(File.ReadAllBytes(path)));
            if (stored is null || !SameServer(stored.Server, server) || stored.Token.Length != 64) return null;
            return (stored.Name, stored.Token);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or CryptographicException or UriFormatException)
        { return null; }
    }

    internal static void Save(string settingsPath, string server, string name, string token)
    {
        string path = PathFor(settingsPath);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        string temporary = path + ".tmp";
        File.WriteAllBytes(temporary, Protect(JsonSerializer.SerializeToUtf8Bytes(new Stored(server, name, token))));
        File.Move(temporary, path, true);
    }

    internal static void Clear(string settingsPath)
    {
        try { File.Delete(PathFor(settingsPath)); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }

    private static bool SameServer(string a, string b) =>
        Uri.Compare(new Uri(a), new Uri(b), UriComponents.SchemeAndServer, UriFormat.Unescaped, StringComparison.OrdinalIgnoreCase) == 0;

    private static byte[] Protect(byte[] data) => Crypt(data, protect: true);
    private static byte[] Unprotect(byte[] data) => Crypt(data, protect: false);

    private static byte[] Crypt(byte[] data, bool protect)
    {
        var input = Blob.Of(data); var entropy = Blob.Of(Entropy); var output = default(Blob);
        try
        {
            bool ok = protect
                ? CryptProtectData(ref input, null, ref entropy, 0, 0, UiForbidden, ref output)
                : CryptUnprotectData(ref input, 0, ref entropy, 0, 0, UiForbidden, ref output);
            if (!ok) throw new CryptographicException(Marshal.GetLastPInvokeError());
            var result = new byte[output.Size];
            Marshal.Copy(output.Data, result, 0, output.Size);
            return result;
        }
        finally
        {
            input.Free(); entropy.Free();
            if (output.Data != 0) LocalFree(output.Data);
        }
    }

    private const int UiForbidden = 0x1;

    [StructLayout(LayoutKind.Sequential)]
    private struct Blob
    {
        public int Size;
        public nint Data;
        public static Blob Of(byte[] bytes)
        {
            var blob = new Blob { Size = bytes.Length, Data = Marshal.AllocHGlobal(Math.Max(1, bytes.Length)) };
            Marshal.Copy(bytes, 0, blob.Data, bytes.Length);
            return blob;
        }
        public void Free() { if (Data != 0) { Marshal.FreeHGlobal(Data); Data = 0; } }
    }

    [DllImport("crypt32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern bool CryptProtectData(ref Blob dataIn, string? description, ref Blob entropy,
        nint reserved, nint prompt, int flags, ref Blob dataOut);

    [DllImport("crypt32.dll", SetLastError = true)]
    private static extern bool CryptUnprotectData(ref Blob dataIn, nint description, ref Blob entropy,
        nint reserved, nint prompt, int flags, ref Blob dataOut);

    [DllImport("kernel32.dll")]
    private static extern nint LocalFree(nint memory);
}
