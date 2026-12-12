#if APIXPRESS_BUNDLED_NATIVE_LIBRARIES
using System.ComponentModel;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;

namespace ApixPress.App.Helpers;

internal static class NativeLibraryBundle
{
    private const string ResourcePrefix = "ApixPress.Native.";
    private const uint LoadLibrarySearchDllLoadDir = 0x00000100;
    private const uint LoadLibrarySearchSystem32 = 0x00000800;

    internal static void Load()
    {
        var assembly = typeof(NativeLibraryBundle).Assembly;
        var resources = assembly.GetManifestResourceNames()
            .Where(name => name.StartsWith(ResourcePrefix, StringComparison.Ordinal))
            .Order(StringComparer.Ordinal)
            .ToArray();
        if (resources.Length != 4)
            throw new InvalidDataException("ApixPress 原生库资源不完整。");

        // 用整组内容区分不同发布版本，保留仍在运行的版本所需的文件。
        var bundleHash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(string.Join('\n', resources))));
        var cacheDirectory = Path.Combine(AppStoragePaths.DefaultApplicationDataDirectory, "native", bundleHash);
        Directory.CreateDirectory(cacheDirectory);

        var libraryPaths = resources.Select(resource => EnsureLibrary(assembly, resource, cacheDirectory)).ToArray();
        foreach (var path in libraryPaths)
        {
            // 先按绝对路径加载，原生调用随后可复用已加载模块。
            if (LoadLibraryEx(path, IntPtr.Zero, LoadLibrarySearchDllLoadDir | LoadLibrarySearchSystem32) == IntPtr.Zero)
            {
                throw new Win32Exception(Marshal.GetLastPInvokeError(),
                    $"无法加载原生库 {Path.GetFileName(path)}。");
            }
        }
    }

    private static string EnsureLibrary(Assembly assembly, string resource, string directory)
    {
        var hashSeparator = resource.LastIndexOf('.');
        var fileName = resource[ResourcePrefix.Length..hashSeparator];
        var hash = Convert.FromHexString(resource[(hashSeparator + 1)..]);
        var path = Path.Combine(directory, fileName);
        if (MatchesHash(path, hash))
            return path;

        var temporaryPath = Path.Combine(directory, $".{Guid.NewGuid():N}.tmp");
        try
        {
            using var source = assembly.GetManifestResourceStream(resource)
                ?? throw new InvalidDataException($"找不到原生库资源 {fileName}。");
            using (var destination = new FileStream(temporaryPath, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                source.CopyTo(destination);
            }

            try
            {
                File.Move(temporaryPath, path, overwrite: true);
            }
            catch (IOException) when (MatchesHash(path, hash))
            {
                // 另一个实例已写入相同内容，可能已持有该 DLL。
            }

            return path;
        }
        finally
        {
            File.Delete(temporaryPath);
        }
    }

    private static bool MatchesHash(string path, byte[] expectedHash)
    {
        try
        {
            using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
            return SHA256.HashData(file).AsSpan().SequenceEqual(expectedHash);
        }
        catch (FileNotFoundException)
        {
            return false;
        }
    }

    [DllImport("kernel32.dll", EntryPoint = "LoadLibraryExW", CharSet = CharSet.Unicode, ExactSpelling = true, SetLastError = true)]
    private static extern IntPtr LoadLibraryEx(string path, IntPtr file, uint flags);
}
#endif
