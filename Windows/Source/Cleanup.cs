using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace SessionTree
{
    static class FolderIdentity
    {
        [StructLayout(LayoutKind.Sequential)]
        struct FileInfo
        {
            public uint Attributes, CreatedLow, CreatedHigh, AccessLow, AccessHigh, WrittenLow, WrittenHigh;
            public uint Serial, SizeHigh, SizeLow, Links, IndexHigh, IndexLow;
        }
        [DllImport("kernel32.dll", CharSet=CharSet.Unicode, SetLastError=true)]
        static extern SafeFileHandle CreateFile(string name, uint access, uint share, IntPtr security,
                                                uint creation, uint flags, IntPtr template);
        [DllImport("kernel32.dll", SetLastError=true)]
        static extern bool GetFileInformationByHandle(SafeFileHandle handle, out FileInfo info);

        public static string Read(string path)
        {
            if (!Paths.PlainChain(path)) return null;
            // OPEN_EXISTING | BACKUP_SEMANTICS | OPEN_REPARSE_POINT. Never follow a swapped leaf.
            using (var h = CreateFile(@"\\?\" + path, 0, 7, IntPtr.Zero, 3, 0x02200000, IntPtr.Zero))
            {
                FileInfo info;
                if (h.IsInvalid || !GetFileInformationByHandle(h, out info) || (info.Attributes & 0x410) != 0x10 ||
                    (info.IndexHigh == 0 && info.IndexLow == 0)) return null;
                return String.Format("{0:X8}.{1:X8}{2:X8}.{3:X8}{4:X8}",
                    info.Serial, info.IndexHigh, info.IndexLow, info.CreatedHigh, info.CreatedLow);
            }
        }
        public static bool SameOrGone(string path, string expected)
        {
            try { File.GetAttributes(path); }
            catch (FileNotFoundException) { return true; }
            catch (DirectoryNotFoundException) { return true; }
            catch (Exception) { return false; }
            return !String.IsNullOrEmpty(expected) && Read(path) == expected;
        }
    }

    sealed class Target
    {
        public string Path, Area, Identity;
        public string Label { get { return Area == "session" ? "会话目录（含 work 和 outputs）" : Rules.Areas[Area]; } }
    }

    static class Cleanup
    {
        public static List<Target> Prepare(Locations loc, Catalog meta, Session session)
        {
            if (!session.Deleted || !meta.Deleted(loc, session)) return new List<Target>();
            return Candidates(loc, meta, session);
        }

        // Preview only. Execute always rechecks deletion and folder identities.
        public static List<Target> Candidates(Locations loc, Catalog meta, Session session)
        {
            var result = new List<Target>();
            string owner = session.CanOpen ? session.Id : null;
            if (session.LinkOnly || meta.Protected(session.Root, owner)) return result;
            foreach (var pair in loc.Managed(session))
            {
                string path = pair.Key;
                if (meta.Protected(path, owner) || Paths.Within(Assembly.GetExecutingAssembly().Location, path)
                    || Paths.Within(loc.Codex, path) || Paths.Within(loc.Home, path)) continue;
                string fingerprint = FolderIdentity.Read(path);
                if (fingerprint == null) continue;
                try
                {
                    if (new DriveInfo(Path.GetPathRoot(path)).DriveType != DriveType.Fixed) continue;
                    if (pair.Value != "session" && !Directory.EnumerateFileSystemEntries(path).Any()) continue;
                }
                catch (Exception) { continue; }
                result.Add(new Target { Path = path, Area = pair.Value, Identity = fingerprint });
            }
            return result;
        }

        public static void Execute(Locations loc, Session session, IList<Target> selected, Action<string> move)
        {
            const string error = "会话状态或目录已变化，或无法核实归属。请刷新后重新核对。";
            if (selected.Count == 0 || selected.Select(i => i.Path).Distinct(Paths.Compare).Count() != selected.Count)
                throw new IOException(error);
            int count = 0;
            try
            {
                foreach (var item in selected)
                {
                    // Validate the entire selection before the first move and all remaining
                    // identities against a new read transaction before each following move.
                    var current = Prepare(loc, Catalog.Read(loc), session);
                    if (!selected.Skip(count).All(t => current.Any(c =>
                        c.Path == t.Path && c.Area == t.Area && c.Identity == t.Identity)))
                        throw new IOException(error);
                    move(item.Path);
                    count++;
                }
            }
            catch (Exception e)
            {
                throw new IOException((count == 0 ? "" : "已移动 " + count + " 项。") + "已停止清理。\n" + e.Message, e);
            }
        }
    }
}
