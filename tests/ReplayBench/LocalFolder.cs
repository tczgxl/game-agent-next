using System.IO;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace GameAgent.ReplayBench;

// One explicit local folder. No search, recursion, URI resolution or links.
internal sealed class LocalFolder : IDisposable
{
    private readonly List<SafeFileHandle> _parents = [];
    private readonly string _root;

    public LocalFolder(string path, bool create)
    {
        _root = path.Replace('/', '\\').TrimEnd('\\');
        if (_root.Length < 4 || !char.IsAsciiLetter(_root[0]) || _root[1..3] != ":\\" ||
            new DriveInfo(_root[..3]).DriveType is not (DriveType.Fixed or DriveType.Removable))
            throw new InvalidDataException("需要本地磁盘上文件夹的绝对路径。");
        try
        {
            string current = _root[..3];
            foreach (var part in _root[3..].Split('\\'))
            {
                ValidateName(part);
                current = Path.Combine(current, part);
                if (create && current == _root)
                {
                    if (Directory.Exists(current) || File.Exists(current))
                        throw new InvalidDataException("示例目录必须是新目录。");
                    Directory.CreateDirectory(current);
                }
                // Keep every directory open without delete sharing to prevent path replacement.
                _parents.Add(OpenChecked(current, directory: true));
            }
        }
        catch
        {
            Dispose();
            throw;
        }
    }

    public FileStream Read(string name)
    {
        ValidateName(name);
        var handle = OpenChecked(Path.Combine(_root, name), directory: false);
        var stream = new FileStream(handle, FileAccess.Read);
        if (stream.Length is > 0 and <= 32 * 1024 * 1024)
            return stream;
        stream.Dispose();
        throw new InvalidDataException("文件为空或超过 32 MiB。");
    }

    public FileStream Create(string name)
    {
        ValidateName(name);
        return new FileStream(Path.Combine(_root, name), FileMode.CreateNew, FileAccess.Write, FileShare.None);
    }

    private static void ValidateName(string name)
    {
        if (string.IsNullOrWhiteSpace(name) || name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 ||
            name.EndsWith('.') || name.EndsWith(' ') || Path.GetFileName(name) != name)
            throw new InvalidDataException("只允许同目录普通文件名。");
        string stem = name.Split('.')[0].TrimEnd().ToUpperInvariant();
        if (stem is "CON" or "PRN" or "AUX" or "NUL" or "CONIN$" or "CONOUT$" ||
            (stem.Length == 4 && stem[..3] is "COM" or "LPT" && "0123456789¹²³".Contains(stem[3])))
            throw new InvalidDataException("不能使用设备名。");
    }

    private static SafeFileHandle OpenChecked(string path, bool directory)
    {
        const uint openReparsePoint = 0x00200000, backupSemantics = 0x02000000, noRecall = 0x00100000;
        var handle = CreateFileW(path, directory ? 0x80u : 0x80000000u,
            directory ? FileShare.ReadWrite : FileShare.Read, 0, FileMode.Open,
            openReparsePoint | noRecall | (directory ? backupSemantics : 0), 0);
        if (handle.IsInvalid || !GetFileInformationByHandle(handle, out var info) ||
            (info.Attributes & (FileAttributes.ReparsePoint | FileAttributes.Offline | FileAttributes.Device)) != 0 ||
            info.Attributes.HasFlag(FileAttributes.Directory) != directory || (!directory && info.Links != 1))
        {
            handle.Dispose();
            throw new InvalidDataException("无法安全打开本地路径。请检查权限、链接和文件状态。");
        }
        return handle;
    }

    public void Dispose()
    {
        foreach (var handle in _parents)
            handle.Dispose();
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct FileInfoNative
    {
        public FileAttributes Attributes;
        public System.Runtime.InteropServices.ComTypes.FILETIME Created, Accessed, Written;
        public uint Volume, SizeHigh, SizeLow, Links, IndexHigh, IndexLow;
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern SafeFileHandle CreateFileW(string name, uint access, FileShare share, nint security,
        FileMode mode, uint flags, nint template);

    [DllImport("kernel32.dll")]
    private static extern bool GetFileInformationByHandle(SafeFileHandle handle, out FileInfoNative info);
}
