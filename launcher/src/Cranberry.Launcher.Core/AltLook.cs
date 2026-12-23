using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using Microsoft.Win32.SafeHandles;

namespace Cranberry.Launcher.Core;

/// <summary>
/// Hold Alt and look around while the survivor stays as he is: a switch of the F8 menu, off at every start.
/// The August third-person controller keeps its own heading while Alt is held and leaves the body alone,
/// but it still hands that heading to the survivor as the direction he looks in; head, chest and weapon
/// follow it. The hand-over already has a "not for this controller" test on byte +0x88. Its displacement is
/// pointed at the controller's own "free look is active" byte (+0x256) instead, so nothing is handed over
/// while Alt is held. Letting go puts the camera back behind the body, as the game always did.
/// A second switch takes away the camera's free-look limit of 144 degrees to either side, to see the front
/// as well; it too is off at every start.
/// EXPERIMENTAL: the client checks this part of its own code and ends itself some minutes after it differs, so
/// neither switch is ever applied unless the player turns it on by hand in that session.
/// (+0x88 marks a controller that only watches somebody else; it is not used while playing.)
/// Only these two displacements change, in memory; the executable on disk is untouched.
/// </summary>
public static class AltLook
{
    public const long FunctionRva = 0xE43E60;
    public const int FunctionSize = 0x5EF, LimitIndex = 0x243, HandOverIndex = 0x513;
    public const string FunctionSha256 = "D9F5EC55BB543D17F327C81C24B28DBCA9DF8C533689016B6876F608148D20EC";
    private static ReadOnlySpan<byte> LimitOriginal => [0x91, 0x68, 0x31, 0x02];    // 2.513 at +0x315A938
    private static ReadOnlySpan<byte> LimitPatched => [0x85, 0x88, 0x2B, 0x02];     // 3.1415927 at +0x30FC92C
    private static ReadOnlySpan<byte> HandOverOriginal => [0x88, 0x00];
    private static ReadOnlySpan<byte> HandOverPatched => [0x56, 0x02];

    /// <summary>Which of the two changes are in; refuses any function that is not the reviewed one.</summary>
    public static (bool Still, bool AllRound) State(ReadOnlySpan<byte> function)
    {
        if (function.Length != FunctionSize) throw new InvalidDataException("Unrecognized August free-look function.");
        bool allRound = function.Slice(LimitIndex, 4).SequenceEqual(LimitPatched), still = function.Slice(HandOverIndex, 2).SequenceEqual(HandOverPatched);
        byte[] original = function.ToArray();
        if (allRound) LimitOriginal.CopyTo(original.AsSpan(LimitIndex));
        if (still) HandOverOriginal.CopyTo(original.AsSpan(HandOverIndex));
        if (Convert.ToHexString(SHA256.HashData(original)) != FunctionSha256)
            throw new InvalidDataException("The August free-look function differs; nothing changed.");
        return (still, allRound);
    }

    /// <summary>Set both through guarded writes; only what differs is written.</summary>
    public static void Set(bool still, bool allRound, Func<byte[]> read, Action<int, byte[]> write)
    {
        var now = State(read());
        if (now.AllRound != allRound) write(LimitIndex, (allRound ? LimitPatched : LimitOriginal).ToArray());
        if (now.Still != still) write(HandOverIndex, (still ? HandOverPatched : HandOverOriginal).ToArray());
        if (State(read()) != (still, allRound)) throw new IOException("The free-look switches could not be verified.");
    }

    /// <summary>Set both in the running game. Throws when this is not the reviewed August client.</summary>
    public static void Set(Process game, bool still, bool allRound)
    {
        if (!OperatingSystem.IsWindows()) throw new PlatformNotSupportedException();
        var module = game.MainModule ?? throw new InvalidOperationException("The game is not running.");
        using (var disk = File.OpenRead(module.FileName)) BinocularScopeFix.VerifyDisk(disk);
        long start = module.BaseAddress.ToInt64() + FunctionRva;
        using var process = OpenProcess(0x438, false, game.Id);     // query, read, write, VM operation
        if (process.IsInvalid || game.HasExited) throw new Win32Exception(Marshal.GetLastWin32Error());
        Set(still, allRound, () => Read(process, start, FunctionSize), (index, bytes) => Write(process, start + index, bytes));
    }

    private static byte[] Read(SafeProcessHandle process, long address, int size)
    {
        var bytes = new byte[size];
        if (!ReadProcessMemory(process, (nint)address, bytes, (nuint)size, out nuint read) || read != (nuint)size)
            throw new Win32Exception(Marshal.GetLastWin32Error());
        return bytes;
    }

    private static void Write(SafeProcessHandle process, long address, byte[] bytes)
    {
        nuint size = (nuint)bytes.Length;
        if (!VirtualProtectEx(process, (nint)address, size, 0x40, out uint protection)) throw new Win32Exception(Marshal.GetLastWin32Error());
        bool written = WriteProcessMemory(process, (nint)address, bytes, size, out nuint count) && count == size;
        int error = Marshal.GetLastWin32Error();
        bool restored = VirtualProtectEx(process, (nint)address, size, protection, out _);
        if (!FlushInstructionCache(process, (nint)address, size) || !restored || !written) throw new Win32Exception(error);
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern SafeProcessHandle OpenProcess(uint access, bool inherit, int pid);
    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool ReadProcessMemory(SafeProcessHandle process, nint address, [Out] byte[] bytes, nuint size, out nuint read);
    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool WriteProcessMemory(SafeProcessHandle process, nint address, byte[] bytes, nuint size, out nuint written);
    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool VirtualProtectEx(SafeProcessHandle process, nint address, nuint size, uint protect, out uint previous);
    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool FlushInstructionCache(SafeProcessHandle process, nint address, nuint size);
}
