using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace SessionTree
{
    sealed class LargeFile
    {
        public string Path;
        public long Bytes;
    }

    // Measure confirmed workspaces and attachments, never external links.
    sealed class DiskUsage
    {
        public long Logical, Allocated;
        public int Files;
        public bool Partial;
        public DateTime Measured;
        public readonly List<LargeFile> Largest = new List<LargeFile>(5);
        public readonly Dictionary<string, long> FolderBytes = new Dictionary<string, long>(Paths.Compare);

        [StructLayout(LayoutKind.Sequential)]
        struct StandardInfo
        {
            public long AllocationSize, EndOfFile;
            public uint NumberOfLinks;
            public byte DeletePending, Directory;
        }
        [StructLayout(LayoutKind.Sequential)]
        struct FileId
        {
            public ulong Volume, Low, High;
        }
        [StructLayout(LayoutKind.Sequential)]
        struct CompressionInfo
        {
            public long CompressedFileSize;
            public ushort Format;
            public byte UnitShift, ChunkShift, ClusterShift, Reserved1, Reserved2, Reserved3;
        }

        [DllImport("kernel32.dll", CharSet=CharSet.Unicode, SetLastError=true)]
        static extern SafeFileHandle CreateFile(string name, uint access, uint share, IntPtr security,
                                                uint creation, uint flags, IntPtr template);
        [DllImport("kernel32.dll", SetLastError=true)]
        static extern bool GetFileInformationByHandleEx(SafeFileHandle handle, int kind, out StandardInfo value, int size);
        [DllImport("kernel32.dll", SetLastError=true)]
        static extern bool GetFileInformationByHandleEx(SafeFileHandle handle, int kind, out FileId value, int size);
        [DllImport("kernel32.dll", SetLastError=true)]
        static extern bool GetFileInformationByHandleEx(SafeFileHandle handle, int kind, out CompressionInfo value, int size);
        static readonly int StandardSize = Marshal.SizeOf(typeof(StandardInfo));
        static readonly int IdSize = Marshal.SizeOf(typeof(FileId));
        static readonly int CompressionSize = Marshal.SizeOf(typeof(CompressionInfo));

        public static DiskUsage Measure(Locations loc, Session session, IEnumerable<string> previous = null)
        {
            var result = new DiskUsage();
            var links = new HashSet<FileId>();
            if (loc.Workspace(session.Root)) result.MeasureRoot(session.Root, links);
            if (previous != null)
                foreach (var path in previous.Where(loc.Workspace)) result.MeasureRoot(path, links);
            foreach (var pair in loc.Attachments(session)) result.MeasureRoot(pair.Key, links);
            result.Measured = DateTime.UtcNow;
            return result;
        }

        void MeasureRoot(string path, HashSet<FileId> links)
        {
            long before = Allocated;
            Visit(path, links, 0);
            FolderBytes[path] = Allocated - before;
        }
        void Visit(string path, HashSet<FileId> links, int depth)
        {
            try
            {
                if (depth == 0)
                {
                    // Attachment roots are optional. A denied directory, however,
                    // should never be described as an empty one.
                    try { File.GetAttributes(path); }
                    catch (FileNotFoundException) { return; }
                    catch (DirectoryNotFoundException) { return; }
                    if (!Paths.PlainChain(path)) { Partial = true; return; }
                }
                if (depth > 192) { Partial = true; return; }
                foreach (var item in new DirectoryInfo(path).EnumerateFileSystemInfos())
                {
                    var flags = item.Attributes;
                    if ((flags & FileAttributes.ReparsePoint) != 0) continue;
                    if ((flags & FileAttributes.Directory) != 0) Visit(item.FullName, links, depth + 1);
                    else Record(item.FullName, flags, links);
                }
            }
            catch (IOException) { Partial = true; }
            catch (UnauthorizedAccessException) { Partial = true; }
            catch (System.Security.SecurityException) { Partial = true; }
        }

        void Record(string path, FileAttributes attributes, HashSet<FileId> links)
        {
            // FILE_READ_ATTRIBUTES, full sharing, OPEN_EXISTING, OPEN_REPARSE_POINT.
            // No file contents are opened for reading.
            using (var file = CreateFile(@"\\?\" + path, 0x80, 7, IntPtr.Zero, 3, 0x00200000, IntPtr.Zero))
            {
                const int FileStandardInfo = 1, FileCompressionInfo = 8, FileIdInfo = 18;
                StandardInfo info;
                if (file.IsInvalid || !GetFileInformationByHandleEx(file, FileStandardInfo, out info, StandardSize)
                    || info.Directory != 0 || info.DeletePending != 0)
                {
                    Partial = true;
                    return;
                }
                if (info.NumberOfLinks > 1)
                {
                    FileId key;
                    if (!GetFileInformationByHandleEx(file, FileIdInfo, out key, IdSize)) { Partial = true; return; }
                    if (!links.Add(key)) return;
                }
                long allocated = info.AllocationSize;
                if ((attributes & (FileAttributes.Compressed | FileAttributes.SparseFile)) != 0)
                {
                    CompressionInfo compression;
                    if (GetFileInformationByHandleEx(file, FileCompressionInfo, out compression, CompressionSize))
                        allocated = compression.CompressedFileSize;
                    else { allocated = 0; Partial = true; }
                }
                Files++;
                Allocated += allocated;
                long bytes = info.EndOfFile;
                Logical += bytes;
                if (Largest.Count == 5 && bytes < Largest[4].Bytes) return;
                int pos = 0;
                while (pos < Largest.Count && (Largest[pos].Bytes > bytes ||
                       (Largest[pos].Bytes == bytes && String.CompareOrdinal(Largest[pos].Path, path) < 0))) pos++;
                if (pos >= 5) return;
                if (Largest.Count == 5) Largest.RemoveAt(4);
                Largest.Insert(pos, new LargeFile { Path = path, Bytes = bytes });
            }
        }
    }
}
