// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32.SafeHandles;

namespace IncrementalBuild;

// Read the kernel queue at the request boundary. An asynchronous callback could
// still be waiting on the thread pool when a client requests a build after saving.
internal sealed class DirectoryJournal : IDisposable
{
    private const uint Modify = 0x02, Attributes = 0x04, CloseWrite = 0x08;
    private const uint MoveFrom = 0x40, MoveTo = 0x80, Create = 0x100, Delete = 0x200;
    private const uint DeleteSelf = 0x400, MoveSelf = 0x800, Unmount = 0x2000;
    private const uint Overflow = 0x4000, Ignored = 0x8000, DirectoryEvent = 0x40000000;
    private const uint WatchMask = Modify | Attributes | CloseWrite | MoveFrom | MoveTo | Create | Delete | DeleteSelf | MoveSelf;
    private const int NonBlocking = 0x800, CloseOnExec = 0x80000;

    private readonly Dictionary<int, string> _directories = [];
    private readonly byte[] _buffer = new byte[65536];
    private readonly SafeFileHandle _handle = new(inotify_init1(NonBlocking | CloseOnExec), ownsHandle: true);

    [DllImport("libc", SetLastError = true)]
    private static extern int inotify_init1(int flags);

    [DllImport("libc", SetLastError = true)]
    private static extern int inotify_add_watch(SafeFileHandle fd, [MarshalAs(UnmanagedType.LPUTF8Str)] string path, uint mask);

    [DllImport("libc", SetLastError = true)]
    private static extern nint read(SafeFileHandle fd, [Out] byte[] buffer, nuint count);

    public bool Watch(string directory)
    {
        if (_handle.IsInvalid)
        {
            return false;
        }
        int id = inotify_add_watch(_handle, directory, WatchMask);
        return id >= 0 && _directories.TryAdd(id, directory);
    }

    public bool Drain(HashSet<string> paths)
    {
        while (true)
        {
            int count = (int)read(_handle, _buffer, (nuint)_buffer.Length);
            if (count < 0)
            {
                return Marshal.GetLastPInvokeError() == 11; // EAGAIN: queue exhausted
            }
            if (count == 0)
            {
                return false;
            }

            // struct inotify_event: wd, mask, cookie, padded name length, name.
            for (int offset = 0; offset < count;)
            {
                int id = BitConverter.ToInt32(_buffer, offset);
                uint mask = BitConverter.ToUInt32(_buffer, offset + 4);
                int length = BitConverter.ToInt32(_buffer, offset + 12);
                if ((mask & (DirectoryEvent | DeleteSelf | MoveSelf | Unmount | Overflow | Ignored)) != 0 ||
                    length == 0 || !_directories.TryGetValue(id, out string? folder))
                {
                    return false;
                }

                var bytes = _buffer.AsSpan(offset + 16, length);
                string name = Encoding.UTF8.GetString(bytes[..bytes.IndexOf((byte)0)]);
                if (name.Contains('\uFFFD'))
                {
                    return false;
                }
                paths.Add(Path.Combine(folder, name));
                offset += 16 + length;
            }
        }
    }

    public void Dispose() => _handle.Dispose();
}
